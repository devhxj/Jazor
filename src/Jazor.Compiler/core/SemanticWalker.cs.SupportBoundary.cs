using Acornima.Ast;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.Compiler;

public partial class SemanticWalker
{
    private const string SourceStructBoxingMessage =
        "Boxing a readonly source struct requires an independent CLR object identity. Keep the value strongly typed, or create a new class instance for each distinct identity.";

    private bool IsLoweredReadonlyStruct(ITypeSymbol type)
        => type is INamedTypeSymbol namedType && ReadonlySourceStruct.CanLower(namedType) &&
            TryGetCurrentModuleDeclaredName(namedType, out _);

    // Validate missing runtime protocols at the operation that needs them. Erased type
    // annotations alone are deliberately not grounds for rejecting an ordinary signature.
    private void ValidateRuntimeProtocol(IOperation operation)
    {
        var dynamicBinding = operation switch
        {
            IConversionOperation conversion => conversion.Operand.Type?.TypeKind == TypeKind.Dynamic &&
                conversion.Type!.SpecialType != SpecialType.System_Object && conversion.Type.TypeKind != TypeKind.Dynamic,
            IBinaryOperation binary => binary.LeftOperand.Type?.TypeKind == TypeKind.Dynamic || binary.RightOperand.Type?.TypeKind == TypeKind.Dynamic,
            IUnaryOperation unary => unary.Operand.Type!.TypeKind == TypeKind.Dynamic,
            IIncrementOrDecrementOperation update => update.Target.Type!.TypeKind == TypeKind.Dynamic,
            ICompoundAssignmentOperation assignment => assignment.Target.Type!.TypeKind == TypeKind.Dynamic || assignment.Value.Type?.TypeKind == TypeKind.Dynamic,
            _ => false
        };
        if (dynamicBinding)
            HandleTransformationFailure<Node>(operation, "Dynamic operator or conversion requires the C# runtime binder. Use a statically typed operand; JavaScript coercion does not preserve this operation.");

        if (operation.Syntax is FixedStatementSyntax)
            HandleTransformationFailure<Node>(operation, "Fixed statements require CLR pinning and stable memory addresses, which the JavaScript target does not provide.");
        // Roslyn represents stackalloc as None. An implicit conversion to void* can
        // reach the generic pointer check before its allocation operand is visited.
        if (operation.Syntax is StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax)
        {
            var allocation = operation is IConversionOperation { IsImplicit: true } conversion
                ? conversion.Operand
                : operation;
            if (allocation.Kind == OperationKind.None)
            {
                var message = allocation.Type is IPointerTypeSymbol
                    ? "Pointer-target stackalloc requires a CLR stack address. Use an ordinary array or a typed host buffer for indexed storage."
                    : "Span and ReadOnlySpan stackalloc require CLR stack lifetime and ref aliasing. Use an ordinary array or a typed host buffer for indexed storage.";
                HandleTransformationFailure<Node>(allocation, message);
            }
        }
        if (operation.Kind == OperationKind.None &&
            (operation.Syntax.IsKind(SyntaxKind.PointerIndirectionExpression) ||
             operation.Syntax is ElementAccessExpressionSyntax && operation.ChildOperations.Any(child => child.Type is IPointerTypeSymbol)))
            HandleTransformationFailure<Node>(operation, "Pointer dereference and indexing require an unmanaged memory location; JavaScript array access is not a pointer protocol.");

        // A pointer difference, comparison or cast can produce an ordinary scalar.
        // Diagnose the operation that consumes the address before visiting its operands.
        if (operation.Kind is not (OperationKind.AddressOf or OperationKind.FunctionPointerInvocation) &&
            (IsPointer(operation.Type) || operation switch
            {
                IBinaryOperation binary => IsPointer(binary.LeftOperand.Type) || IsPointer(binary.RightOperand.Type),
                IConversionOperation conversion => IsPointer(conversion.Operand.Type),
                _ => false
            }))
            HandleTransformationFailure<Node>(operation, "Pointer values are not supported because the JavaScript target cannot represent a CLR memory address.");

        if (operation is IVariableDeclaratorOperation { Symbol.RefKind: not RefKind.None } ||
            operation is ISimpleAssignmentOperation { IsRef: true } ||
            operation is IConditionalOperation { IsRef: true })
            HandleTransformationFailure<Node>(operation, "Reference aliases (ref locals, ref reassignment and conditional ref expressions) require a persistent storage-location protocol. Use ordinary values or supported ref/out calls.");

        // A direct expression-body root can expose the method reference without the
        // implicit DelegateCreation wrapper. Guard the reference in both shapes.
        var delegateMethod = operation switch
        {
            IInvocationOperation { TargetMethod.MethodKind: MethodKind.DelegateInvoke } invocation => invocation.TargetMethod,
            IMethodReferenceOperation reference => reference.Method,
            _ => null
        };
        if (delegateMethod is { ReturnsByRef: true } or { ReturnsByRefReadonly: true })
            HandleTransformationFailure<Node>(operation, "Delegates with by-reference returns require a storage-location protocol; use a delegate returning an ordinary value.");

        // InlineArray storage is a value. Ordinary struct lowering would retain only
        // the backing field and can make a copy alias that same JavaScript object.
        if (operation is IConversionOperation inlineArrayConversion && IsInlineArrayType(inlineArrayConversion.Operand.Type))
            HandleTransformationFailure<Node>(operation, "Inline array conversions require CLR fixed-length value storage and reference aliasing.");
        if (operation is not (IDefaultValueOperation or IInlineArrayAccessOperation) && IsInlineArrayType(operation.Type))
            HandleTransformationFailure<Node>(operation, "Inline array values require CLR fixed-length storage and independent copies.");

        var callable = operation switch
        {
            ILocalFunctionOperation localFunction => localFunction.Symbol,
            IAnonymousFunctionOperation anonymousFunction => anonymousFunction.Symbol,
            _ => null
        };
        if (callable is { ReturnsByRef: true } or { ReturnsByRefReadonly: true })
            HandleTransformationFailure<Node>(operation, "Source ref returns require a storage-location protocol; by-reference returns cannot be lowered to JavaScript values.");

        var constrainedOperator = operation switch
        {
            IBinaryOperation { ConstrainedToType: not null } binary => binary.OperatorMethod,
            IUnaryOperation { ConstrainedToType: not null } unary => unary.OperatorMethod,
            IConversionOperation { ConstrainedToType: not null } conversion => conversion.OperatorMethod,
            IIncrementOrDecrementOperation { ConstrainedToType: not null } update => update.OperatorMethod,
            ICompoundAssignmentOperation { ConstrainedToType: not null } assignment => assignment.OperatorMethod,
            _ => null
        };
        if (constrainedOperator is not null && !(operation is IBinaryOperation binaryOperation && RuntimeWitnesses?.TryGetOperatorWitness(binaryOperation, out _) == true))
            HandleTransformationFailure<Node>(operation,
                $"Constrained operator '{constrainedOperator.ToDisplayString()}' requires a concrete generic runtime implementation. Pass the operation as a delegate or provide a concrete overload.");

        var member = operation switch
        {
            IMemberReferenceOperation reference => reference.Member,
            IInvocationOperation invocation => invocation.TargetMethod,
            _ => null
        };
        if (member is { IsStatic: true, IsAbstract: true, ContainingType.TypeKind: TypeKind.Interface })
            HandleTransformationFailure<Node>(operation, "Static abstract interface dispatch requires a concrete generic runtime implementation. Erased type parameters cannot supply that implementation.");
        if (member is { IsStatic: false, ContainingType.TypeKind: TypeKind.Interface } &&
            !member.IsAbstract && member.Locations.Any(location => location.IsInSource))
            HandleTransformationFailure<Node>(operation, "Default interface implementations have no emitted runtime slot. Provide a concrete class implementation before calling this member.");
        if (member is { IsStatic: true, ContainingType.IsGenericType: true } &&
            IsGenericStaticStorage(member) && member.Locations.Any(location => location.IsInSource) &&
            !Util.HasECMAScriptSupportMarker(member.ContainingType) && !Util.IsECMAScriptModuleType(member.ContainingType))
            HandleTransformationFailure<Node>(operation, "Static storage on generic source classes requires separate state for each closed type. The current erased class cannot provide that state; use an explicit state owner.");

        var boxedType = operation switch
        {
            IConversionOperation conversion when conversion.Type!.IsReferenceType => conversion.Operand.Type,
            // Expression-bodied members can enter lowering at the authored expression,
            // beneath Roslyn's implicit return conversion.
            { Type: { IsValueType: true }, Syntax: ExpressionSyntax { Parent: ArrowExpressionClauseSyntax } expression }
                when operation.SemanticModel?.GetTypeInfo(expression).ConvertedType is { IsReferenceType: true } => operation.Type,
            _ => null
        };
        if (operation.Type is INamedTypeSymbol valueType && ReadonlySourceStruct.CanLower(valueType) &&
            !IsLoweredReadonlyStruct(valueType) &&
            Util.HasECMAScriptSupportMarker(valueType))
            HandleTransformationFailure<Node>(operation, "Readonly source struct values require a carrier in the current generated module.");

        // Nullable boxing either yields null or boxes the underlying value as a
        // fresh object. The same carrier cannot stand in for that new identity.
        if (boxedType is not null && IsLoweredReadonlyStruct(UnwrapNullableValueType(boxedType)))
            HandleTransformationFailure<Node>(operation, SourceStructBoxingMessage);

        if (operation is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance, Type: INamedTypeSymbol instanceType } &&
            IsLoweredReadonlyStruct(instanceType) && ReadonlySourceStruct.HasMutableFields(instanceType) &&
            operation.Parent is not IFieldReferenceOperation)
            HandleTransformationFailure<Node>(operation, "A mutable source struct constructor cannot expose its receiver before initialization completes.");

        if (operation is IWithOperation { Operand.Type: { } withType } && IsLoweredReadonlyStruct(withType))
            HandleTransformationFailure<Node>(operation, "A readonly source struct with-expression requires a carrier-preserving copy.");

        if (operation is ISimpleAssignmentOperation { Target: IInstanceReferenceOperation { Type: { } receiverType } } &&
            IsLoweredReadonlyStruct(receiverType))
            HandleTransformationFailure<Node>(operation, "Assigning a source struct receiver requires replacing the original storage location.");

        if (operation.Type is INamedTypeSymbol { IsRecord: true, IsValueType: true, IsReadOnly: false })
            HandleTransformationFailure<Node>(operation, "Mutable record structs require value copies at storage boundaries. Use a readonly record struct or a class until mutable value-copy semantics are supported.");

        var callArguments = operation switch
        {
            IInvocationOperation invocation => invocation.Arguments,
            IObjectCreationOperation creation => creation.Arguments,
            _ => default
        };
        if (!callArguments.IsDefault &&
            (operation is not IObjectCreationOperation creationWithReferences ||
             !ShouldEmitMemberConstructorSelector(creationWithReferences.Constructor!)))
        {
            var writable = callArguments.Where(arg => arg.Parameter!.RefKind is RefKind.Ref or RefKind.Out && arg.Value is not IDiscardOperation).ToArray();
            for (var i = 0; i < writable.Length; i++)
                for (var j = i + 1; j < writable.Length; j++)
                {
                    var firstValue = writable[i].Value is IDeclarationExpressionOperation firstDeclaration ? firstDeclaration.Expression : writable[i].Value;
                    var secondValue = writable[j].Value is IDeclarationExpressionOperation secondDeclaration ? secondDeclaration.Expression : writable[j].Value;
                    // Distinct storage categories and distinct field symbols cannot alias.
                    // The existing target lowering still evaluates receivers/indexes once.
                    if (!AreDistinctReferenceLocations(firstValue, secondValue))
                        HandleTransformationFailure<Node>(operation,
                            "Potentially aliased ref/out arguments require shared storage during the call; use provably distinct locations until shared-location ref/out calls are supported.");
                }
        }

        if (operation is IObjectCreationOperation { Type.IsRecord: true, Constructor: { } constructor } &&
            !Util.IsHostErasedUnionType((INamedTypeSymbol)operation.Type!) &&
            constructor.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax() is ConstructorDeclarationSyntax declaration &&
                (declaration.Body?.Statements.Count > 0 || declaration.ExpressionBody is not null || declaration.Initializer is not null)))
            HandleTransformationFailure<Node>(operation, "Structural record construction cannot discard an executable constructor body. Use positional data initialization or a class for constructor behavior.");
    }

    private static bool IsPointer(ITypeSymbol? type) => type?.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer;

    private static bool IsInlineArrayType(ITypeSymbol? type) =>
        type is INamedTypeSymbol { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None } &&
        Util.HasAttribute(type.OriginalDefinition, "System.Runtime.CompilerServices.InlineArrayAttribute");

    private static bool IsGenericStaticStorage(ISymbol member)
        => member is IFieldSymbol { IsConst: false } || member is IPropertySymbol property &&
            property.DeclaringSyntaxReferences.Any(reference => ((PropertyDeclarationSyntax)reference.GetSyntax())
                .AccessorList?.Accessors.Any(accessor => accessor.Body is null && accessor.ExpressionBody is null) == true);

    private static bool AreDistinctReferenceLocations(IOperation first, IOperation second)
    {
        if (first is ILocalReferenceOperation a && second is ILocalReferenceOperation b)
            return !SymbolEqualityComparer.Default.Equals(a.Local, b.Local);
        if (first is ILocalReferenceOperation local)
            return second is not IParameterReferenceOperation { Parameter.RefKind: not RefKind.None } parameter ||
                SymbolEqualityComparer.Default.Equals(local.Local.ContainingSymbol, parameter.Parameter.ContainingSymbol);
        if (second is ILocalReferenceOperation)
            return AreDistinctReferenceLocations(second, first);
        if (first is IParameterReferenceOperation { Parameter.RefKind: RefKind.None } valueParameter)
            return second is not IParameterReferenceOperation other || !SymbolEqualityComparer.Default.Equals(valueParameter.Parameter, other.Parameter);
        if (second is IParameterReferenceOperation { Parameter.RefKind: RefKind.None })
            return AreDistinctReferenceLocations(second, first);
        if (first is IFieldReferenceOperation fieldA && second is IFieldReferenceOperation fieldB)
            return !SymbolEqualityComparer.Default.Equals(fieldA.Field, fieldB.Field);
        if (first is IArrayElementReferenceOperation arrayA && second is IArrayElementReferenceOperation arrayB)
            return arrayA.Indices.Length != arrayB.Indices.Length || arrayA.Indices.Zip(arrayB.Indices, (a, b) =>
                a.ConstantValue.HasValue && b.ConstantValue.HasValue && !Equals(a.ConstantValue.Value, b.ConstantValue.Value)).Any(different => different);
        return first is IArrayElementReferenceOperation && second is IFieldReferenceOperation ||
            second is IArrayElementReferenceOperation && first is IFieldReferenceOperation;
    }
}
