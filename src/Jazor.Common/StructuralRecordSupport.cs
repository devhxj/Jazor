using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.Common;

/// <summary>
/// 识别 structural record，并统一判断其成员是否参与结构化 lowering。
/// </summary>
/// <remarks>
/// 该工具只做编译期形状判断，不发射 runtime 类型，也不负责构造对象 AST。
/// compiler、analyzer 和宿主投影必须使用一致的判断规则，避免同一个 record 在不同阶段被当成
/// nominal class 或 structural value。
/// </remarks>
public static class StructuralRecordSupport
{
	public const string FixedBooleanAttribute = "ECMAScript.ECMAScriptFixedBooleanAttribute";

	public static bool IsStructuralRecordType(ITypeSymbol? typeSymbol)
		=> typeSymbol is INamedTypeSymbol { IsRecord: true };

	// A const read consumes Roslyn's bound value (which can be null), without a record field at runtime.
	internal static bool IsRecordConstant(IFieldSymbol field)
		=> field is { IsConst: true, HasConstantValue: true, ContainingType.IsRecord: true };

	// Flatten source-owned record statics to module bindings. Authored initialization
	// requires a first-access protocol and therefore excludes the declaring record.
	internal static bool IsModuleLocalRecordStaticMember(ISymbol symbol)
	{
		if (symbol is not { IsStatic: true, IsImplicitlyDeclared: false,
			ContainingType: { IsRecord: true, IsGenericType: false, ContainingType: { IsStatic: true, ContainingType: null } } owner } ||
			symbol.DeclaringSyntaxReferences.Length == 0 ||
			owner.StaticConstructors.Any(constructor => !constructor.IsImplicitlyDeclared))
			return false;

		if (symbol is not (IFieldSymbol { IsConst: false } or IMethodSymbol { MethodKind: MethodKind.Ordinary, IsExtern: false }))
			return false;

		return !owner.GetMembers().OfType<IFieldSymbol>().Any(field => field.IsStatic && !field.IsConst &&
			(field.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax() is VariableDeclaratorSyntax { Initializer: not null }) ||
			 field.AssociatedSymbol?.DeclaringSyntaxReferences.Any(reference =>
				reference.GetSyntax() is PropertyDeclarationSyntax { Initializer: not null }) == true));
	}

	internal static bool IsModuleLocalRecordInstanceHelper(ISymbol symbol)
		=> symbol is IMethodSymbol { IsStatic: false, IsImplicitlyDeclared: false, IsGenericMethod: false,
			IsExtern: false, IsOverride: false, IsVirtual: false, IsAbstract: false, MethodKind: MethodKind.Ordinary or MethodKind.PropertyGet or MethodKind.PropertySet,
			ContainingType: { IsRecord: true, IsValueType: false, IsGenericType: false,
				BaseType.SpecialType: SpecialType.System_Object, ContainingType: { IsStatic: true, ContainingType: null } } } method &&
			(method.MethodKind == MethodKind.Ordinary ||
			 method.AssociatedSymbol is IPropertySymbol { IsIndexer: false } property &&
			 (method.MethodKind == MethodKind.PropertySet ? !method.IsInitOnly : property.SetMethod is null) &&
			 !IsStructuralRecordProperty(property) &&
			 !method.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(field =>
				 SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property))) &&
			method.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax() is
				MethodDeclarationSyntax { Body: not null } or MethodDeclarationSyntax { ExpressionBody: not null } or
				AccessorDeclarationSyntax { Body: not null } or AccessorDeclarationSyntax { ExpressionBody: not null } or
				ArrowExpressionClauseSyntax);

	public static bool IsStructuralRecordMember(ISymbol? symbol)
		=> symbol switch
		{
			IPropertySymbol property => IsStructuralRecordProperty(property),
			IFieldSymbol { IsStatic: false, ContainingType: { } containingType } =>
				IsStructuralRecordType(containingType),
			IMethodSymbol
			{
				MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet,
				AssociatedSymbol: IPropertySymbol property
			} => IsStructuralRecordMember(property),
			_ => false
		};

	private static bool IsStructuralRecordProperty(IPropertySymbol property)
	{
		if (property is not { IsStatic: false, Parameters.Length: 0, ContainingType: { } containingType } ||
			!IsStructuralRecordType(containingType))
		{
			return false;
		}

		if (property.IsAbstract || property.GetAttributes().Any(attribute =>
			attribute.AttributeClass?.ToDisplayString() == FixedBooleanAttribute))
			return true;

		// A field-backed accessor can execute arbitrary C# even though Roslyn gives
		// it the same backing field as an auto-property (including on a partial record).
		if (IsSourceDeclaredProperty(property))
		{
			var implementation = property.PartialImplementationPart ?? property;
			if (implementation.DeclaringSyntaxReferences.Any(reference =>
				reference.GetSyntax() is PropertyDeclarationSyntax declaration &&
				(declaration.ExpressionBody is not null || declaration.AccessorList?.Accessors.Any(
					accessor => accessor.Body is not null || accessor.ExpressionBody is not null) == true)))
				return false;
		}
		else
		{
			// Reference assemblies omit private storage. Auto-accessors retain their
			// CompilerGenerated attribute, including when only the setter is an init accessor.
			if (!IsGeneratedOrAbsent(property.GetMethod) || !IsGeneratedOrAbsent(property.SetMethod))
				return false;
			if (property.SetMethod is { IsExtern: false })
				return true;
		}

		foreach (var member in containingType.GetMembers())
		{
			if (member is IFieldSymbol { IsStatic: false } field &&
				IsBackingFieldForProperty(field, property))
			{
				return true;
			}
		}

		return false;
	}

	private static bool IsSourceDeclaredProperty(IPropertySymbol property)
		=> property.Locations.Any(static location => location.IsInSource);

	private static bool IsGeneratedOrAbsent(IMethodSymbol? accessor)
		=> accessor is null || accessor.GetAttributes().Any(attribute =>
			attribute.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.CompilerGeneratedAttribute");

	private static bool IsBackingFieldForProperty(IFieldSymbol field, IPropertySymbol property)
	{
		if (SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property))
			return true;

		// Metadata-only auto-properties can lose the AssociatedSymbol link. Keep this
		// fallback narrow so computed record properties do not become structural data.
		return string.Equals(
			field.Name,
			$"<{property.Name}>k__BackingField",
			StringComparison.Ordinal);
	}

	public static bool IsNonStructuralRecordRuntimeMember(ISymbol? symbol, ITypeSymbol? hostType = null)
	{
		if (symbol is null ||
			IsStructuralRecordMember(symbol) ||
			IsExtensionMethod(symbol))
		{
			return false;
		}

		if (IsStructuralRecordType(symbol.ContainingType) ||
			IsStructuralRecordType(symbol.OriginalDefinition.ContainingType))
		{
			return true;
		}

		return IsStructuralRecordType(hostType);
	}

	public static bool IsStructuralRecordRuntimeSemanticInvocation(IInvocationOperation? invocation)
		=> IsStructuralRecordRuntimeSemanticUse(invocation);

	internal static bool IsStructuralRecordRuntimeSemanticUse(IOperation? operation)
	{
		var (method, receiver) = operation switch
		{
			IInvocationOperation call => (call.TargetMethod, call.Instance),
			IMethodReferenceOperation group => (group.Method, group.Instance),
			_ => (null, null)
		};
		if (method is null || !IsRecordRuntimeSemanticMember(method))
			return false;
		if (IsStructuralRecordOperand(receiver))
			return true;
		// IEquatable<T> and Nullable<T> dispatch on the receiver. An implementation
		// on a different type can accept a record argument without using record equality.
		if (method.ContainingType is { IsGenericType: true, Name: "IEquatable" or "Nullable" })
			return false;

		return operation switch
		{
			IInvocationOperation call => call.Arguments.Any(argument => IsStructuralRecordOperand(argument.Value)),
			// A method group has no arguments yet. Its delegate signature can narrow
			// the operands, e.g. when binding object.Equals to Func<Row, Row, bool>.
			IMethodReferenceOperation { Parent: IDelegateCreationOperation { Type: INamedTypeSymbol delegateType } } =>
				delegateType.DelegateInvokeMethod!.Parameters.Any(parameter => IsRecordOrNullableRecord(parameter.Type)),
			_ => false
		};
	}

	public static bool IsRecordRuntimeSemanticMember(ISymbol? symbol)
	{
		if (symbol is not IMethodSymbol method)
			return false;

		if (method.Name is not "Equals" and not "GetHashCode" and not "ToString")
			return false;

		return method.ContainingType?.OriginalDefinition.ToDisplayString(Format.NameFormat) switch
		{
			"object" or "System.Collections.Generic.EqualityComparer<T>" or
				"System.Collections.Generic.IEqualityComparer<T>" or "System.Collections.IEqualityComparer" => true,
			"System.Nullable" or "System.IEquatable<T>" => method.Name == "Equals",
			"System.Nullable<T>" => method.Name is "Equals" or "GetHashCode",
			_ => false
		};
	}

	private static bool IsStructuralRecordOperand(IOperation? operation)
	{
		for (var current = operation; current is not null;)
		{
			if (IsRecordOrNullableRecord(current.Type))
				return true;

			current = current switch
			{
				IConversionOperation { OperatorMethod: null } conversion => conversion.Operand,
				IParenthesizedOperation parenthesized => parenthesized.Operand,
				IConditionalAccessInstanceOperation placeholder => GetConditionalReceiver(placeholder),
				_ => null
			};
		}

		return false;
	}

	private static bool IsRecordOrNullableRecord(ITypeSymbol? type)
		=> IsStructuralRecordType(type) ||
		   type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable &&
		   IsStructuralRecordType(nullable.TypeArguments[0]);

	internal static IOperation? GetConditionalReceiver(IConditionalAccessInstanceOperation placeholder)
	{
		// In a?.B?.C the placeholder belongs to the access whose WhenNotNull contains it.
		for (IOperation child = placeholder; child.Parent is { } parent; child = parent)
			if (parent is IConditionalAccessOperation access && access.WhenNotNull == child)
				return access.Operation;
		return null;
	}

	private static bool IsExtensionMethod(ISymbol symbol)
		=> symbol is IMethodSymbol method &&
		   (method.IsExtensionMethod || method.ReducedFrom is not null);
}
