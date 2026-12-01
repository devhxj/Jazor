// File: Util.cs
// Purpose: Holds shared symbol, naming, type, and syntax utilities for compiler lowering.
// 只收纳跨多个 lowering 文件的纯辅助逻辑；具体 C# 语义应保留在 SemanticWalker 分部文件中。
using System;
using System.IO;
using System.Linq;
using Acornima;
using Acornima.Ast;
using ECMAScript;
using ECMAScript.Contract;
using Jazor.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.Compiler;

/// <summary>
/// 编译器共享的符号、名称和 AST 辅助工具。
///
/// 这里的规则大多服务于“C# 声明侧”到“JS 运行时侧”的名称与宿主对齐，
/// 因此很多 helper 不只是字符串工具，而是运行时映射判定的一部分。
/// </summary>
public static class Util
{
    internal const string DisposeSlot = "$jazor$Dispose";
    internal const string AsyncDisposeSlot = "$jazor$DisposeAsync";
    public const string ECMAScriptAttributeMetadataName = "ECMAScript.ECMAScriptAttribute";
    public const string ECMAScriptModuleAttributeMetadataName = "ECMAScript.ECMAScriptModuleAttribute";
    public const string StyleAttributeMetadataName = "ECMAScript.StyleAttribute";
    public const string ECMAScriptInlineAttributeMetadataName = "ECMAScript.ECMAScriptInlineAttribute";
    public const string SystemUnionAttributeMetadataName = "System.Runtime.CompilerServices.UnionAttribute";
    public const string SystemIUnionMetadataName = "System.Runtime.CompilerServices.IUnion";
    public const string StringAttributeMetadataName = "ECMAScript.StringAttribute";

    internal static bool IsBodylessInitAccessor(IMethodSymbol method)
    {
        // An init accessor in a virtual slot must dispatch on the actual receiver,
        // even from a base constructor. Only nonvirtual auto-properties can bypass it.
        if (method.IsVirtual || method.IsAbstract || method.IsOverride)
            return false;
        var isInitOnly = method.IsInitOnly;
        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is not AccessorDeclarationSyntax accessor ||
                !accessor.IsKind(SyntaxKind.InitAccessorDeclaration))
            {
                continue;
            }

            isInitOnly = true;
            if (accessor.Body is not null || accessor.ExpressionBody is not null)
                return false;
        }

        return isInitOnly;
    }

    /// <summary>
    /// Raw JavaScript-name metadata found on one Roslyn symbol.
    ///
    /// This is deliberately separate from the effective name: <c>ECMAScriptName</c> has
    /// precedence over <c>Description("@#...")</c>, while the analyzer still needs to see
    /// both authored values in order to diagnose contradictory metadata.
    /// </summary>
    internal readonly record struct JavaScriptNameMetadata(
        bool HasECMAScriptNameAttribute,
        string? ECMAScriptName,
        string? DescriptionName,
        bool HasBoundary)
    {
        public string? ExplicitName => HasECMAScriptNameAttribute
            ? (string.IsNullOrEmpty(ECMAScriptName) ? null : ECMAScriptName)
            : DescriptionName;

        public bool HasConflictingExplicitNames
            => HasECMAScriptNameAttribute &&
               !string.IsNullOrEmpty(ECMAScriptName) &&
               !string.IsNullOrEmpty(DescriptionName) &&
               !string.Equals(ECMAScriptName, DescriptionName, StringComparison.Ordinal);
    }

    /// <summary>
    /// 以仓库测试使用的 KnR 风格输出 ECMAScript 文本。
    /// </summary>
    public static string ToKnRECMAScript(this Node node)
    {
        using var writer = new LfStringWriter();
        AstToJavaScript.WriteJavaScript(node, writer, KnRJavaScriptTextFormatterOptions.Default, AstToJavaScriptOptions.Default);
        return writer.ToString();
    }

    /// <summary>
    /// 以仓库测试使用的 KnR 风格输出 ECMAScript 文本与 source map。
    /// </summary>
    /// <param name="node">待输出的 AST 根节点。</param>
    /// <param name="generatedFileName">source map 的 file 字段（通常为模块文件名）。</param>
    /// <param name="includeSourcesContent">是否内嵌 sourcesContent。</param>
    /// <param name="sourceRootPath">用于把绝对路径归一化为相对路径的根目录。</param>
    /// <param name="readSourceContent">可选源码读取回调；未提供时不会内嵌 sourcesContent。</param>
    public static GeneratedJavaScriptArtifact ToKnRECMAScriptWithSourceMap(
        this Node node,
        string generatedFileName = "module.js",
        bool includeSourcesContent = true,
        string? sourceRootPath = null,
        Func<string, string?>? readSourceContent = null)
        => SourceMapEmitter.Emit(
            node,
            KnRJavaScriptTextFormatterOptions.Default,
            AstToJavaScriptOptions.Default,
            generatedFileName,
            includeSourcesContent,
            sourceRootPath,
            readSourceContent);

    /// <summary>
    /// Emits a source map together with deterministic AST node positions for integrations that
    /// project compiler-generated nodes into a larger artifact.
    /// </summary>
    public static GeneratedJavaScriptLayout ToKnRECMAScriptWithSourceMapAndNodePositions(
        this Node node,
        string generatedFileName = "module.js",
        bool includeSourcesContent = true,
        string? sourceRootPath = null,
        Func<string, string?>? readSourceContent = null)
        => SourceMapEmitter.EmitWithNodePositions(
            node,
            KnRJavaScriptTextFormatterOptions.Default,
            AstToJavaScriptOptions.Default,
            generatedFileName,
            includeSourcesContent,
            sourceRootPath,
            readSourceContent);

    /// <summary>
    /// Emits JavaScript text together with deterministic AST node positions.
    /// </summary>
    public static GeneratedJavaScriptNodeLayout ToKnRECMAScriptWithNodePositions(this Node node)
        => SourceMapEmitter.EmitNodeLayout(
            node,
            KnRJavaScriptTextFormatterOptions.Default,
            AstToJavaScriptOptions.Default);

    /// <summary>
    /// 以默认 writer 选项输出 ECMAScript 文本。
    /// </summary>
    public static string ToECMAScript(this Node node)
    {
        using var writer = new LfStringWriter();
        AstToJavaScript.WriteJavaScript(node, writer, JavaScriptTextWriterOptions.Default, AstToJavaScriptOptions.Default);
        return writer.ToString();
    }

    /// <summary>
    /// 统一将文本内容归一化为 LF，避免生成产物随运行平台漂移。
    /// </summary>
    public static string NormalizeLineEndingsToLf(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length == 0)
            return text;

        return text.IndexOf('\r') < 0
            ? text
            : text.Replace("\r\n", "\n").Replace("\r", "\n");
    }

    private sealed class LfStringWriter : StringWriter
    {
        public LfStringWriter()
            => NewLine = "\n";
    }

    /// <summary>
    /// 以默认 writer 选项输出 ECMAScript 文本与 source map。
    /// </summary>
    /// <param name="node">待输出的 AST 根节点。</param>
    /// <param name="generatedFileName">source map 的 file 字段（通常为模块文件名）。</param>
    /// <param name="includeSourcesContent">是否内嵌 sourcesContent。</param>
    /// <param name="sourceRootPath">用于把绝对路径归一化为相对路径的根目录。</param>
    /// <param name="readSourceContent">可选源码读取回调；未提供时不会内嵌 sourcesContent。</param>
    public static GeneratedJavaScriptArtifact ToECMAScriptWithSourceMap(
        this Node node,
        string generatedFileName = "module.js",
        bool includeSourcesContent = true,
        string? sourceRootPath = null,
        Func<string, string?>? readSourceContent = null)
        => SourceMapEmitter.Emit(
            node,
            JavaScriptTextWriterOptions.Default,
            AstToJavaScriptOptions.Default,
            generatedFileName,
            includeSourcesContent,
            sourceRootPath,
            readSourceContent);

    /// <summary>
    /// 获取 ISymbol 显式配置的 JavaScript 名称。
    /// 优先级：
    /// 1. ECMAScriptNameAttribute
    /// 2. DescriptionAttribute (仅当值为 @#name 时)
    /// </summary>
    /// <param name="symbol"></param>
    /// <returns></returns>
    public static string? GetSymbolConfigName(ISymbol symbol)
        => GetJavaScriptNameMetadata(symbol).ExplicitName;

    internal static bool HasOptionalRead(ISymbol symbol) =>
        HasAttribute(symbol, "ECMAScript.ECMAScriptOptionalAttribute");

    internal static bool HasRequiredRead(ISymbol symbol) =>
        HasAttribute(symbol, "ECMAScript.ECMAScriptRequiredReadAttribute");

    internal static bool HasAttribute(ISymbol symbol, string metadataName) =>
        symbol.GetAttributes().Any(attribute => IsAttribute(attribute, metadataName));

    internal static bool IsAttribute(AttributeData attribute, string metadataName) =>
        attribute.AttributeClass?.ToDisplayString() == metadataName;

    /// <summary>
    /// 判断当前类型是否直接声明了 <c>[Boundary]</c>。
    /// 一旦命中该边界，当前符号及其外层宿主都不再继续参与名称拼接。
    /// </summary>
    /// <param name="symbol"></param>
    /// <returns></returns>
    public static bool HasNameResolutionBoundary(ISymbol symbol)
        => symbol is INamedTypeSymbol && GetJavaScriptNameMetadata(symbol).HasBoundary;

    /// <summary>
    /// Resolves the producer-side CLR runtime mapping declared by <c>Jazor(Op.Import, ...)</c>.
    /// Import values name physical module exports; they are not general symbol-name metadata and
    /// must not be inferred from C# casing or confused with <c>Op.Alias</c> member access.
    /// </summary>
    internal static bool TryGetJazorImportRuntimeName(ISymbol symbol, out string runtimeName)
    {
        if (!TryGetJazorImportMapping(symbol, out _, out runtimeName))
        {
            runtimeName = string.Empty;
            return false;
        }

        return runtimeName.Length > 0;
    }

    internal static bool TryGetJazorImportMapping(
        ISymbol symbol,
        out string memberName,
        out string runtimeName)
    {
        memberName = string.Empty;
        runtimeName = string.Empty;

        var annotatedSymbol = symbol is IMethodSymbol method
            ? method.AssociatedSymbol ?? symbol
            : symbol;
        foreach (var attribute in annotatedSymbol.GetAttributes())
        {
            if (attribute.AttributeClass?.Name != "JazorAttribute" ||
                attribute.ConstructorArguments.Length < 2 ||
                attribute.ConstructorArguments[0].Value is null ||
                Convert.ToInt32(attribute.ConstructorArguments[0].Value) != (int)Op.Import ||
                attribute.ConstructorArguments[1].Value is not string { Length: > 0 } authoredMemberName)
            {
                continue;
            }

            memberName = authoredMemberName;
            if (attribute.ConstructorArguments.Length > 2 &&
                attribute.ConstructorArguments[2].Value is string { Length: > 0 } authoredRuntimeName)
            {
                runtimeName = authoredRuntimeName;
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// Reads host qualification and aliases in one pass. String enum literals and analyzer
    /// diagnostics need the authored values before ordinary name precedence is applied.
    /// </summary>
    internal static JavaScriptNameMetadata GetJavaScriptNameMetadata(ISymbol symbol)
    {
        var hasECMAScriptName = false;
        string? ecmaScriptName = null;
        string? descriptionName = null;
        var hasBoundary = false;

        foreach (var attribute in symbol.GetAttributes())
        {
            // Roslyn supplies an error type for an unresolved attribute in source.
            var attributeName = attribute.AttributeClass!.ToDisplayString();
            if (attributeName == "ECMAScript.BoundaryAttribute" && symbol is INamedTypeSymbol)
            {
                hasBoundary = true;
                continue;
            }

            if (attribute.ConstructorArguments.Length == 0)
                continue;

            if (attributeName == "ECMAScript.ECMAScriptNameAttribute")
            {
                // AttributeUsage disallows duplicates, but keeping the first value preserves the
                // old resolver's source-order behavior for invalid/recovered Roslyn symbols.
                if (!hasECMAScriptName)
                {
                    hasECMAScriptName = true;
                    ecmaScriptName = ((string?)attribute.ConstructorArguments[0].Value)?.Trim();
                }

                continue;
            }

            if (attributeName != "System.ComponentModel.DescriptionAttribute")
                continue;

            var description = ((string?)attribute.ConstructorArguments[0].Value)?.Trim();
            if (description?.StartsWith("@#", StringComparison.Ordinal) != true)
                continue;

            descriptionName = description.Length > 2 ? description.Substring(2) : null;
        }

        return new JavaScriptNameMetadata(
            hasECMAScriptName,
            ecmaScriptName,
            descriptionName,
            hasBoundary);
    }

    public static bool IsSourceRuntimeOperator(IMethodSymbol? method)
        => method is
            {
                IsStatic: true,
                IsAbstract: false,
                MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion,
                ContainingType: { TypeKind: TypeKind.Class, IsRecord: false }
            } &&
            method.Locations.Any(static location => location.IsInSource) &&
            !IsECMAScriptHostType(method.ContainingType);

    internal static IMethodSymbol? GetConditionalTruthOperator(IMethodSymbol method, bool isAnd)
    {
        // C# pairs the selected conditional binary operator with the truth operator
        // on the same operand type. Match the exact CLR signature.
        var truthName = isAnd ? "op_False" : "op_True";
        var operandType = method.Parameters[0].Type;
        return method.ContainingType.GetMembers(truthName).OfType<IMethodSymbol>()
            .FirstOrDefault(candidate => candidate.IsStatic && candidate.Parameters.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(candidate.Parameters[0].Type, operandType));
    }

    /// <summary>
    /// 获取最终用于输出的符号名。
    ///
    /// 规则顺序：
    /// 1. Override 使用基类引入的槽位名称，优先使用槽位的显式配置名。
    /// 2. Roslyn 隐式 backing field 改写为稳定哈希名，避免泄漏 CLR 内部格式。
    /// 3. 普通方法仅在确实存在重载时追加哈希后缀。
    /// </summary>
    public static string GetConfigOrSymbolName(ISymbol symbol)
    {
        symbol = GetRuntimeClassMemberSlot(symbol);

        // Calls through a CLR virtual method use its whitelist alias (e.g. object.ToString).
        // Declare source overrides at that same JS name, including beside same-name overloads.
        if (symbol is IMethodSymbol { IsOverride: true } &&
            WhiteListLookup.TryGetValue(WhiteList.Members, symbol, out _, out var mapping) &&
            mapping.Op == Op.Alias)
            return mapping.Value!;

        // Conversion overloads may differ only by return type. The complete Roslyn
        // signature identifies the same slot at the declaration and every use.
        if (symbol is IMethodSymbol sourceOperator && IsSourceRuntimeOperator(sourceOperator))
            return "$operator" + Format.HashName(sourceOperator.OriginalDefinition.ToDisplayString(Format.NameFormat));

        if (symbol is IMethodSymbol method && GetExplicitDisposeSlot(method) is { } slot)
            return slot;

        var name = GetSymbolConfigName(symbol);
        if (!string.IsNullOrEmpty(name))
            return name!;

        // Roslyn 生成的自动属性 backing field 形如 <PropName>k__BackingField，
        // 这里需要收敛成稳定哈希名；但不能把所有隐式字段都当成 backing field，
        // 例如 tuple 元素字段同样是隐式声明，仍应保留其运行时成员名。
        string? tupleFallbackName = null;
        if (symbol is IFieldSymbol fieldSymbol && fieldSymbol.IsImplicitlyDeclared)
        {
            if (fieldSymbol.AssociatedSymbol is IPropertySymbol propertySymbol)
            {
                var displayString = propertySymbol.OriginalDefinition.ToDisplayString(Format.NameFormat);
                return Format.HashName(displayString);
            }

            if (fieldSymbol.CorrespondingTupleField is IFieldSymbol tupleField &&
                !SymbolEqualityComparer.Default.Equals(tupleField, fieldSymbol))
                tupleFallbackName = tupleField.Name;
        }

        return AppendMethodOverloadSuffixIfNeeded(symbol, tupleFallbackName ?? symbol.Name);
    }

    internal static bool RequiresProtectedFieldStorage(IFieldSymbol field)
        => !field.IsStatic && field.DeclaredAccessibility is Accessibility.Protected
            or Accessibility.ProtectedAndInternal or Accessibility.ProtectedOrInternal;

    internal static string GetRuntimeClassFieldName(IFieldSymbol field)
    {
        var name = GetConfigOrSymbolName(field);
        if (field.IsStatic || field.DeclaredAccessibility == Accessibility.Private)
            return name;

        // A hidden field must stay addressable through its bound C# symbol. Protected
        // fields also need a stable key that a derived JS class can read and write.
        if (RequiresProtectedFieldStorage(field))
            return GetFieldStorageName(field);
        for (var parent = field.ContainingType.BaseType; parent is not null; parent = parent.BaseType)
        {
            if (parent.GetMembers().Any(member => !member.IsStatic &&
                member.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal &&
                string.Equals(GetConfigOrSymbolName(member), name, StringComparison.Ordinal)))
                return GetFieldStorageName(field);
        }

        return name;
    }

    private static string GetFieldStorageName(IFieldSymbol field)
        => "$field" + Format.HashName(field.OriginalDefinition.ToDisplayString(Format.NameFormat));

    internal static ISymbol GetRuntimeClassMemberSlot(ISymbol symbol)
    {
        // The slot introducer owns the JS name for every override. Roslyn can bind a
        // call through any class in the chain, each with a different set of overloads.
        while (symbol.IsOverride)
        {
            var overridden = symbol switch
            {
                IMethodSymbol method => (ISymbol?)method.OverriddenMethod,
                IPropertySymbol property => property.OverriddenProperty,
                _ => null
            };

            // A source override of a host member must use its declared ECMAScript
            // name even when that host symbol came from a reference assembly.
            if (symbol.ContainingType is not { TypeKind: TypeKind.Class } type ||
                !type.Locations.Any(static location => location.IsInSource) ||
                IsECMAScriptHostType(type) ||
                overridden is not { ContainingType: { } baseType } ||
                (!IsECMAScriptHostType(baseType) && !baseType.Locations.Any(static location => location.IsInSource)))
                break;

            symbol = overridden;
        }

        return symbol;
    }

    internal static void ValidateRuntimeClassOverrideName(ISymbol symbol)
    {
        var slot = GetRuntimeClassMemberSlot(symbol);
        if (SymbolEqualityComparer.Default.Equals(slot, symbol))
            return;

        var configuredName = GetSymbolConfigName(symbol);
        if (string.IsNullOrEmpty(configuredName))
            return;

        var slotName = GetConfigOrSymbolName(slot);
        if (configuredName == slotName)
            return;

        throw new SymbolTransformationException(
            symbol.Kind,
            $"Jazor override '{symbol.ToDisplayString(Format.NameFormat)}' " +
            $"specifies JavaScript name '{configuredName}' but must use dispatch slot '{slotName}' " +
            $"introduced by '{slot.ToDisplayString(Format.NameFormat)}'.",
            symbol.Locations.FirstOrDefault(static location => location.IsInSource) ?? Location.None);
    }

    // The CLR interface adapters use these same slots. A public namesake remains
    // independently callable, including when await using binds the public pattern.
    internal static string? GetExplicitDisposeSlot(IMethodSymbol method)
        => method.ExplicitInterfaceImplementations.Length == 1
            ? GetDisposeInterfaceSlot(method.ExplicitInterfaceImplementations[0])
            : null;

    internal static string? GetDisposeInterfaceSlot(IMethodSymbol contract)
        => contract is { IsStatic: false, Parameters.Length: 0 } ? contract.Name switch
        {
            "Dispose" when contract.ContainingType.SpecialType == SpecialType.System_IDisposable => DisposeSlot,
            "DisposeAsync" when contract.ContainingType.ToDisplayString() == "System.IAsyncDisposable" => AsyncDisposeSlot,
            _ => null
        } : null;

    internal static MemberExpression CreateConstructorReferenceAccess(Expression location)
        => new(location, new Identifier("value"), computed: false, optional: false);

    public static string GetMemberConstructorHelperName(IMethodSymbol symbol)
        => $"$ctor_{Format.HashName(symbol.OriginalDefinition.ToDisplayString(Format.NameFormat)).TrimStart('_')}";

    /// <summary>
    /// Gets the stable JavaScript helper name for a runtime-class indexer accessor.
    /// JavaScript has no class indexer declaration syntax, so both declaration and use sites
    /// bind to the Roslyn accessor symbol instead of attempting a raw <c>instance[index]</c> fallback.
    /// </summary>
    public static string GetMemberIndexerAccessorHelperName(IMethodSymbol symbol)
    {
        var prefix = symbol.MethodKind switch
        {
            MethodKind.PropertyGet => "$get_",
            MethodKind.PropertySet => "$set_",
            _ => throw new ArgumentException("A runtime-class indexer helper requires a property getter or setter accessor.", nameof(symbol))
        };

        var slot = GetRuntimeClassMemberSlot(symbol);
        return prefix + Format.HashName(slot.OriginalDefinition.ToDisplayString(Format.NameFormat)).TrimStart('_');
    }

    private static string AppendMethodOverloadSuffixIfNeeded(ISymbol symbol, string name)
    {
        if (symbol is IMethodSymbol methodSymbol)
        {
            if (ShouldSkipMethodOverloadSuffix(methodSymbol))
                return name;

            // A module may intentionally expose one raw overload beside explicitly named
            // overloads (for example style(...) + [ECMAScriptName("styleIn")]). Only the
            // unconfigured overloads compete for the raw C# name; adding a hash merely because
            // an explicitly renamed sibling exists would change a stable public entry point.
            var overloads = methodSymbol.ContainingType?.GetMembers(methodSymbol.Name)
                .OfType<IMethodSymbol>()
                .ToArray();
            var hasOverloadCollision = overloads is { Length: > 1 };
            if (hasOverloadCollision &&
                IsECMAScriptModuleType(methodSymbol.ContainingType))
            {
                hasOverloadCollision = overloads!.Count(static method => GetSymbolConfigName(method) is null) > 1;
            }

            if (hasOverloadCollision || UsesInheritedMethodName(methodSymbol, name))
            {
                var displayString = symbol.OriginalDefinition.ToDisplayString(Format.NameFormat);
                return $"{name}{Format.HashName(displayString)}";
            }
        }

        return name;
    }

    private static bool UsesInheritedMethodName(IMethodSymbol method, string name)
    {
        if (method is not { IsStatic: false, MethodKind: MethodKind.Ordinary, ContainingType.TypeKind: TypeKind.Class } ||
            IsECMAScriptHostType(method.ContainingType))
            return false;

        // A new overload can be the only member with this name declared in its
        // class. Its bare name still competes with inherited prototype methods.
        for (var baseType = method.ContainingType.BaseType;
             baseType is not null && baseType.Locations.Any(static location => location.IsInSource) && !IsECMAScriptHostType(baseType);
             baseType = baseType.BaseType)
        {
            foreach (var candidate in baseType.GetMembers(method.Name).OfType<IMethodSymbol>())
            {
                if (candidate is { IsStatic: false, MethodKind: MethodKind.Ordinary } &&
                    candidate.DeclaredAccessibility != Accessibility.Private &&
                    GetConfigOrSymbolName(candidate) == name)
                    return true;
            }
        }

        return false;
    }

    public static bool IsECMAScriptSupportMarkerAttribute(INamedTypeSymbol? symbol)
        => symbol?.ToDisplayString() is ECMAScriptAttributeMetadataName or ECMAScriptModuleAttributeMetadataName;

    public static bool IsECMAScriptSupportMarkerAttributeData(AttributeData? attribute)
    {
        if (attribute?.AttributeClass is not { } attributeClass)
            return false;

        var metadataName = attributeClass.ToDisplayString();
        // [ECMAScriptModule] 标注生成模块，[ECMAScript] 标注宿主契约与外部绑定；两者都是 support marker。
        return metadataName is ECMAScriptModuleAttributeMetadataName or ECMAScriptAttributeMetadataName;
    }

    internal static string? GetECMAScriptModuleImportPath(ITypeSymbol symbol)
        => GetECMAScriptModuleImportPath((ISymbol)symbol);

    /// <summary>
    /// Reads an external ESM path from a declaration itself. Member-level paths are the
    /// fine-grained import seam used by generated binding surfaces; callers may fall back to
    /// the containing type when the member has no explicit path.
    /// </summary>
    internal static string? GetECMAScriptModuleImportPath(ISymbol? symbol)
    {
        if (symbol is null)
            return null;

        foreach (var attribute in symbol.GetAttributes())
        {
            var metadataName = attribute.AttributeClass?.ToDisplayString();
            if (metadataName == ECMAScriptAttributeMetadataName)
            {
                if (attribute.ConstructorArguments.Length == 0 ||
                    attribute.ConstructorArguments[0].Value is not string externalPath ||
                    string.IsNullOrWhiteSpace(externalPath))
                {
                    continue;
                }

                return ECMAScriptModulePath.ValidateExternalImportSpecifier(externalPath);
            }

            if (metadataName != ECMAScriptModuleAttributeMetadataName ||
                attribute.ConstructorArguments.Length != 1)
            {
                continue;
            }

            var importArgument = attribute.ConstructorArguments[0];
            if (importArgument.Kind == TypedConstantKind.Array ||
                importArgument.Value is not string importPath ||
                string.IsNullOrWhiteSpace(importPath))
            {
                continue;
            }

            return ECMAScriptModulePath.NormalizeImportSpecifier(importPath);
        }

        return null;
    }

    internal static bool IsExternalECMAScriptImport(ITypeSymbol symbol)
        => IsExternalECMAScriptImport((ISymbol)symbol);

    /// <summary>
    /// Reads the style side-effect specifiers declared by <c>[Style("specifier")]</c>.
    ///
    /// 声明顺序即导入顺序（也是 CSS 层叠顺序），因此这里保留 attribute 的原始顺序，不去重排序。
    /// 样式边依附于入口：调用方只在声明了 <c>[ECMAScript("specifier")]</c> 的入口上消费这些值。
    /// </summary>
    internal static IReadOnlyList<string> GetStyleSpecifiers(ISymbol symbol)
    {
        var specifiers = new List<string>();
        foreach (var attribute in symbol.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != StyleAttributeMetadataName ||
                attribute.ConstructorArguments.Length != 1 ||
                attribute.ConstructorArguments[0].Value is not string specifier ||
                string.IsNullOrWhiteSpace(specifier))
            {
                continue;
            }

            specifiers.Add(ECMAScriptModulePath.ValidateExternalImportSpecifier(specifier));
        }

        return specifiers;
    }

    /// <summary>
    /// Determines whether a declaration carries an external ESM import marker.
    ///
    /// Member-level paths are first-class binding seams. Keeping this overload on ISymbol lets
    /// import ownership follow the declaration that supplied the path instead of inferring it
    /// from the containing type or assembly carrier.
    /// </summary>
    internal static bool IsExternalECMAScriptImport(ISymbol symbol)
    {
        for (ISymbol? current = symbol; current is not null; current = current.ContainingType)
        {
            foreach (var attribute in current.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() != ECMAScriptAttributeMetadataName ||
                    attribute.ConstructorArguments.Length == 0 ||
                    attribute.ConstructorArguments[0].Value is not string importSpecifier ||
                    string.IsNullOrWhiteSpace(importSpecifier))
                {
                    continue;
                }

                // [ECMAScript("specifier")] 即外部导入。组件与普通绑定使用同一条声明。
                return true;
            }
        }

        return false;
    }

    public static bool HasECMAScriptSupportMarker(ISymbol? symbol)
    {
        if (symbol is null)
            return false;

        for (ISymbol? candidate = symbol.OriginalDefinition; candidate is not null; candidate = WhiteListLookup.GetFallbackSymbol(candidate))
        {
            for (ISymbol? current = candidate; current is not null; current = current.ContainingType)
            {
                if (current.GetAttributes().Any(static attribute =>
                    IsECMAScriptSupportMarkerAttributeData(attribute)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool HasECMAScriptSupportMarkerBaseType(INamedTypeSymbol typeSymbol)
    {
        for (var current = typeSymbol.BaseType; current is not null; current = current.BaseType)
        {
            if (HasECMAScriptSupportMarker(current))
                return true;
        }

        return false;
    }

    public static bool IsObjectLiteralHostType(ITypeSymbol? typeSymbol)
        // Name boundaries only control naming. They must never erase a class constructor.
        => StructuralRecordSupport.IsStructuralRecordType(typeSymbol);

    internal static bool IsObjectLiteralKeyType(ITypeSymbol? type)
        => type?.SpecialType is SpecialType.System_String or
            SpecialType.System_SByte or SpecialType.System_Byte or
            SpecialType.System_Int16 or SpecialType.System_UInt16 or
            SpecialType.System_Int32 or SpecialType.System_UInt32 or
            SpecialType.System_Int64 or SpecialType.System_UInt64 or
            SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal ||
            type?.OriginalDefinition.ToDisplayString(Format.NameFormat) is "ECMAScript.Number" or "ECMAScript.Symbol";

    internal static bool IsObjectLiteralAddInitializer(IInvocationOperation invocation)
    {
        // Only collection initializer entries may erase Add into a property definition.
        var method = invocation.TargetMethod;
        if (method is not { MethodKind: MethodKind.Ordinary, IsStatic: false, Name: "Add", Parameters.Length: 2 } ||
            invocation.Parent is not IObjectOrCollectionInitializerOperation || invocation.Arguments.Length != 2)
            return false;

        var key = method.Parameters[0];
        return key.RefKind == RefKind.None && method.Parameters[1].RefKind == RefKind.None &&
            IsObjectLiteralHostType(invocation.Instance?.Type) &&
            (IsObjectLiteralKeyType(key.Type) || PropertyPathSelector.IsPathParameter(key));
    }

    internal static IMethodSymbol? GetErasedRecordInstanceMethod(IOperation operation)
    {
        var (method, receiver) = operation switch
        {
            IInvocationOperation call => (call.TargetMethod, call.Instance),
            IMethodReferenceOperation reference => (reference.Method, reference.Instance),
            _ => (null, null)
        };
        if (method is not { MethodKind: MethodKind.Ordinary, IsStatic: false })
            return null;

        var host = receiver?.Type;
        if (method.ContainingType.TypeKind == TypeKind.Interface)
        {
            // An interface cast preserves the record object. Only inspect this receiver
            // expression: a local or a user conversion may supply a different implementation.
            while (receiver is not null && GetBoxedRecordType(receiver.Type) is null)
            {
                receiver = receiver switch
                {
                    IConversionOperation cast when cast.GetConversion() is
                        { IsIdentity: true } or { IsReference: true } or { IsBoxing: true } => cast.Operand,
                    IConditionalAccessInstanceOperation placeholder => StructuralRecordSupport.GetConditionalReceiver(placeholder),
                    _ => null
                };
            }
            if (GetBoxedRecordType(receiver?.Type) is not { } record ||
                record.FindImplementationForInterfaceMember(method.ConstructedFrom) is not IMethodSymbol implementation)
                return null;
            method = implementation;
            host = record;
        }
        else if (method.ContainingType.IsRecord && operation is IInvocationOperation && HasECMAScriptInlineTemplate(method))
        {
            // A direct invocation can expand its own template without dispatching on the record.
            return null;
        }

        return method.ContainingType.IsRecord && !method.IsImplicitlyDeclared &&
            !IsECMAScriptRecordProxyMember(method, host) ? method : null;
    }

    private static INamedTypeSymbol? GetBoxedRecordType(ITypeSymbol? type)
        => type switch
        {
            INamedTypeSymbol { IsRecord: true } record => record,
            INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable =>
                nullable.TypeArguments[0] as INamedTypeSymbol is { IsRecord: true } record ? record : null,
            _ => null
        };

    public static bool IsECMAScriptRecordProxyMember(ISymbol? symbol, ITypeSymbol? hostType = null)
    {
        if (symbol is null)
            return false;

        if ((hostType ?? symbol.ContainingType) is not INamedTypeSymbol { IsRecord: true } effectiveHost)
            return false;

        if (!HasDirectECMAScriptSupportMarker(effectiveHost) &&
            !HasDirectECMAScriptSupportMarkerBaseType(effectiveHost))
        {
            return false;
        }

        return symbol switch
        {
            IPropertySymbol property => IsECMAScriptRecordProxyProperty(property),
            IMethodSymbol { AssociatedSymbol: IPropertySymbol property } => IsECMAScriptRecordProxyProperty(property),
            IMethodSymbol method => IsECMAScriptRecordProxyMethod(method),
            _ => false
        };
    }

    private static bool HasDirectECMAScriptSupportMarker(ISymbol? symbol)
    {
        var original = symbol?.OriginalDefinition;
        return original is not null &&
               original.GetAttributes().Any(static attribute =>
                   IsECMAScriptSupportMarkerAttributeData(attribute));
    }

    private static bool HasDirectECMAScriptSupportMarkerBaseType(INamedTypeSymbol typeSymbol)
    {
        for (var current = typeSymbol.BaseType; current is not null; current = current.BaseType)
        {
            if (HasDirectECMAScriptSupportMarker(current))
                return true;
        }

        return false;
    }

    private static bool IsECMAScriptRecordProxyProperty(IPropertySymbol property)
        => property.IsIndexer ||
           property.Parameters.Length > 0 ||
           GetSymbolConfigName(property) is not null ||
           property.GetMethod?.IsExtern == true ||
           property.GetMethod is { } getter && HasECMAScriptInlineTemplate(getter) ||
           property.SetMethod?.IsExtern == true;

    private static bool IsECMAScriptRecordProxyMethod(IMethodSymbol method)
        => method.MethodKind == MethodKind.Ordinary &&
           (method.IsExtern ||
            GetSymbolConfigName(method) is not null ||
            HasECMAScriptInlineTemplate(method));

    private static bool HasECMAScriptInlineTemplate(IMethodSymbol method)
    {
        foreach (var attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != ECMAScriptInlineAttributeMetadataName)
                continue;

            // NuGet metadata does not reliably preserve IsExtern。inline attribute 才是实际的
            // lowering contract，因此仅为带有效模板的成员保留此 narrow proxy allowance。
            var template = attribute.ConstructorArguments.FirstOrDefault().Value as string;
            return !string.IsNullOrWhiteSpace(template);
        }

        return false;
    }

    public static bool IsSystemUnionMarkerAttribute(INamedTypeSymbol? symbol)
        => symbol?.ToDisplayString() == SystemUnionAttributeMetadataName;

    public static bool IsRuntimeIUnionType(INamedTypeSymbol? symbol)
    {
        if (symbol is null)
            return false;

        return symbol.AllInterfaces.Any(@interface =>
            @interface.OriginalDefinition.ToDisplayString(Format.NameFormat) == SystemIUnionMetadataName);
    }

    public static bool IsStringEnumMarkerAttribute(INamedTypeSymbol? symbol)
        => symbol?.ToDisplayString() == StringAttributeMetadataName;

    public static bool IsStringEnumType(ITypeSymbol? symbol)
        => symbol is INamedTypeSymbol { TypeKind: TypeKind.Enum } namedType &&
           namedType.GetAttributes().Any(attribute => IsStringEnumMarkerAttribute(attribute.AttributeClass));

    public static bool IsSystemUnionType(INamedTypeSymbol? symbol)
    {
        if (symbol is null)
            return false;

        return symbol.GetAttributes().Any(attr => IsSystemUnionMarkerAttribute(attr.AttributeClass)) ||
            IsNativeUnionSyntaxType(symbol);
    }

    private static bool IsNativeUnionSyntaxType(INamedTypeSymbol symbol)
    {
        foreach (var reference in symbol.DeclaringSyntaxReferences)
        {
            var kind = reference.GetSyntax().Kind().ToString();
            if (string.Equals(kind, "UnionDeclaration", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    public static bool IsHostErasedUnionType(INamedTypeSymbol? symbol)
    {
        if (symbol is null)
            return false;

        return IsSystemUnionType(symbol) &&
            IsECMAScriptRuntimeType(symbol) &&
            IsRuntimeIUnionType(symbol);
    }

    internal static bool IsECMAScriptHostType(ISymbol? symbol)
        => symbol?.GetAttributes().Any(static attribute =>
            attribute.AttributeClass?.ToDisplayString() == ECMAScriptAttributeMetadataName) == true;

    /// <summary>
    /// 判断一个类型是否属于 ECMAScript 运行时映射类型。
    ///
    /// 这里同时要求：
    /// - 类型自身带有运行时标记特性
    ///
    /// 这样可以避免仅凭程序集名或类型名误判普通 CLR 类型，并允许外部库
    /// 通过同一标记机制参与运行时映射。
    /// </summary>
    public static bool IsECMAScriptRuntimeType(ITypeSymbol? symbol)
        => HasECMAScriptSupportMarker(symbol);

    /// <summary>
    /// 判断一个符号是否属于 ECMAScript 运行时映射域。
    ///
    /// 对成员符号，这里不是检查成员自己是否带标记，而是检查其宿主类型是否是
    /// ECMAScript 运行时类型。这样字段、属性、方法可以共享同一套运行时宿主规则，
    /// 例如静态宿主选择、方法名后缀跳过、全局对象映射等。
    /// </summary>
    public static bool IsECMAScriptRuntimeSymbol(ISymbol? symbol)
        => symbol switch
        {
            null => false,
            ITypeSymbol typeSymbol => IsECMAScriptRuntimeType(typeSymbol),
            _ => IsECMAScriptRuntimeType(symbol.ContainingType)
        };

    /// <summary>
    /// ECMAScript 运行时宿主上的方法名默认直接视为运行时 API 名称，不再追加重载哈希。
    ///
    /// 原因是这些宿主最终对齐的是 JS 运行时对象，而不是 CLR 的 overload surface。
    /// 如果在这里追加哈希后缀，会无端扩大 C# / JS 的命名割裂。
    /// </summary>
    private static bool ShouldSkipMethodOverloadSuffix(IMethodSymbol methodSymbol)
        => IsECMAScriptHostType(methodSymbol.ContainingType);

    internal static bool IsECMAScriptModuleType(ITypeSymbol? symbol)
        => symbol?.GetAttributes().Any(attribute =>
            attribute.AttributeClass?.ToDisplayString() == ECMAScriptModuleAttributeMetadataName) == true;
}
