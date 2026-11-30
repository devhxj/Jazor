// File: SemanticWalker.cs
// Purpose: Hosts the central Roslyn IOperation-to-ESTree visitor and shared semantic guards.
// 各分部文件在此共同完成使用点 lowering；不支持的 runtime-sensitive 外部语义必须在这里显式失败。
using Acornima.Ast;
using ECMAScript.Contract;
using Jazor.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Operations;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;

namespace Jazor.Compiler;

/// <summary>
/// C# Roslyn 操作树到 JavaScript Acornima AST 的转换器
/// <para><b>转换器功能范围</b></para>
/// 支持将方法体、静态字段初始值、属性 getter/setter、构造函数初始值设定项、局部函数、匿名函数/Lambda 转换为 Acornima AST。
/// <para><b>核心转换原则</b></para>
/// 1. <b>行为保真优先</b>：优先保证使用点可观察行为；当完整 CLR/runtime 结构等价不可得时，允许擦除或协议模拟
/// 2. <b>直接AST构造</b>：必须直接构造目标AST节点，禁止使用Parser进行解析
/// 3. <b>空值安全处理</b>：构造AST节点时必须先检查输入值是否为null，避免NullReferenceException
/// 4. <b>编译时优化</b>：利用C#强类型系统的编译时信息直接生成最简AST，避免不必要的运行时检测
/// 5. <b>方法复用原则</b>：优先复用现有的Visit方法，避免为相似语义创建多个独立生成方法
/// <para><b>性能优化策略</b></para>
/// - 利用编译时类型信息避免运行时类型检测
/// - 对于强类型到弱类型转换，依赖编译时类型安全
/// - 生成最简洁的JavaScript代码，避免复杂的IIFE包装（除非必要）
/// - 递归深度控制，防止栈溢出
/// <para><b>边界说明</b></para>
/// SemanticWalker 是最终的使用点裁决层。Analyzer 可以提前报告问题，但这里仍必须确认
/// 当前外部类型、成员和运行时语义确实有可落地的转换；不支持的成员不能静默退化为原始 JS。
/// </summary>
public sealed partial class SemanticWalker : OperationVisitor<SenseArgument, Node?>, IWhiteList
{
    // SourceOrigin is stored on Node.UserData; these literals must not be shared
    // across unrelated operation trees, otherwise later assignments can overwrite
    // earlier origins.
    private static NullLiteral Null => new("null");

    private static Identifier Undefined => new("undefined");

    private static MemberExpression IsArrayExpr
        => new(new Identifier("Array"), new Identifier("isArray"), computed: false, optional: false);

    private static bool TryMapKnownRuntimeTypeName(string runtimeTypeName, out (TypeMapper Mapper, string TypeName) mapped)
    {
        switch (runtimeTypeName)
        {
            case "String":
                mapped = (TypeMapper.String, "String");
                return true;
            case "Object":
                mapped = (TypeMapper.Object, "Object");
                return true;
            case "Array":
                mapped = (TypeMapper.Array, "Array");
                return true;
            case "Number":
                mapped = (TypeMapper.Number, "Number");
                return true;
            case "Date":
                mapped = (TypeMapper.Date, "Date");
                return true;
            case "BigInt":
                mapped = (TypeMapper.BigInt, "BigInt");
                return true;
            case "Map":
                mapped = (TypeMapper.Map, "Map");
                return true;
            case "Set":
                mapped = (TypeMapper.Set, "Set");
                return true;
            case "Boolean":
                mapped = (TypeMapper.Boolean, "Boolean");
                return true;
            default:
                mapped = default;
                return false;
        }
    }

    private static bool TryMapKnownWhiteListAlias(ITypeSymbol typeSymbol, out (TypeMapper Mapper, string TypeName) mapped)
    {
        mapped = default;
        var displayName = typeSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat);
        if (!TryGetWhiteListValue(WhiteList.Types, displayName, out _, out var entry) ||
            entry.Op != ECMAScript.Contract.Op.Alias)
            return false;

        return TryMapKnownRuntimeTypeName(entry.Value!, out mapped);
    }

    private static bool TryMapKnownEcmascriptRuntimeHost(ITypeSymbol typeSymbol, out (TypeMapper Mapper, string TypeName) mapped)
    {
        mapped = default;
        if (!Util.IsECMAScriptRuntimeType(typeSymbol))
            return false;

        var runtimeTypeName = GetTypeConfigOrWhiteListName(typeSymbol);
        if (string.IsNullOrWhiteSpace(runtimeTypeName))
            return false;

        return TryMapKnownRuntimeTypeName(runtimeTypeName!, out mapped);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="typeSymbol"></param>
    /// <returns></returns>
    private static (TypeMapper Mapper, string TypeName) GetMapperType(ITypeSymbol typeSymbol)
    {
        // 类型映射
        // object、匿名类型、元组类型 -> js object
        // string -> js string
        // byte、sbyte、short、ushort、int、uint、decimal、double、float -> js Number
        // long、ulong、Int128、UInt128、BigInteger ->js BigInt
        // DateOnly、DateTime -> js Date
        // DateTimeOffset -> js Object wrapper
        // TimeOnly -> js Object wrapper
        // TimeSpan -> js Object wrapper
        // Array -> js array
        // IDictionary -> js Map
        // IEnumerable(非IDictionary) -> js Set
        // 其他 class -> js class
        // 其他类型不支持 -> Unknown

        var displayName = typeSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat);
        if (typeSymbol.IsTupleType || typeSymbol.IsAnonymousType)
            return (TypeMapper.Object, "Object");

        if (TryMapKnownEcmascriptRuntimeHost(typeSymbol, out var runtimeHost))
            return runtimeHost;

        // 使用 SpecialType 进行基础类型检查，更加类型安全和高效
        switch (typeSymbol.OriginalDefinition.SpecialType)
        {
            case SpecialType.System_Char:
            case SpecialType.System_String:
                return (TypeMapper.String, "String");
            case SpecialType.System_SByte:
            case SpecialType.System_Byte:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16:
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Single:
            case SpecialType.System_Double:
            case SpecialType.System_Decimal:
                return (TypeMapper.Number, "Number");
            case SpecialType.System_Boolean:
                return (TypeMapper.Boolean, "Boolean");
            case SpecialType.System_Object:
                return (TypeMapper.Object, "Object");
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
                return (TypeMapper.BigInt, "BigInt");
            case SpecialType.System_DateTime:
                return (TypeMapper.Date, "Date");
            default:
                {
                    // Array 类型检查
                    if (typeSymbol.TypeKind == TypeKind.Array)
                        return (TypeMapper.Array, "Array");

                    // enum 默认仍是数值域；只有显式 [String] 标记的 enum 才按字符串标量处理
                    else if (typeSymbol.TypeKind == TypeKind.Enum)
                        return Util.IsStringEnumType(typeSymbol)
                            ? (TypeMapper.String, "String")
                            : (TypeMapper.Number, "Number");

                    // Date 相关类型（SpecialType 只包含 DateTime）
                    else if (displayName == "System.DateOnly")
                        return (TypeMapper.Date, "Date");

                    else if (displayName == "System.DateTimeOffset")
                        return (TypeMapper.Object, "Object");

                    else if (IsSystemHalfType(typeSymbol) || displayName == "System.Half")
                        return (TypeMapper.Number, "Number");

                    else if (displayName == "System.TimeOnly")
                        return (TypeMapper.Object, "Object");

                    // BigInt 相关类型（SpecialType 只包含 Int64/UInt64）
                    else if (displayName == "System.Int128" ||
                        displayName == "System.UInt128" ||
                        displayName == "System.Numerics.BigInteger")
                        return (TypeMapper.BigInt, "BigInt");

                    else if (displayName == "System.TimeSpan")
                        return (TypeMapper.Object, "Object");

                    else if (displayName == "System.Collections.Generic.Dictionary<TKey, TValue>")
                        return (TypeMapper.Map, "Map");


                    else if (displayName == "System.Collections.Generic.HashSet<T>")
                        return (TypeMapper.Set, "Set");

                    // 集合类型检查
                    else if (displayName == "System.Collections.Generic.List<T>")
                        return (TypeMapper.Array, "Array");

                    else if (TryMapKnownWhiteListAlias(typeSymbol, out var whiteListAlias))
                        return whiteListAlias;

                    // 对于自定义类型，使用instanceof检查（优先于接口检查）
                    else if (typeSymbol.TypeKind == TypeKind.Struct || typeSymbol.TypeKind == TypeKind.Class)
                    {
                        if (TryGetWhiteListValue(WhiteList.Types, displayName, out _, out var entry))
                        {
                            // 白名单中的类型
                            if (entry.Op == ECMAScript.Contract.Op.Alias)
                                return (TypeMapper.Class, entry.Value!);
                            // Op.Allowed 等其他情况，使用原始名称
                            // 例如：System.Nullable<T>, void 等
                        }

                        // 不在白名单中或 Op != Alias 的自定义类型
                        // 这些类型应该已经被 Analyzer 验证过（被 [ECMAScript] 标记）
                        // 使用 GetTypeConfigOrWhiteListName 获取正确的名称（支持特性配置）
                        var configName = GetTypeConfigOrWhiteListName(typeSymbol);
                        return (TypeMapper.Class, configName ?? typeSymbol.Name);
                    }
                }
                break;
        }

        // 未知类型，使用白名单检查获取名称
        var unknownName = GetTypeConfigOrWhiteListName(typeSymbol);
        return (TypeMapper.Unknown, unknownName ?? typeSymbol.Name);
    }

    private static bool IsSystemHalfType(ITypeSymbol? typeSymbol)
        => typeSymbol?.OriginalDefinition is { Name: "Half" } original &&
           original.ContainingNamespace?.ToDisplayString() == "System";

    private static ISymbol GetWhiteListSymbol(IMemberReferenceOperation operation)
    {
        // This helper is owned by property-pattern reads. A legally bound property subpattern
        // necessarily exposes a getter; write dispatch uses the dedicated setter paths.
        return operation is IPropertyReferenceOperation propertyReference
            ? propertyReference.Property.GetMethod!
            : operation.Member;
    }

    private Expression? GetWhiteListExpression(ISymbol symbol, SenseArgument context, List<Expression> arguments, out string? alias, IOperation? originOperation = null, ITypeSymbol? hostType = null)
        => GetWhiteListExpressionCore(symbol, context, arguments, instance: null, out alias, originOperation, hostType);

    private Expression? GetWhiteListExpression(ISymbol symbol, SenseArgument context, List<Expression> arguments, Expression? instance, out string? alias, IOperation? originOperation = null, ITypeSymbol? hostType = null)
        => GetWhiteListExpressionCore(symbol, context, arguments, instance, out alias, originOperation, hostType);

    private void RejectUnsupportedTypeFallback(IOperation operation, ITypeSymbol typeSymbol, string usage)
    {
        var unsupportedType = FindFirstUnsupportedExternalType(operation, typeSymbol);
        if (unsupportedType is null)
            return;

        HandleTransformationFailure<Node>(
            operation,
            $"External type '{unsupportedType.OriginalDefinition.ToDisplayString(Format.NameFormat)}' is not supported and cannot be used for {usage}. A generated source implementation, module artifact or explicit host mapping is required.");
    }

    private void RejectAmbiguousRuntimeTypeFilter(IOperation operation, ITypeSymbol typeSymbol, string usage)
    {
        // catch 过滤与 typeof 令牌没有单一被测操作数，按最保守的方式判定歧义。
        if (!HasAmbiguousRuntimeTypeFilter(operation, typeSymbol, operandType: null, out var runtimeAlias, out var conflicts))
            return;

        HandleTransformationFailure<Node>(
            operation,
            BuildAmbiguousRuntimeTypeFilterMessage(typeSymbol, usage, runtimeAlias, conflicts));
    }

    /// <summary>
    /// 判断目标类型的运行时别名是否与其它不兼容的白名单类型共用，使 instanceof 过滤不可判定。
    /// </summary>
    /// <remarks>
    /// <paramref name="operandType"/> 是被测值的静态类型（无法确定操作数时传 <see langword="null"/>）。
    /// 候选类型无法隐式落入该槽位时，它就不可能在此处造成假阳性，因此不计入歧义。
    /// </remarks>
    private bool HasAmbiguousRuntimeTypeFilter(
        IOperation operation,
        ITypeSymbol typeSymbol,
        ITypeSymbol? operandType,
        out string runtimeAlias,
        out List<string> conflicts)
    {
        runtimeAlias = string.Empty;
        conflicts = new List<string>();

        if (GetMapperType(typeSymbol).Mapper != TypeMapper.Class ||
            !TryGetWhiteListTypeAlias(typeSymbol, out runtimeAlias))
            return false;

        conflicts = FindIncompatibleWhiteListAliasTypes(operation, typeSymbol, runtimeAlias, operandType);
        return conflicts.Count > 0;
    }

    private static string BuildAmbiguousRuntimeTypeFilterMessage(
        ITypeSymbol typeSymbol,
        string usage,
        string runtimeAlias,
        List<string> conflicts)
        => $"Type '{typeSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat)}' cannot be used for {usage} because its runtime alias '{runtimeAlias}' is shared with incompatible supported types: {string.Join(", ", conflicts)}. Configure distinct runtime types in Jazor.CLR if precise runtime filtering is required.";

    private void RejectUnsupportedRuntimeFallback(IOperation operation, ISymbol symbol, string usage, ITypeSymbol hostType)
    {
        if (IsSupportedExternalMember(operation, symbol, hostType))
            return;

        var property = symbol as IPropertySymbol ?? (symbol as IMethodSymbol)?.AssociatedSymbol as IPropertySymbol;
        var member = property ?? symbol;
        if (member is { IsStatic: true, ContainingType.IsRecord: true } &&
            member is IFieldSymbol or IPropertySymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary })
            HandleTransformationFailure<Node>(operation,
                $"Static member '{member.ToDisplayString()}' has no runtime implementation on the structural record. Move the member to the module.");

        if (property is { IsStatic: false, IsIndexer: false, ContainingType.IsRecord: true })
            HandleTransformationFailure<Node>(operation,
                $"Structural record property '{property.ToDisplayString()}' cannot be lowered as a data field for {usage}. Use an auto-property, move the computation to a helper, or use a class for accessor behavior.");

        var unsupportedType = FindFirstUnsupportedExternalType(operation, hostType);
        if (unsupportedType is not null)
        {
            HandleTransformationFailure<Node>(
                operation,
                $"External type '{unsupportedType.OriginalDefinition.ToDisplayString(Format.NameFormat)}' is not supported and cannot be used for {usage}. A generated source implementation, module artifact or explicit host mapping is required.");
        }

        HandleTransformationFailure<Node>(
            operation,
            $"External member '{symbol.OriginalDefinition.ToDisplayString(Format.NameFormat)}' is not supported and cannot fall back to raw JavaScript {usage}. A generated source implementation, module artifact or explicit host mapping is required.");
    }

    private void RejectErasedRecordInstanceMethod(IOperation operation)
    {
        if (Util.GetErasedRecordInstanceMethod(operation) is { } method)
            HandleTransformationFailure<Node>(operation,
                $"Structural record instance method '{method.ToDisplayString()}' has no implementation on the emitted object literal. Move the behavior to a module or extension helper, or use a class.");
    }

    private bool IsSupportedExternalType(IOperation operation, ITypeSymbol typeSymbol)
        => FindFirstUnsupportedExternalType(operation, typeSymbol) is null;

    private ITypeSymbol? FindFirstUnsupportedExternalType(IOperation operation, ITypeSymbol typeSymbol)
        => IsDirectlySupportedExternalType(operation, typeSymbol) ? null : typeSymbol;

    private void RejectUnsupportedNativeMapSetEqualityBoundaryIfNeeded(IOperation operation, ITypeSymbol? hostType, string usage)
    {
        if (!TryGetNativeMapSetEqualitySurface(hostType, out var equalityType, out var role))
            return;

        if (HasJsStableNativeMapSetEquality(equalityType, out var reason))
            return;

        HandleTransformationFailure<Node>(
            operation,
            $"Collection type '{hostType!.ToDisplayString(Format.NameFormat)}' cannot be used for {usage} because its {role} type '{equalityType.ToDisplayString(Format.NameFormat)}' does not have JS-stable default equality under the current native Map/Set carrier. {reason}");
    }

    private static bool TryGetNativeMapSetEqualitySurface(ITypeSymbol? hostType, out ITypeSymbol equalityType, out string role)
    {
        if (hostType is INamedTypeSymbol namedType)
        {
            var displayName = namedType.OriginalDefinition.ToDisplayString(Format.NameFormat);
            switch (displayName)
            {
                case "System.Collections.Generic.Dictionary<TKey, TValue>":
                case "System.Collections.Generic.IDictionary<TKey, TValue>":
                case "System.Collections.ObjectModel.ReadOnlyDictionary<TKey, TValue>":
                    equalityType = namedType.TypeArguments[0];
                    role = "key";
                    return true;

                case "System.Collections.Generic.HashSet<T>":
                case "System.Collections.Generic.ISet<T>":
                case "System.Collections.ObjectModel.ReadOnlySet<T>":
                    equalityType = namedType.TypeArguments[0];
                    role = "element";
                    return true;
            }
        }

        equalityType = null!;
        role = string.Empty;
        return false;
    }

    private bool HasJsStableNativeMapSetEquality(ITypeSymbol typeSymbol, out string reason)
    {
        var normalizedType = UnwrapNullableValueType(typeSymbol);
        if (normalizedType.IsTupleType)
        {
            reason = "Tuple keys/elements lower structurally, but native JS Map/Set only compares carrier identity.";
            return false;
        }

        if (normalizedType.TypeKind == TypeKind.Enum)
        {
            reason = string.Empty;
            return true;
        }

        if (normalizedType is IArrayTypeSymbol)
        {
            reason = string.Empty;
            return true;
        }

        switch (GetMapperType(normalizedType).Mapper)
        {
            case TypeMapper.Number:
            case TypeMapper.String:
            case TypeMapper.Boolean:
            case TypeMapper.BigInt:
                reason = string.Empty;
                return true;
        }

        switch (normalizedType)
        {
            case ITypeParameterSymbol:
                reason = "Type-parameter keys/elements are not statically known to have JS-stable default equality.";
                return false;

            case INamedTypeSymbol namedType when namedType.SpecialType == SpecialType.System_Object:
                reason = "object keys/elements are not statically bounded to a JS-stable default equality contract.";
                return false;

            case INamedTypeSymbol { TypeKind: TypeKind.Interface }:
                reason = "Interface-typed keys/elements are not statically known to have JS-stable default equality.";
                return false;

            case INamedTypeSymbol { TypeKind: TypeKind.Struct }:
                reason = "Struct keys/elements use CLR value equality, but their JS carriers are compared by identity under native Map/Set.";
                return false;

            case INamedTypeSymbol { TypeKind: TypeKind.Delegate }:
                reason = "Delegate equality is not modeled by native JS function identity.";
                return false;

            case INamedTypeSymbol { TypeKind: TypeKind.Class } namedType when HasCustomDefaultEqualitySemantics(namedType):
                reason = "Reference type keys/elements with record/custom equality semantics are not preserved by native JS Map/Set identity checks.";
                return false;

            case INamedTypeSymbol { TypeKind: TypeKind.Class }:
                reason = string.Empty;
                return true;
        }

        reason = "This key/element type does not map to a JS-stable default equality contract under native Map/Set.";
        return false;
    }

    private static ITypeSymbol UnwrapNullableValueType(ITypeSymbol typeSymbol)
        => typeSymbol is INamedTypeSymbol
        {
            OriginalDefinition.SpecialType: SpecialType.System_Nullable_T
        } nullableType
            ? nullableType.TypeArguments[0]
            : typeSymbol;

    private static bool HasCustomDefaultEqualitySemantics(INamedTypeSymbol typeSymbol)
    {
        if (typeSymbol.IsRecord || ImplementsSelfIEquatable(typeSymbol))
            return true;

        for (var current = typeSymbol; current is not null; current = current.BaseType)
        {
            if (current.IsRecord || OverridesObjectEquals(current) || OverridesObjectGetHashCode(current))
                return true;
        }

        return false;
    }

    private static bool ImplementsSelfIEquatable(INamedTypeSymbol typeSymbol)
        => typeSymbol.AllInterfaces.Any(iface =>
            iface.OriginalDefinition.ToDisplayString(Format.NameFormat) == "System.IEquatable<T>" &&
            iface.TypeArguments.Length == 1 &&
            SymbolEqualityComparer.Default.Equals(iface.TypeArguments[0], typeSymbol));

    private static bool OverridesObjectEquals(INamedTypeSymbol typeSymbol)
        => typeSymbol
            .GetMembers("Equals")
            .OfType<IMethodSymbol>()
            .Any(method =>
                method.IsOverride &&
                method.Parameters.Length == 1 &&
                method.Parameters[0].Type.SpecialType == SpecialType.System_Object);

    private static bool OverridesObjectGetHashCode(INamedTypeSymbol typeSymbol)
        => typeSymbol
            .GetMembers("GetHashCode")
            .OfType<IMethodSymbol>()
            .Any(method =>
                method.IsOverride &&
                method.Parameters.Length == 0);

    private bool IsStructuralType(ITypeSymbol? typeSymbol)
        => StructuralRecordSupport.IsStructuralRecordType(typeSymbol);

    private bool IsStructuralMember(ISymbol? symbol)
        => StructuralRecordSupport.IsStructuralRecordMember(symbol);

    private bool IsNonStructuralRuntimeMember(ISymbol? symbol, ITypeSymbol? hostType = null)
        => StructuralRecordSupport.IsNonStructuralRecordRuntimeMember(symbol, hostType);

    private bool IsDirectlySupportedExternalType(IOperation operation, ITypeSymbol typeSymbol)
        => IsDirectlySupportedExternalType(typeSymbol, TryGetCurrentSourceBoundaryType(operation));

    private bool IsDirectlySupportedImplicitFieldDefaultType(IFieldSymbol field, ITypeSymbol typeSymbol)
        => IsDirectlySupportedExternalType(typeSymbol, GetTopMostContainingType(field));

    private bool IsDirectlySupportedExternalType(ITypeSymbol typeSymbol, INamedTypeSymbol? currentSourceBoundary)
    {
        if (LibraryImports?.ContainsType(typeSymbol) == true)
            return true;
        var original = typeSymbol.OriginalDefinition;
        if (original.TypeKind is TypeKind.Array or TypeKind.Delegate or TypeKind.TypeParameter ||
            typeSymbol.IsTupleType ||
            IsStructuralType(typeSymbol))
            return true;

        if (_moduleDeclaredNames is not null)
        {
            foreach (var candidate in EnumerateSupportMarkerCandidates(typeSymbol))
            {
                if (_moduleDeclaredNames.ContainsKey(candidate.OriginalDefinition))
                    return true;
                if (candidate.ContainingType is { } containingType &&
                    _moduleDeclaredNames.ContainsKey(containingType.OriginalDefinition))
                    return true;
            }
        }

        if (currentSourceBoundary is not null)
        {
            foreach (var candidate in EnumerateSupportMarkerCandidates(typeSymbol))
            {
                if (candidate.Locations.Any(static location => location.IsInSource) &&
                    IsSymbolWithinBoundary(candidate, currentSourceBoundary))
                    return true;
            }
        }

        if (HasEcmascriptSupportMarker(typeSymbol))
            return true;

        if (original is INamedTypeSymbol namedOriginal &&
            HasEcmascriptSupportMarkerBaseType(namedOriginal))
            return true;

        return TryGetWhiteListValue(WhiteList.Types, original.ToDisplayString(Format.NameFormat), out _, out _);
    }

    private static bool TryGetWhiteListTypeAlias(ITypeSymbol typeSymbol, out string runtimeAlias)
    {
        var displayName = typeSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat);
        if (TryGetWhiteListValue(WhiteList.Types, displayName, out _, out var entry) &&
            entry.Op == Op.Alias)
        {
            runtimeAlias = entry.Value!;
            return true;
        }

        runtimeAlias = string.Empty;
        return false;
    }

    private static bool TryGetWhiteListRuntimeValueCarrier(
        ITypeSymbol typeSymbol,
        out RuntimeValueCarrierReference runtimeValueCarrier)
    {
        var displayName = typeSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat);
        if (TryGetWhiteListValue(WhiteList.Types, displayName, out _, out var entry) &&
            entry.RuntimeValueCarrier is not null)
        {
            runtimeValueCarrier = entry.RuntimeValueCarrier;
            return true;
        }

        runtimeValueCarrier = null!;
        return false;
    }

    private List<string> FindIncompatibleWhiteListAliasTypes(
        IOperation operation,
        ITypeSymbol targetType,
        string runtimeAlias,
        ITypeSymbol? operandType)
    {
        var conflicts = new List<string>();
        var targetDisplayName = targetType.OriginalDefinition.ToDisplayString(Format.NameFormat);
        var targetErasedDisplayName = EraseGenericDisplayArguments(targetDisplayName);
        // Production lowering only receives bound Roslyn operations from a semantic model.
        var compilation = operation.SemanticModel!.Compilation;

        foreach (var pair in WhiteList.Types)
        {
            var candidateDisplayName = pair.Key;
            var entry = pair.Value;
            if (entry.Op != Op.Alias ||
                !string.Equals(entry.Value, runtimeAlias, StringComparison.Ordinal) ||
                string.Equals(candidateDisplayName, targetDisplayName, StringComparison.Ordinal))
                continue;

            if (string.Equals(EraseGenericDisplayArguments(candidateDisplayName), targetErasedDisplayName, StringComparison.Ordinal))
                continue;

            if (TryResolveWhiteListAliasType(compilation, candidateDisplayName) is not ITypeSymbol candidateType)
            {
                conflicts.Add(candidateDisplayName);
                continue;
            }

            if (IsRuntimeAliasAssignableToTarget(candidateType, targetType))
                continue;

            if (!CanCandidateReachOperandSlot(compilation, candidateType, operandType))
                continue;

            conflicts.Add(candidateDisplayName);
        }

        conflicts.Sort(StringComparer.Ordinal);
        return conflicts;
    }

    /// <summary>
    /// 判断候选类型的值是否可能出现在被测操作数的静态类型槽位里。
    /// </summary>
    /// <remarks>
    /// 只有 identity / 引用转换 / 装箱这类隐式转换才能让候选值真正落入该槽位，因此
    /// <c>ValueTask</c>（结构体，无到 <c>Task</c> 的隐式转换）不会让 <c>Task</c> 槽位上的检查变得不可判定。
    /// 类型参数按最保守处理：<c>T</c> 的实参在编译期未定，任何候选都可能是它的运行时类型。
    /// </remarks>
    private static bool CanCandidateReachOperandSlot(Compilation compilation, ITypeSymbol candidateType, ITypeSymbol? operandType)
    {
        if (operandType is null or ITypeParameterSymbol)
            return true;

        var conversion = compilation.ClassifyCommonConversion(candidateType, operandType);
        return conversion.Exists && conversion.IsImplicit;
    }

    private static string EraseGenericDisplayArguments(string displayName)
    {
        if (displayName.IndexOf('<') < 0)
            return displayName;

        var builder = new StringBuilder(displayName.Length);
        var depth = 0;
        foreach (var ch in displayName)
        {
            if (ch == '<')
            {
                depth++;
                continue;
            }

            if (ch == '>')
            {
                if (depth > 0)
                    depth--;
                continue;
            }

            if (depth == 0)
                builder.Append(ch);
        }

        return builder.ToString();
    }

    private static ITypeSymbol? TryResolveWhiteListAliasType(Compilation compilation, string displayName)
        => compilation.GetTypeByMetadataName(displayName);

    private static bool IsRuntimeAliasAssignableToTarget(ITypeSymbol candidateType, ITypeSymbol targetType)
    {
        // Candidate and target identity was already excluded by canonical whitelist key above;
        // Compilation.GetTypeByMetadataName also guarantees a named candidate here.
        var namedCandidate = (INamedTypeSymbol)candidateType;

        for (var current = namedCandidate.BaseType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, targetType.OriginalDefinition))
                return true;
        }

        foreach (var @interface in namedCandidate.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(@interface.OriginalDefinition, targetType.OriginalDefinition))
                return true;
        }

        return false;
    }

    private bool IsSupportedExternalMember(IOperation operation, ISymbol symbol, ITypeSymbol hostType)
    {
        if (LibraryImports?.ContainsMember(symbol) == true)
            return true;
        if (IsStructuralMember(symbol))
            return true;

        if (Util.IsECMAScriptRecordProxyMember(symbol, hostType))
            return true;

        if (StructuralRecordSupport.IsModuleLocalRecordStaticMember(symbol) &&
            TryGetCurrentModuleDeclaredName(symbol, out _))
            return true;

        if (IsNonStructuralRuntimeMember(symbol, hostType))
            return false;

        if (TryGetWhiteListValue(WhiteList.Members, symbol, out _, out _))
            return true;

        if (IsSymbolDeclaredInCurrentSourceBoundary(operation, symbol))
            return true;

        if (symbol is IMethodSymbol { AssociatedSymbol: IPropertySymbol associatedProperty } &&
            IsUnsupportedUnionProjectionProperty(associatedProperty))
            return false;

        if (HasEcmascriptSupportMarker(symbol) ||
            HasEcmascriptSupportMarker(hostType))
            return true;

        if (symbol is IFieldSymbol field && IsIntrinsicFieldFallbackAllowed(field, hostType))
            return true;

        if ((symbol is IMethodSymbol or IPropertySymbol) &&
            IsIntrinsicCallableOrPropertyFallbackAllowed(hostType))
            return true;

        return !RequiresExplicitExternalMemberSupport(operation, symbol, hostType);
    }

    private static bool HasEcmascriptSupportMarker(ISymbol symbol)
    {
        foreach (var candidate in EnumerateSupportMarkerCandidates(symbol))
        {
            for (ISymbol? current = candidate; current is not null; current = GetSupportContainingSymbol(current))
            {
                if (current.GetAttributes().Any(static attribute =>
                    Util.IsECMAScriptSupportMarkerAttributeData(attribute)))
                    return true;
            }
        }

        return false;
    }

    private static IEnumerable<ISymbol> EnumerateSupportMarkerCandidates(ISymbol symbol)
    {
        for (ISymbol? current = symbol.OriginalDefinition; current is not null; current = WhiteListLookup.GetFallbackSymbol(current))
            yield return current;
    }

    private static ISymbol? GetSupportContainingSymbol(ISymbol symbol)
        => symbol is ITypeSymbol typeSymbol ? typeSymbol.ContainingType : symbol.ContainingType;

    private bool IsSymbolDeclaredInCurrentSourceBoundary(IOperation operation, ISymbol symbol)
    {
        if (_moduleDeclaredNames is not null)
        {
            foreach (var candidate in EnumerateSupportMarkerCandidates(symbol))
            {
                if (_moduleDeclaredNames.ContainsKey(candidate.OriginalDefinition))
                    return true;
                if (candidate.ContainingType is { } containingType &&
                    _moduleDeclaredNames.ContainsKey(containingType.OriginalDefinition))
                    return true;
            }
        }

        var boundaryType = TryGetCurrentSourceBoundaryType(operation);
        if (boundaryType is null)
            return false;

        foreach (var candidate in EnumerateSupportMarkerCandidates(symbol))
        {
            if (!candidate.Locations.Any(static location => location.IsInSource))
                continue;

            if (IsSymbolWithinBoundary(candidate, boundaryType))
                return true;
        }

        return false;
    }

    private static INamedTypeSymbol? TryGetCurrentSourceBoundaryType(IOperation operation)
    {
        var semanticModel = operation.SemanticModel!;
        var enclosingSymbol = semanticModel.GetEnclosingSymbol(operation.Syntax.SpanStart);
        return GetTopMostContainingType(enclosingSymbol);
    }

    private static INamedTypeSymbol? GetTopMostContainingType(ISymbol? symbol)
    {
        var current = symbol as INamedTypeSymbol ?? symbol?.ContainingType;
        while (current?.ContainingType is INamedTypeSymbol containingType)
            current = containingType;

        return current;
    }

    private static bool IsSymbolWithinBoundary(ISymbol symbol, INamedTypeSymbol boundaryType)
    {
        var currentType = symbol as ITypeSymbol ?? symbol.ContainingType;
        while (currentType is not null)
        {
            if (SymbolEqualityComparer.Default.Equals(currentType.OriginalDefinition, boundaryType.OriginalDefinition))
                return true;

            currentType = currentType.ContainingType;
        }

        return false;
    }

    private bool RequiresExplicitExternalMemberSupport(IOperation operation, ISymbol symbol, ITypeSymbol effectiveHost)
    {
        // IsSupportedExternalMember has already accepted current-module, current-source and
        // directly marked hosts before this final external-support test.
        if (effectiveHost is INamedTypeSymbol namedEffectiveHost &&
            HasEcmascriptSupportMarkerBaseType(namedEffectiveHost))
            return false;

        if (effectiveHost.IsAnonymousType)
            return false;

        return true;
    }

    private static bool IsIntrinsicFieldFallbackAllowed(IFieldSymbol field, ITypeSymbol effectiveHost)
    {
        if (field.IsConst && !IsConcreteMetadataInteropHost(effectiveHost))
            return true;

        return IsTupleLikeHost(effectiveHost);
    }

    private static bool IsIntrinsicCallableOrPropertyFallbackAllowed(ITypeSymbol hostType)
    {
        var original = hostType.OriginalDefinition;
        return original.TypeKind == TypeKind.TypeParameter ||
            original.TypeKind == TypeKind.Delegate;
    }

    private static bool IsConcreteMetadataInteropHost(ITypeSymbol typeSymbol)
    {
        var original = typeSymbol.OriginalDefinition;
        if (original.TypeKind == TypeKind.TypeParameter ||
            original.TypeKind == TypeKind.Array ||
            original.TypeKind == TypeKind.Delegate ||
            original.TypeKind == TypeKind.Enum ||
            original.IsAnonymousType ||
            original.SpecialType != SpecialType.None)
            return false;

        if (IsTupleLikeHost(original))
            return false;

        return true;
    }

    private static bool IsTupleLikeHost(ITypeSymbol typeSymbol)
    {
        var original = typeSymbol.OriginalDefinition;
        if (original.IsTupleType)
            return true;

        return original is INamedTypeSymbol namedType &&
            namedType.Name == "ValueTuple" &&
            namedType.ContainingNamespace?.ToDisplayString() == "System";
    }

    private bool IsPassThroughCustomOperatorFallbackAllowed(IMethodSymbol method)
    {
        if (IsNonStructuralRuntimeMember(method))
            return false;

        if (TryGetWhiteListValue(_whiteListCompiles, method, out _, out _))
            return true;

        if (TryGetWhiteListValue(WhiteList.Members, method, out _, out var entry))
            return entry.Op is Op.Allowed or Op.Alias;

        return HasEcmascriptSupportMarker(method);
    }

    /// <summary>
    /// 统一消费白名单成员映射。
    ///
    /// 这里解决的是 consumer 侧“已经声明好的 Op 应该按什么顺序尝试”，
    /// 不是 producer 侧“新增成员时该选哪个 Op”。
    ///
    /// producer 侧应优先选择：
    /// `Allowed/Alias -> Inline -> Import -> Compile`。
    /// 这里仍然把 `Compile` 放在 consumer 分发最前面，
    /// 是因为凡是已经进入 `_whiteListCompiles` 的成员，都应被视为编译器内部保留特例。
    ///
    /// 可以把两边理解成：
    /// - producer：先决定“这个成员本质上属于模板、运行时 helper，还是编译器特例”
    /// - consumer：一旦成员已经被 producer 明确标成 Compile，就先信任这条最窄的特例路径
    ///
    /// 这里刻意把 `Compile` 和旧的 `Alias/Inline/Import` 分成两套参数语义：
    /// - `Compile`：拿到原始 `symbol`、当前 `context`、实例 `handler`，以及只保留显式参数的 `args`
    /// - `Alias/Inline/Import`：继续沿用历史占位符布局，实例方法把宿主拼到参数前缀
    ///
    /// 这样既能把 `Compile` 接到主分发优先级前面，又不会一次性打坏既有模板和导入规则。
    /// </summary>
    private Expression? GetWhiteListExpressionCore(
        ISymbol symbol,
        SenseArgument context,
        List<Expression> arguments,
        Expression? instance,
        out string? alias,
        IOperation? originOperation,
        ITypeSymbol? hostType)
    {
        alias = null;
        if (originOperation is not null && StructuralRecordSupport.IsStructuralRecordRuntimeSemanticUse(originOperation))
            return HandleTransformationFailure<Expression>(originOperation,
                $"External member '{symbol.OriginalDefinition.ToDisplayString(Format.NameFormat)}' requires CLR record semantics. Use explicit data fields for comparison, hashing or formatting.");

        var legacyArguments = CreateLegacyWhiteListArguments(symbol, arguments, instance);
        var inlineMethod = symbol as IMethodSymbol;
        var inlineTemplate = string.Empty;
        var hasInlineTemplate = inlineMethod is
            { MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion } &&
            TryGetEcmascriptInlineTemplate(inlineMethod, out inlineTemplate);

        var effectiveHostType = hostType ?? TryGetRuntimeMemberHostType(originOperation);
        if (!Util.IsECMAScriptRecordProxyMember(symbol, effectiveHostType) &&
            IsNonStructuralRuntimeMember(
                symbol,
                effectiveHostType) &&
            !hasInlineTemplate)
        {
            return null;
        }

        var compileExpr = TryGetCompileExpression(symbol, context, arguments, instance, originOperation);
        if (compileExpr is not null)
            return compileExpr;

        if (hasInlineTemplate)
        {
            var signature = inlineMethod!.OriginalDefinition.ToDisplayString(Format.NameFormat);
            return InstantiateInlineTemplate(signature, inlineTemplate, legacyArguments);
        }

        if (TryGetWhiteListValue(WhiteList.Members, symbol, out var displayString, out var entry))
        {
            if (entry.Op == Op.Alias)
                alias = entry.Value!;

            else if (entry.Op == Op.Inline)
                return InstantiateInlineTemplate(displayString, entry.Value!, legacyArguments);

            else if (entry.Op == Op.Import)
            {
                // Import 仍沿用历史参数语义：实例宿主拼到实参数组前缀。
                // Op.Import 的 path 由 CLR 模块声明给出，始终指向项目内源码 carrier
                // （System/**、Microsoft/**），不存在外部包形态；因此一律按项目内模块
                // 写成相对 specifier。宿主类型只用于实例宿主拼参，不决定 carrier 分类。
                var id = context.BindProjectSourceImportSpecifier(entry.Path!, entry.Value!);
                return new CallExpression(id, NodeList.From(legacyArguments), optional: false);
            }
        }

        return null;
    }

    private static ITypeSymbol? TryGetRuntimeMemberHostType(IOperation? operation)
        => operation switch
        {
            IInvocationOperation invocation =>
                invocation.Instance?.Type ?? invocation.TargetMethod.ContainingType,
            IMethodReferenceOperation methodReference =>
                methodReference.Instance?.Type ?? methodReference.Method.ContainingType,
            IPropertyReferenceOperation propertyReference =>
                propertyReference.Instance?.Type ?? propertyReference.Property.ContainingType,
            IFieldReferenceOperation fieldReference =>
                fieldReference.Instance?.Type ?? fieldReference.Field.ContainingType,
            IObjectCreationOperation objectCreation =>
                objectCreation.Type,
            _ => null
        };

    private Expression? TryGetCompileExpression(ISymbol symbol, SenseArgument context, List<Expression> arguments, Expression? instance, IOperation? originOperation)
    {
        if (!TryGetWhiteListValue(_whiteListCompiles, symbol, out _, out var compile))
            return null;

        var (handler, explicitArgs) = CreateCompileArguments(symbol, arguments, instance);
        return compile(symbol, context, handler, explicitArgs, originOperation);
    }

    private static bool TryGetWhiteListValue<T>(Dictionary<string, T> mappings, string lookupKey, out string displayString, out T value)
        where T : notnull
        => WhiteListLookup.TryGetValue(mappings, lookupKey, out displayString, out value);

    private static bool TryGetWhiteListValue<T>(Dictionary<string, T> mappings, ISymbol symbol, out string displayString, out T value)
        where T : notnull
        => WhiteListLookup.TryGetValue(mappings, symbol, out displayString, out value);

    private static List<Expression> CreateLegacyWhiteListArguments(ISymbol symbol, List<Expression> arguments, Expression? instance)
    {
        if (symbol.IsStatic || instance is null)
            return arguments;

        var legacyArguments = new List<Expression>(arguments.Count + 1) { instance };
        legacyArguments.AddRange(arguments);
        return legacyArguments;
    }

    private static (Expression? Handler, Expression?[] Args) CreateCompileArguments(ISymbol symbol, List<Expression> arguments, Expression? instance)
    {
        if (symbol.IsStatic)
            return (null, ToNullableExpressionArray(arguments));

        // Bound instance Compile members (Nullable<T> today) always contribute their receiver.
        return (instance!, ToNullableExpressionArray(arguments));
    }

    private static Expression?[] ToNullableExpressionArray(List<Expression> arguments)
    {
        var result = new Expression?[arguments.Count];
        for (var i = 0; i < arguments.Count; i++)
            result[i] = arguments[i];

        return result;
    }

    private int _recursionDepth;

    /// <summary>
    /// 调试标识
    /// </summary>
    private readonly bool _test;

    private readonly Dictionary<string, string> _testNameAliases = new(System.StringComparer.Ordinal);
    private readonly Dictionary<IOperation, string> _semanticNameKeyCache =
        new(ReferenceEqualityComparer<IOperation>.Instance);

    private readonly Action<Location, string?>? _report;

    private readonly ITypeSymbol? _moduleRootType;

    private readonly IReadOnlyDictionary<ISymbol, string>? _moduleDeclaredNames;

    // Runtime-class private storage is normally a JavaScript #field. A host may wrap an
    // instance in a JavaScript Proxy, whose receiver fails the #field brand check. This
    // option changes only emitted storage names and preserves authored visibility.
    private readonly RuntimeClassPrivateStorage _runtimeClassPrivateStorage;

    private readonly Action<string>? _registerStyleSpecifier;

    private readonly Dictionary<string, Func<ISymbol, SenseArgument, Expression?, Expression?[], IOperation?, Expression?>> _whiteListCompiles;

    private readonly CancellationToken _cancellationToken;

    private UniqueNameSession? _uniqueNameSession;

    public SemanticWalkerHost? Host { get; set; }

    /// <summary>The compiler-owned recovered member plan used for ordinary library dispatch.</summary>
    public OrdinaryLibraryImportPlan? LibraryImports { get; set; }

    public SemanticWalker()
    {
        _whiteListCompiles = [];
        Generate(ref _whiteListCompiles);
	}

    public SemanticWalker(CancellationToken cancellationToken) : this() => _cancellationToken = cancellationToken;

    public SemanticWalker(ITypeSymbol moduleRootType) : this() => _moduleRootType = moduleRootType;

    public SemanticWalker(ITypeSymbol moduleRootType, CancellationToken cancellationToken) : this(cancellationToken) => _moduleRootType = moduleRootType;

    public SemanticWalker(ITypeSymbol moduleRootType, IReadOnlyDictionary<ISymbol, string> moduleDeclaredNames) : this()
    {
        _moduleRootType = moduleRootType;
        _moduleDeclaredNames = moduleDeclaredNames;
    }

    public SemanticWalker(
        ITypeSymbol moduleRootType,
        IReadOnlyDictionary<ISymbol, string> moduleDeclaredNames,
        CancellationToken cancellationToken,
        RuntimeClassPrivateStorage runtimeClassPrivateStorage = RuntimeClassPrivateStorage.JavaScriptPrivateFields,
        Action<string>? registerStyleSpecifier = null) : this(cancellationToken)
    {
        _moduleRootType = moduleRootType;
        _moduleDeclaredNames = moduleDeclaredNames;
        _runtimeClassPrivateStorage = runtimeClassPrivateStorage;
        _registerStyleSpecifier = registerStyleSpecifier;
    }

    public SemanticWalker(bool test) : this() => _test = test;

    public SemanticWalker(bool test, CancellationToken cancellationToken) : this(cancellationToken) => _test = test;

    public SemanticWalker(Action<Location, string?> report):this() => _report = report;

    public SemanticWalker(Action<Location, string?> report, CancellationToken cancellationToken) : this(cancellationToken) => _report = report;

	private static SourceOrigin CreateOrigin(IOperation operation, bool isSynthetic = false, string? name = null)
	{
		return CreateOrigin(operation.Syntax.GetLocation(), isSynthetic, name);
	}

	internal static SourceOrigin CreateOrigin(Location location, bool isSynthetic = false, string? name = null)
	{
		var lineSpan = location.GetMappedLineSpan();
		var sourcePath = !string.IsNullOrWhiteSpace(lineSpan.Path)
			? lineSpan.Path
			: location.SourceTree?.FilePath;

		return new SourceOrigin(
			SourcePath: sourcePath,
			StartLine: lineSpan.StartLinePosition.Line,
			StartColumn: lineSpan.StartLinePosition.Character,
			EndLine: lineSpan.EndLinePosition.Line,
			EndColumn: lineSpan.EndLinePosition.Character,
			Name: name,
			IsSynthetic: isSynthetic);
	}

	private static T WithOrigin<T>(T node, IOperation operation)
		where T : Node
	{
		node.UserData = CreateOrigin(operation);
		return node;
	}

	internal static T WithOriginIfMissing<T>(T node, IOperation operation)
		where T : Node
	{
		if (node.UserData is not SourceOrigin)
			node.UserData = CreateOrigin(operation);

		return node;
	}

	partial void Generate(ref Dictionary<string, Func<ISymbol, SenseArgument, Expression?, Expression?[], IOperation?, Expression?>> funcs);

	[DebuggerStepThrough]
    public static void EnsureSufficientExecutionStack(int recursionDepth)
    {
        if (recursionDepth > 20)
            RuntimeHelpers.EnsureSufficientExecutionStack();
    }

    /// <summary>
    /// 方法体、静态字段初始值、属性 getter/setter、构造函数初始值设定项、局部函数、匿名函数/Lambda 转换为 Acornima AST。
    /// </summary>
    /// <param name="operation">BlockSyntax对应的IOperation</param>
    /// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
    /// <returns>Acornima的ESTree的Node</returns>
    /// <remarks>
    /// Visit 是所有 operation 的统一入口。它在进入 visitor 前建立发射作用域，在返回时给根节点
    /// 写入 source origin，并在最外层访问结束后清理本轮 session；子 visitor 不应绕过这个入口
    /// 自行创建稳定命名会话，否则临时变量和 sourcemap 锚点会失去一致性。
    /// </remarks>
    public override Node? Visit(IOperation? operation, SenseArgument argument)
    {
        _cancellationToken.ThrowIfCancellationRequested();

        if (operation is null)
            return null;

        if (LibraryImports is null && operation.SemanticModel is { } semanticModel)
            LibraryImports = LibraryImportContext.ForCompilation(semanticModel.Compilation);

        ValidateRuntimeProtocol(operation);

        _recursionDepth++;
        try
        {
            EnsureSufficientExecutionStack(_recursionDepth);
            var scopedArgument = EnsureScopeContext(operation, argument);
            var result = operation.Accept(this, scopedArgument);
            if (result is null)
                return null;

            // Always anchor the operation root to the current operation.
            // Child nodes keep their own origins (when present), and sourcemap
            // emission still prefers innermost captures for same generated
            // positions.
            return WithOrigin(result, operation);
        }
        finally
        {
            _recursionDepth--;
            if (_recursionDepth == 0)
            {
                _uniqueNameSession = null;
                _semanticNameKeyCache.Clear();
                _testNameAliases.Clear();
            }
        }
    }

    private SenseArgument EnsureScopeContext(IOperation operation, SenseArgument argument, ScopeSite? explicitRootSite = null)
    {
        if (argument.ScopeContext is not null)
            return argument;

        // 只有最外层 Visit 可以创建根作用域。递归访问时缺少上下文说明某个 lowering
        // 绕过了统一入口，继续创建新 session 会破坏临时名称和导入收集的一致性。
        if (_recursionDepth > 1)
            throw new InvalidOperationException($"Jazor 在访问 {operation.Kind} 时丢失了发射作用域上下文。");

        var rootSite = explicitRootSite ?? ResolveRootScopeSite(argument.Sense);
        _uniqueNameSession = new UniqueNameSession(operation, rootSite);
        return argument.WithScope(_uniqueNameSession.RootScope);
    }

    private static ScopeSite ResolveRootScopeSite(Sense sense)
        => sense switch
        {
            Sense.FunctionBody => ScopeSite.FunctionBody(),
            Sense.StaticBlock => ScopeSite.StaticBlock(),
            _ => ScopeSite.RootFragment()
        };

	private string AllocateUniqueName(IOperation operation, SenseArgument argument, LoweringSite site)
	{
        var scopedArgument = EnsureScopeContext(operation, argument);
        var owner = CreateLoweringNameOwner(operation, site, scopedArgument);
        var canonicalName = scopedArgument.AllocateName(owner, site);
        if (!_test)
            return canonicalName;

        if (_testNameAliases.TryGetValue(canonicalName, out var alias))
            return alias;

        alias = $"v${_testNameAliases.Count}";
        _testNameAliases.Add(canonicalName, alias);
		return alias;
	}

	/// <summary>
	/// Resolves a source-local binding to an ECMAScript-safe identifier without changing valid
	/// author names. Roslyn can synthesize parameter symbols for query transparent identifiers;
	/// their CLR-oriented names are not legal JavaScript bindings and must never leak into output.
	/// </summary>
	private static string GetJavaScriptBindingName(ISymbol symbol)
	{
		if (JavaScriptAstFactory.IsJavaScriptBindingIdentifier(symbol.Name))
			return symbol.Name;

		var sourceLocation = symbol.Locations.FirstOrDefault(static location => location.IsInSource);
		var locationKey = sourceLocation is null
			? "<no-source-location>"
			: string.Concat(
				sourceLocation.SourceSpan.Start.ToString(CultureInfo.InvariantCulture),
				":",
				sourceLocation.SourceSpan.Length.ToString(CultureInfo.InvariantCulture));
		var containingKey = symbol.ContainingSymbol?.OriginalDefinition.ToDisplayString(Format.NameFormat) ?? "<no-containing-symbol>";
		var key = string.Concat(symbol.Kind.ToString(), "|", containingKey, "|", symbol.Name, "|", locationKey);
		return "__binding$" + Format.HashName(key).TrimStart('_');
	}

	private LoweringNameOwner CreateLoweringNameOwner(IOperation operation, LoweringSite site, SenseArgument argument)
    {
        var session = argument.ScopeContext?.Session ?? _uniqueNameSession;
        if (session is null)
            throw new InvalidOperationException($"Jazor 无法为 {operation.Kind} 创建稳定命名 owner，因为会话尚未初始化。");

        return new(
            BuildLoweringOwnerStableKey(operation, site),
            session.GetOperationIdentity(operation));
    }

    private string BuildLoweringOwnerStableKey(IOperation operation, LoweringSite site)
    {
        var builder = new StringBuilder();
        builder.Append("owner|").Append(site.Kind).Append('|');

        switch (site.Kind)
        {
            case LoweringSiteKind.CreationTemp:
                builder.Append("creation");
                break;

            case LoweringSiteKind.LockValueTemp:
                builder.Append("lock|").Append(site.Slot).Append('|');
                builder.Append(BuildSemanticNameKey(operation));
                break;

            case LoweringSiteKind.UsingResourceTemp:
                builder.Append("using|").Append(site.Slot).Append('|');
                builder.Append(BuildSemanticNameKey(operation));
                break;

            case LoweringSiteKind.SwitchExpressionInput:
                // Callers pass the already-bound switch value so the owner remains stable when
                // the surrounding switch operation is reconstructed by Razor/source generation.
                builder.Append(BuildSemanticNameKey(operation));
                break;

            case LoweringSiteKind.SwitchPatternInput:
                builder.Append(BuildSemanticNameKey(operation));
                break;

            case LoweringSiteKind.PatternInputCache:
                builder.Append("patcache|").Append(site.Slot).Append('|');
                builder.Append(BuildSemanticNameKey(operation));
                break;

            case LoweringSiteKind.MethodReferenceProxy:
                var methodReference = (IMethodReferenceOperation)operation;
                builder.Append(DescribeStableSymbol(methodReference.Method)).Append('|');
                builder.Append(methodReference.Instance is null
                    ? "<null>"
                    : BuildSemanticNameKey(methodReference.Instance));
                break;

            case LoweringSiteKind.MultiCatchParameter:
                builder.Append("mcatch");
                break;

            case LoweringSiteKind.SyntheticCatchParameter:
                builder.Append("scatch");
                break;

            default:
                builder.Append(BuildSemanticNameKey(operation));
                break;
        }

        return UniqueNameSession.HashHex(builder.ToString(), 24);
    }

    private string BuildSemanticNameKey(IOperation operation)
    {
        if (_semanticNameKeyCache.TryGetValue(operation, out var cached))
            return cached;

        var builder = new StringBuilder();
        builder.Append("kind=").Append(operation.Kind);
        AppendSemanticNameType(builder, operation.Type);
        AppendSemanticNameConstant(builder, operation.ConstantValue);

        switch (operation)
        {
            case ILocalReferenceOperation localReference:
                builder.Append("|local=").Append(localReference.Local.Name);
                break;

            case IParameterReferenceOperation parameterReference:
                builder.Append("|param=").Append(parameterReference.Parameter.Ordinal);
                builder.Append(':').Append(parameterReference.Parameter.Name);
                break;

            case IInstanceReferenceOperation instanceReference:
                builder.Append("|refkind=").Append(instanceReference.ReferenceKind);
                break;

            case IMethodReferenceOperation methodReference:
                builder.Append("|method=").Append(DescribeStableSymbol(methodReference.Method));
                builder.Append("|instance=").Append(methodReference.Instance is null
                    ? "<null>"
                    : BuildSemanticNameKey(methodReference.Instance));
                break;

            case IPropertyReferenceOperation propertyReference:
                builder.Append("|property=").Append(DescribeStableSymbol(propertyReference.Property));
                builder.Append("|instance=").Append(propertyReference.Instance is null
                    ? "<null>"
                    : BuildSemanticNameKey(propertyReference.Instance));
                foreach (var propertyArgument in propertyReference.Arguments)
                    builder.Append("|arg=").Append(BuildSemanticNameKey(propertyArgument));
                break;

            case IMemberReferenceOperation memberReference:
                builder.Append("|member=").Append(DescribeStableSymbol(memberReference.Member));
                builder.Append("|instance=").Append(memberReference.Instance is null
                    ? "<null>"
                    : BuildSemanticNameKey(memberReference.Instance));
                break;

            case IInvocationOperation invocation:
                builder.Append("|method=").Append(DescribeStableSymbol(invocation.TargetMethod));
                builder.Append("|instance=").Append(invocation.Instance is null
                    ? "<null>"
                    : BuildSemanticNameKey(invocation.Instance));
                builder.Append("|virtual=").Append(invocation.IsVirtual);
                foreach (var argument in invocation.Arguments)
                    builder.Append("|arg=").Append(BuildSemanticNameKey(argument));
                break;

            case IArgumentOperation argument:
                builder.Append("|argkind=").Append(argument.ArgumentKind);
                builder.Append("|ref=").Append(argument.Parameter!.RefKind);
                builder.Append("|param=").Append(argument.Parameter.Ordinal.ToString(CultureInfo.InvariantCulture));
                builder.Append("|value=").Append(BuildSemanticNameKey(argument.Value));
                break;

            case IConversionOperation conversion:
                builder.Append("|implicit=").Append(conversion.IsImplicit);
                builder.Append("|checked=").Append(conversion.IsChecked);
                builder.Append("|exists=").Append(conversion.Conversion.Exists);
                builder.Append("|identity=").Append(conversion.Conversion.IsIdentity);
                builder.Append("|numeric=").Append(conversion.Conversion.IsNumeric);
                builder.Append("|reference=").Append(conversion.Conversion.IsReference);
                builder.Append("|operator=").Append(DescribeStableSymbol(conversion.OperatorMethod));
                builder.Append("|operand=").Append(BuildSemanticNameKey(conversion.Operand));
                break;

            case IObjectCreationOperation objectCreation:
                builder.Append("|ctor=").Append(DescribeStableSymbol(objectCreation.Constructor));
                foreach (var argument in objectCreation.Arguments)
                    builder.Append("|arg=").Append(BuildSemanticNameKey(argument));
                builder.Append("|init=").Append(objectCreation.Initializer is null
                    ? "<none>"
                    : BuildSemanticNameKey(objectCreation.Initializer));
                break;

            case IArrayElementReferenceOperation arrayElementReference:
                builder.Append("|array=").Append(BuildSemanticNameKey(arrayElementReference.ArrayReference));
                foreach (var index in arrayElementReference.Indices)
                    builder.Append("|index=").Append(BuildSemanticNameKey(index));
                break;

            case IBinaryOperation binary:
                builder.Append("|operator=").Append(binary.OperatorKind);
                builder.Append("|lifted=").Append(binary.IsLifted);
                builder.Append("|checked=").Append(binary.IsChecked);
                builder.Append("|method=").Append(DescribeStableSymbol(binary.OperatorMethod));
                builder.Append("|left=").Append(BuildSemanticNameKey(binary.LeftOperand));
                builder.Append("|right=").Append(BuildSemanticNameKey(binary.RightOperand));
                break;

            case IUnaryOperation unary:
                builder.Append("|operator=").Append(unary.OperatorKind);
                builder.Append("|lifted=").Append(unary.IsLifted);
                builder.Append("|checked=").Append(unary.IsChecked);
                builder.Append("|method=").Append(DescribeStableSymbol(unary.OperatorMethod));
                builder.Append("|operand=").Append(BuildSemanticNameKey(unary.Operand));
                break;

            case IIncrementOrDecrementOperation incrementOrDecrement:
                builder.Append("|postfix=").Append(incrementOrDecrement.IsPostfix);
                builder.Append("|lifted=").Append(incrementOrDecrement.IsLifted);
                builder.Append("|checked=").Append(incrementOrDecrement.IsChecked);
                builder.Append("|method=").Append(DescribeStableSymbol(incrementOrDecrement.OperatorMethod));
                builder.Append("|target=").Append(BuildSemanticNameKey(incrementOrDecrement.Target));
                break;

            case ITupleBinaryOperation tupleBinary:
                builder.Append("|tupleop=").Append(tupleBinary.OperatorKind);
                builder.Append("|left=").Append(BuildSemanticNameKey(tupleBinary.LeftOperand));
                builder.Append("|right=").Append(BuildSemanticNameKey(tupleBinary.RightOperand));
                break;

            case IDeconstructionAssignmentOperation deconstruction:
                builder.Append("|target=").Append(BuildSemanticNameKey(deconstruction.Target));
                builder.Append("|value=").Append(BuildSemanticNameKey(deconstruction.Value));
                break;

            case ICompoundAssignmentOperation compoundAssignment:
                builder.Append("|operator=").Append(compoundAssignment.OperatorKind);
                builder.Append("|lifted=").Append(compoundAssignment.IsLifted);
                builder.Append("|checked=").Append(compoundAssignment.IsChecked);
                builder.Append("|method=").Append(DescribeStableSymbol(compoundAssignment.OperatorMethod));
                builder.Append("|target=").Append(BuildSemanticNameKey(compoundAssignment.Target));
                builder.Append("|value=").Append(BuildSemanticNameKey(compoundAssignment.Value));
                break;

            case IIsTypeOperation isType:
                builder.Append("|value=").Append(BuildSemanticNameKey(isType.ValueOperand));
                builder.Append("|checked=").Append(isType.TypeOperand.OriginalDefinition.ToDisplayString(Format.NameFormat));
                builder.Append("|negated=").Append(isType.IsNegated);
                break;

            case IRelationalPatternOperation relationalPattern:
                builder.Append("|relop=").Append(relationalPattern.OperatorKind);
                builder.Append("|value=").Append(BuildSemanticNameKey(relationalPattern.Value));
                break;

            case IBinaryPatternOperation binaryPattern:
                builder.Append("|patop=").Append(binaryPattern.OperatorKind);
                builder.Append("|left=").Append(BuildSemanticNameKey(binaryPattern.LeftPattern));
                builder.Append("|right=").Append(BuildSemanticNameKey(binaryPattern.RightPattern));
                break;

            case IPropertySubpatternOperation propertySubpattern:
                builder.Append("|member=").Append(BuildSemanticNameKey(propertySubpattern.Member));
                builder.Append("|pattern=").Append(BuildSemanticNameKey(propertySubpattern.Pattern));
                break;

            case IDeclarationPatternOperation declarationPattern:
                builder.Append("|matched=").Append(declarationPattern.MatchedType?.OriginalDefinition.ToDisplayString(Format.NameFormat) ?? "<null>");
                builder.Append("|declared=").Append(DescribeStableSymbol(declarationPattern.DeclaredSymbol));
                builder.Append("|matchesnull=").Append(declarationPattern.MatchesNull);
                break;

            case ITypePatternOperation typePattern:
                builder.Append("|matched=").Append(typePattern.MatchedType.OriginalDefinition.ToDisplayString(Format.NameFormat));
                break;

            case IRecursivePatternOperation recursivePattern:
                builder.Append("|matched=").Append(recursivePattern.MatchedType.OriginalDefinition.ToDisplayString(Format.NameFormat));
                builder.Append("|deconstruct=").Append(DescribeStableSymbol(recursivePattern.DeconstructSymbol));
                builder.Append("|declared=").Append(DescribeStableSymbol(recursivePattern.DeclaredSymbol));
                foreach (var subpattern in recursivePattern.DeconstructionSubpatterns)
                    builder.Append("|decon=").Append(BuildSemanticNameKey(subpattern));
                foreach (var subpattern in recursivePattern.PropertySubpatterns)
                    builder.Append("|prop=").Append(BuildSemanticNameKey(subpattern));
                break;

            case IListPatternOperation listPattern:
                builder.Append("|declared=").Append(DescribeStableSymbol(listPattern.DeclaredSymbol));
                builder.Append("|length=").Append(DescribeStableSymbol(listPattern.LengthSymbol));
                builder.Append("|indexer=").Append(DescribeStableSymbol(listPattern.IndexerSymbol));
                foreach (var pattern in listPattern.Patterns)
                    builder.Append("|item=").Append(BuildSemanticNameKey(pattern));
                break;

            case ISlicePatternOperation slicePattern:
                builder.Append("|slice=").Append(DescribeStableSymbol(slicePattern.SliceSymbol));
                builder.Append("|pattern=").Append(slicePattern.Pattern is null
                    ? "<null>"
                    : BuildSemanticNameKey(slicePattern.Pattern));
                break;

            case IInterpolatedStringTextOperation interpolatedText:
                builder.Append("|text=").Append((string)interpolatedText.Text.ConstantValue.Value!);
                break;

            case IAnonymousFunctionOperation anonymousFunction:
                builder.Append("|symbol=").Append(DescribeStableSymbol(anonymousFunction.Symbol));
                break;

            default:
                foreach (var child in operation.ChildOperations)
                {
                    if (child is not null)
                        builder.Append("|child=").Append(BuildSemanticNameKey(child));
                }
                break;
        }

        cached = UniqueNameSession.HashHex(builder.ToString(), 20);
        _semanticNameKeyCache.Add(operation, cached);
        return cached;
    }

    private static void AppendSemanticNameType(StringBuilder builder, ITypeSymbol? type)
    {
        builder.Append("|type=");
        builder.Append(type is null
            ? "<null>"
            : type.OriginalDefinition.ToDisplayString(Format.NameFormat));
    }

    private static void AppendSemanticNameConstant(StringBuilder builder, Optional<object?> constantValue)
    {
        if (!constantValue.HasValue)
            return;

        builder.Append("|const=");
        builder.Append(FormatSemanticConstant(constantValue.Value));
    }

    private static string FormatSemanticConstant(object? value)
    {
        if (value is null)
            return "<null>";

        // Roslyn constants are limited to string/char/bool, numeric or enum values. Keeping this
        // domain explicit prevents arbitrary object formatting from destabilizing generated names.
        if (value is string text)
            return "\"" + text + "\"";
        if (value is char c)
            return "'" + c.ToString() + "'";
        if (value is bool flag)
            return flag ? "true" : "false";

        return ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture)!;
    }

    private static string DescribeStableSymbol(ISymbol? symbol)
        => symbol is null
            ? "<null>"
            : symbol.OriginalDefinition.ToDisplayString(Format.NameFormat);

    private static List<Statement> MaterializeScopedStatements(SenseArgument context, IEnumerable<Statement> pendingStatements)
    {
        var statements = new List<Statement>();
        if (context.HasVarDeclarator)
        {
            var declarators = context.FlushVarDeclarator();
            if (declarators.Count > 0)
                statements.Add(new VariableDeclaration(VariableDeclarationKind.Let, declarators));
        }

        statements.AddRange(pendingStatements);
        return statements;
    }

    private static OperationTransformationException CreateOperationTransformationException(IOperation operation, string? message)
        => new(operation, message);

    private static SyntaxNodeTransformationException CreateSyntaxNodeTransformationException(SyntaxNode node, string? message)
        => new(node.Kind(), message, node.GetLocation());

    private void ReportTransformationFailure(Location location, string? message)
        => _report?.Invoke(location, message);

    private void ReportTranslationTypeMismatch<T>(IOperation operation) where T : INode
        => ReportTransformationFailure(
            operation.Syntax.GetLocation(),
            $"Cannot convert operation '{operation.Kind}' to AST node type '{typeof(T).Name}'. This indicates missing support for this operation type or a type mismatch. ");

    /// <summary>
    /// 操作无法转换时的兜底方法，提供详细的错误信息，包括操作类型
    /// </summary>
    /// <param name="operation">无法转换的Operation</param>
    /// <param name="message">错误信息</param>
    /// <returns></returns>
    /// <exception cref="OperationTransformationException">当操作无法转换时抛出</exception>
    private T HandleTransformationFailure<T>(IOperation operation, string? message)
    {
        ReportTransformationFailure(operation.Syntax.GetLocation(), message);
        throw CreateOperationTransformationException(operation, message);
    }

    /// <summary>
    /// 语法无法转换时的兜底方法
    /// </summary>
    /// <param name="operation">无法转换的Operation</param>
    /// <param name="message">错误信息</param>
    /// <returns></returns>
    /// <exception cref="SyntaxNodeTransformationException"></exception>
    private Node HandleTransformationFailure(SyntaxNode node, string? message)
    {
        ReportTransformationFailure(node.GetLocation(), message);
        throw CreateSyntaxNodeTransformationException(node, message);
    }

    /// <summary>
    /// 安全访问可能为null的操作并转换为指定类型的AST节点
    /// <para>
    /// 此方法是类型安全的访问器，用于处理可能为null的操作，确保转换结果符合预期的节点类型。
    /// 如果操作为null、转换结果为null或无法转换，抛出异常。
    /// </para>
    /// </summary>
    /// <typeparam name="T">期望返回的AST节点类型</typeparam>
    /// <param name="operation">要访问和转换的操作，可能为null</param>
    /// <param name="argument">用于存放变量声明的队列</param>
    /// <returns>转换后的指定类型AST节点，如果操作为null或转换结果为null则抛出异常</returns>
    /// <exception cref="OperationTransformationException">当操作不为null但无法转换为目标类型时抛出</exception>
    private T Translate<T>(IOperation operation, SenseArgument argument) where T : INode
    {
        var node = Visit(operation, argument);
        if (node is T result)
            return result;

        ReportTranslationTypeMismatch<T>(operation);
        throw CreateOperationTransformationException(
            operation,
            $"Cannot convert operation '{operation.Kind}' to AST node type '{typeof(T).Name}'. This indicates missing support for this operation type or a type mismatch. ");
    }

    /// <summary>
    /// 安全访问可能为null的操作并转换为指定类型的AST节点
    /// <para>
    /// 此方法是类型安全的访问器，用于处理可能为null的操作，确保转换结果符合预期的节点类型。
    /// 如果操作为null、转换结果为null或无法转换，返回默认值而不是抛出异常。
    /// </para>
    /// </summary>
    /// <typeparam name="T">期望返回的AST节点类型</typeparam>
    /// <param name="operation">要访问和转换的操作，可能为null</param>
    /// <param name="argument">用于存放变量声明的队列</param>
    /// <param name="defaultValue">为空时的默认值</param>
    /// <returns>转换后的指定类型AST节点，如果操作为null或转换结果为null则返回默认值</returns>
    private T? Translate<T>(IOperation? operation, SenseArgument argument, T? defaultValue) where T : INode
    {
        if (operation is null)
            return defaultValue;

        var node = Visit(operation, argument);
        if (node is null)
            return defaultValue;

        if (node is T result)
            return result;

        ReportTranslationTypeMismatch<T>(operation);
        return defaultValue;
    }

    /// <summary>
    /// 安全访问操作并将其添加到集合中。
    /// </summary>
    private void Translate<T>(ICollection<T> target, IOperation? operation, SenseArgument argument) where T : INode
    {
        if (operation is null)
            return;

        var node = Visit(operation, argument);
        if (node is null)
            return;

        if (node is T item)
            target.Add(item);
        else
            ReportTranslationTypeMismatch<T>(operation);
    }

    /// <summary>
    /// Adds a translated operation to a nullable AST collection when the lowering produces the requested node type.
    /// </summary>
    private void Translate<T>(ICollection<T?> target, IOperation? operation, SenseArgument argument, T? defaultValue) where T : INode
    {
        if (operation is null)
            return;

        var node = Visit(operation, argument);
        if (node is null)
            return;

        if (node is T item)
            target.Add(item);
        else
            ReportTranslationTypeMismatch<T>(operation);
    }

}
