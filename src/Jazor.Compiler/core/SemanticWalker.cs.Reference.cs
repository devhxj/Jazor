// File: SemanticWalker.cs.Reference.cs
// Purpose: Lowers symbol references, member access, invocation, assignment targets, and conversions.
// 这里是 CLR/host member dispatch 的关键入口，必须按 Compile -> Alias -> Inline -> Import -> normal 路线裁决。
using Acornima;
using Acornima.Ast;
using ECMAScript.Contract;
using Jazor.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System;
using System.Collections.Generic;

namespace Jazor.Compiler;

/// <summary>
/// 负责名称引用、成员引用、方法组和运行时全局对象的 lowering。
/// </summary>
/// <remarks>
/// 引用解析必须区分 C# 源码符号、白名单宿主成员和 JavaScript 全局值；不能仅凭名字字符串
/// 猜测目标。实例方法组还可能需要绑定 receiver，避免取出方法后丢失 <c>this</c> 语义。
/// </remarks>
public partial class SemanticWalker
{
	private static ITypeSymbol GetRuntimeMemberHostType(
		IOperation operation,
		ISymbol member,
		ITypeSymbol? instanceType)
	{
		if (instanceType is not null)
			return instanceType;

		var containingType = member.ContainingType!;
		if (!IsStaticRuntimeMember(member) || operation.SemanticModel is null)
			return containingType;

		// Inherited static members keep their declaration's generic containing type on the member
		// symbol. The source receiver is the only Roslyn-bound place that preserves the concrete
		// runtime constructor, for example MarkedRuntime.Revision -> MarkedRuntime rather than
		// GenericRuntime<TSelf>. Reuse the static-access compatibility relation for fields,
		// properties, method groups, and invocations so their host rules cannot drift.
		var sourceHost = TryGetStaticSourceHostTypeFromSyntax(operation.Syntax, operation.SemanticModel);
		return sourceHost is not null && IsStaticHostOverrideCompatible(sourceHost, containingType)
			? sourceHost
			: containingType;
	}

	private static bool IsStaticRuntimeMember(ISymbol member)
		=> member is IFieldSymbol { IsStatic: true } or
			IPropertySymbol { IsStatic: true } or
			IMethodSymbol { IsStatic: true };

	private static readonly HashSet<string> GlobalRuntimeTypeNames = new(StringComparer.Ordinal)
	{
		"Array",
		"ArrayBuffer",
		"BigInt",
		"Boolean",
		"DataView",
		"Date",
		"Error",
		"Function",
		"Map",
		"Number",
		"Object",
		"Promise",
		"RegExp",
		"Set",
		"String",
		"Symbol",
		"WeakMap",
		"WeakSet",
	};

	// 这些 JavaScript Array 方法保证返回新的 Array；LINQ ToArray/ToList 可直接接管该结果。
	// reverse/sort/fill 等返回原 receiver 的方法不得加入，否则会破坏物化操作的复制语义。
	private static readonly HashSet<string> FreshArrayResultMethodNames = new(StringComparer.Ordinal)
	{
		"concat",
		"filter",
		"flat",
		"flatMap",
		"map",
		"slice",
		"splice",
		"toReversed",
		"toSorted",
		"toSpliced",
		"with",
	};

	private static readonly Dictionary<string, (int ParameterCount, string? ArrayMethodName, string? CallbackNullParameterName)> EnumerableArrayLikeIntrinsics = new(StringComparer.Ordinal)
	{
		["Where"] = (2, "filter", "predicate"),
		["Select"] = (2, "map", "selector"),
		["ToList"] = (1, null, null),
		["ToArray"] = (1, null, null)
	};

	/// <summary>
	/// 获取初始化器成员的名称，优先检查白名单别名
	/// 对于属性：检查 setter 的白名单别名（初始化器是设置值）
	/// 对于字段：检查字段本身的白名单别名
	/// </summary>
	private static string GetInitializerMemberName(IPropertySymbol property)
	{
		// BuildPropertyWriteTarget is reached after the bound setter was validated. A property
		// assignment therefore always has a concrete setter symbol for whitelist lookup.
		if (TryGetWhiteListValue(WhiteList.Members, property.SetMethod!, out _, out var entry) &&
			entry.Op == Op.Alias)
			return entry.Value!;

		if (Util.TryGetJazorImportRuntimeName(property.SetMethod!, out var runtimeName))
			return runtimeName;

		return Util.GetConfigOrSymbolName(property);
	}

	/// <summary>
	/// 获取方法的名称，优先检查白名单别名
	/// </summary>
	private static string GetMethodConfigOrWhiteListName(IMethodSymbol method)
	{
		// 1. 先检查白名单别名
        if (TryGetWhiteListValue(WhiteList.Members, method, out _, out var entry) &&
            entry.Op == Op.Alias)
			return entry.Value!;

		if (Util.TryGetJazorImportRuntimeName(method, out var runtimeName))
			return runtimeName;

		// 2. 再检查特性配置
		return Util.GetConfigOrSymbolName(method);
	}

	private bool TryGetCurrentModuleDeclaredName(ISymbol symbol, out string name)
	{
		name = null!;
		if (_moduleDeclaredNames is null)
			return false;

		return _moduleDeclaredNames.TryGetValue(symbol.OriginalDefinition, out name);
	}

	private string GetCurrentModuleDeclaredOrConfigName(ISymbol symbol)
	{
		if (symbol is IMethodSymbol { MethodKind: MethodKind.LocalFunction })
			return GetJavaScriptBindingName(symbol);

		if (TryGetCurrentModuleDeclaredName(symbol, out var declaredName))
			return declaredName;
		if (LibraryImports?.ContainsMember(symbol) == true)
			return LibraryImports.GetMemberName(symbol);

		return Util.TryGetJazorImportRuntimeName(symbol, out var runtimeName)
			? runtimeName
			: Util.GetConfigOrSymbolName(symbol);
	}

	private static string? GetTypeConfigOrWhiteListName(ITypeSymbol symbol)
	{
		string? name = null;

		// 先查询白名单
		var displayName = symbol.OriginalDefinition.ToDisplayString(Format.NameFormat);
        if (TryGetWhiteListValue(WhiteList.Types, displayName, out _, out var entry) &&
            entry.Op == Op.Alias)
			name = entry.Value!;

		// 再取特性配置
		if (string.IsNullOrEmpty(name))
		{
			var metadata = Util.GetJavaScriptNameMetadata(symbol);
			return metadata.HasBoundary ? null : metadata.ExplicitName ?? symbol.Name;
		}

		return name;
	}

	private static string? GetModuleImportPath(ITypeSymbol symbol)
		=> Util.GetECMAScriptModuleImportPath(symbol);

	private const string ModuleCatalogMetadataName = "Jazor.Generated.ModuleCatalog";

	/// <summary>
	/// Determines the artifact carrier for an ECMAScript module symbol without inferring from its
	/// path. A bare logical path can belong to either a JS resource manifest or a pure Jazor
	/// ModuleCatalog, so the owning assembly is the only authoritative boundary.
	/// </summary>
	private bool UsesModuleCatalogImport(ISymbol symbol)
	{
		// A declaration-level external path is authoritative. This check must happen before
		// assembly carrier probing because a binding assembly may also expose a ModuleCatalog for
		// its own generated modules.
		if (Util.IsExternalECMAScriptImport(symbol))
			return false;

		for (ISymbol? current = symbol; current is not null; current = current.ContainingType)
		{
			if (current is not ITypeSymbol currentType || !Util.IsECMAScriptModuleType(currentType))
				continue;

			var assembly = currentType.ContainingAssembly;
			if (_moduleRootType is not null &&
				SymbolEqualityComparer.Default.Equals(assembly, _moduleRootType.ContainingAssembly))
			{
				// The current compilation is being lowered into its own catalog by ESGenerator.
				return true;
			}

			// A current-assembly module may use the same metadata attributes as a resource
			// library. Assembly ownership wins: it is emitted into this compilation's catalog,
			// so it must not be reclassified as an external ESM import and import itself.
			return assembly.GetTypeByMetadataName(ModuleCatalogMetadataName) is not null;
		}

		return false;
	}

	private Identifier BindResolvedModuleImport(
		SenseArgument context,
		ISymbol symbol,
		string modulePath,
		string importedName)
	{
		// A helper can be declared in an external CLR assembly yet resolve to the current
		// generated module. The output path is authoritative for this local binding case.
		if (context.IsCurrentModuleImport(modulePath))
			return context.BindImportSpecifier(modulePath, importedName);

		var usesModuleCatalog = UsesModuleCatalogImport(symbol);
		if (!usesModuleCatalog)
		{
			for (ISymbol? styleOwner = symbol; styleOwner is not null; styleOwner = styleOwner.ContainingType)
			{
				foreach (var styleSpecifier in Util.GetStyleSpecifiers(styleOwner))
					_registerStyleSpecifier?.Invoke(styleSpecifier);
			}
		}

		// Member-level external declarations can project multiple C# signatures for the
		// same export. Bind those signatures consistently, including the inline variants.
		return usesModuleCatalog
			? context.BindModuleCatalogImportSpecifier(modulePath, importedName)
			: context.BindExternalImportSpecifier(modulePath, importedName,
				forceAlias: symbol is not ITypeSymbol &&
					Util.GetECMAScriptModuleImportPath(symbol) is not null &&
					Util.IsExternalECMAScriptImport(symbol));
	}

	internal bool HasGeneratedBaseBinding(INamedTypeSymbol type)
		=> type.ContainingType is { IsStatic: true } module &&
		   type.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal &&
		   Util.IsECMAScriptModuleType(module) &&
		   !Util.IsExternalECMAScriptImport(module) &&
		   !string.IsNullOrEmpty(GetModuleImportPath(module)) &&
		   UsesModuleCatalogImport(type);

	internal Expression BuildGeneratedBaseReference(INamedTypeSymbol type, SenseArgument context)
		=> BindResolvedModuleImport(context, type, GetModuleImportPath(type.ContainingType)!, Util.GetConfigOrSymbolName(type));

	internal bool HasHostBaseBinding(INamedTypeSymbol type)
		=> Util.IsECMAScriptHostType(type) && !IsStructuralType(type) && BuildFullTypeName(type) is not null;

	internal Expression BuildHostBaseReference(INamedTypeSymbol type, SenseArgument context)
		=> BuildFullTypeName(type, context)!;


	private static bool ShouldFlattenRuntimeNestedType(ITypeSymbol symbol)
	{
		if (symbol is not INamedTypeSymbol namedType || namedType.ContainingType is null)
			return false;

		// 当前编译器的声明侧会把用户代码中的成员类型扁平化为顶层运行时声明，
		// 因此引用侧也必须使用同一个运行时名，不能继续保留 Outer.Inner 链。
		// ECMAScript 运行时嵌套类型分两类：
		// - [ECMAScriptModule] 宿主：声明侧已经发成同模块的顶层 named export，
		//   引用侧必须按同一名字直接导入，不能依赖 Outer.Inner 模块对象。
		// - 真实 JS 宿主（例如 Intl.*）：层级本身就是运行时对象结构，仍需保留。
		if (namedType.ContainingType.IsStatic &&
			HasEcmascriptSupportMarker(namedType.ContainingType))
			return !string.IsNullOrWhiteSpace(GetEffectiveModuleImportPath(namedType));

		return true;
	}

	/// <summary>
	/// 获取类型在运行时应归属的模块路径。
	///
	/// 对于被声明侧扁平化成顶层导出的嵌套类型，模块路径并不写在嵌套类型自身，
	/// 而是写在它所属的外层模块类上。因此这里需要沿包含链向上追溯，
	/// 让引用侧也能从同一个模块导入那个扁平化后的运行时名字。
	/// </summary>
	private static string? GetEffectiveModuleImportPath(ITypeSymbol symbol)
	{
		for (var current = symbol; current is not null; current = current.ContainingType)
		{
			var modulePath = GetModuleImportPath(current);
			if (!string.IsNullOrWhiteSpace(modulePath))
				return modulePath;
		}

		return null;
	}

	private Expression? BuildFullTypeName(ITypeSymbol symbol, SenseArgument? context = null)
	{
		if (context is { } libraryContext && LibraryImports is { } libraries &&
			libraries.TryGetTypeBinding(symbol, out var libraryPath, out var libraryExport))
		{
			if (TryGetCurrentModuleDeclaredName(symbol, out var localLibraryType))
				return new Identifier(localLibraryType);
			return libraryContext.BindModuleCatalogImportSpecifier(libraryPath, libraryExport);
		}
		var namedTypeSymbol = symbol as INamedTypeSymbol;
		if (namedTypeSymbol is not null)
			Host?.ObserveTypeReference(namedTypeSymbol, context ?? SenseArgument.Default);

		if (namedTypeSymbol is not null &&
			TryGetCurrentModuleDeclaredName(namedTypeSymbol, out var moduleDeclaredTypeName))
		{
			return new Identifier(moduleDeclaredTypeName);
		}

		if (ShouldFlattenRuntimeNestedType(symbol))
		{
			var flatName = GetTypeConfigOrWhiteListName(symbol);
			if (string.IsNullOrEmpty(flatName))
				return null;

			if (GlobalRuntimeTypeNames.Contains(flatName!))
				return new Identifier(flatName!);

			var modulePath = GetEffectiveModuleImportPath(symbol);
			if (!string.IsNullOrEmpty(modulePath))
			{
				if (context is { } importContext)
					return BindResolvedModuleImport(importContext, symbol, modulePath!, flatName!);
			}

			return new Identifier(flatName!);
		}

		var queue = new Stack<string>();
		var type = symbol;
		while (type is not null)
		{
			if (_moduleRootType is not null &&
				SymbolEqualityComparer.Default.Equals(type, _moduleRootType))
				break;

			var name = GetTypeConfigOrWhiteListName(type);
			if (string.IsNullOrEmpty(name))
				break;

			var modulePath = GetModuleImportPath(type);
			if (!string.IsNullOrEmpty(modulePath))
			{
				// The loop exits before processing _moduleRootType, so every module path here
				// belongs to an external runtime type and can be imported when a context exists.
				if (context is { } importContext)
					return BindResolvedModuleImport(importContext, type, modulePath!, name!);

				queue.Push(name!);
				break;
			}

			queue.Push(name!);

			type = type.ContainingType;
		}

		Expression? expr = null;
		if (queue.Count > 0)
		{
			expr = new Identifier(queue.Pop());
			while (queue.Count > 0)
			{
				var property = new Identifier(queue.Pop());
				expr = new MemberExpression(expr, property, computed: false, optional: false);
			}
		}
		return expr;
	}

	private Expression BuildRuntimeTypeTokenExpression(IOperation operation, ITypeSymbol typeSymbol, SenseArgument argument)
	{
		var displayName = typeSymbol.ToDisplayString(Format.NameFormat);
		if (typeSymbol is ITypeParameterSymbol)
			return HandleTransformationFailure<Expression>(operation,
				$"Type '{displayName}' does not expose a stable runtime type token because generic type parameters are erased. Pass an explicit concrete token or a discriminator.");

		if (typeSymbol is INamedTypeSymbol namedType && IsStructuralType(namedType))
		{
			return HandleTransformationFailure<Expression>(
				operation,
				$"Type '{typeSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat)}' does not expose a stable runtime type token because structural lowering is in effect. Use property/positional contracts instead of typeof(...).");
		}

		// These shapes erase to existing values or module members; there is no declaration
		// whose constructor could act as a public token.
		if (IsLoweredReadonlyStruct(typeSymbol) || typeSymbol.IsTupleType || typeSymbol.IsAnonymousType ||
			typeSymbol.TypeKind is TypeKind.Interface or TypeKind.Enum ||
			typeSymbol.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T ||
			typeSymbol is INamedTypeSymbol erasedUnion && Util.IsHostErasedUnionType(erasedUnion) ||
			typeSymbol is INamedTypeSymbol { IsStatic: true } &&
			(Util.IsECMAScriptModuleType(typeSymbol) || !HasEcmascriptSupportMarker(typeSymbol)))
		{
			return HandleTransformationFailure<Expression>(
				operation,
				$"Type '{typeSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat)}' does not expose a stable runtime type token in JavaScript conversion.");
		}

		if (TryGetWhiteListRuntimeValueCarrier(typeSymbol, out _))
		{
			return HandleTransformationFailure<Expression>(
				operation,
				$"Type '{displayName}' does not expose a stable runtime type token because its internal value carrier does not represent the CLR type and its mapped members.");
		}

		var (mapper, typeName) = GetMapperType(typeSymbol);
		switch (mapper)
		{
			case TypeMapper.String:
			case TypeMapper.Number:
			case TypeMapper.BigInt:
			case TypeMapper.Boolean:
			case TypeMapper.Date:
			case TypeMapper.Map:
			case TypeMapper.Set:
			case TypeMapper.Array:
				return new Identifier(typeName);
			case TypeMapper.Class:
				RejectUnsupportedTypeFallback(operation, typeSymbol, "typeof type token");
				RejectAmbiguousRuntimeTypeFilter(operation, typeSymbol, "typeof type token");
				return BuildFullTypeName(typeSymbol, argument) ?? new Identifier(typeName);
			default:
				return HandleTransformationFailure<Expression>(
					operation,
					$"Type '{typeSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat)}' does not expose a stable runtime type token in JavaScript conversion.");
		}
	}

	private bool TryBuildImportedModuleMember(
		ITypeSymbol containingType,
		string memberName,
		SenseArgument context,
		out Expression? expression)
		=> TryBuildImportedModuleMember(containingType, memberName, context, out expression, member: null);

	private bool TryBuildImportedModuleMember(
		ITypeSymbol containingType,
		string memberName,
		SenseArgument context,
		out Expression? expression,
		ISymbol? member)
	{
		expression = null;
		if (LibraryImports is { } libraries &&
			libraries.TryGetTypeBinding(containingType, out _, out _))
		{
			var host = BuildFullTypeName(containingType, context)!;
			var name = member is null ? memberName : libraries.GetMemberName(member);
			expression = member is IFieldSymbol field
				? BuildFieldAccess(host, field, name, optional: false)
				: new MemberExpression(host, new Identifier(name), false, false);
			return true;
		}
		// Generated bindings may put each export on its own ESM entry point. Resolve the
		// declaration-level path first, then retain the historical containing-type fallback.
		// 组件级入口优先，类型级入口作为兼容回退。
		var modulePath = member is not null
			? Util.GetECMAScriptModuleImportPath(member) ?? GetModuleImportPath(containingType)
			: GetModuleImportPath(containingType);
		if (string.IsNullOrWhiteSpace(modulePath))
			return false;

		if (IsCurrentModuleType(containingType))
			return false;

		// "default" is valid only on this cross-module import path. AstConverter still rejects a
		// C# module member that attempts to declare `export default`, so importing an existing ESM
		// default does not silently broaden Jazor's own module export contract.
		// 这里只允许跨模块消费既有 default export；Jazor 自身模块仍只声明 named export。
		expression = BindResolvedModuleImport(context, member ?? containingType, modulePath!, memberName);
		return true;
	}

	private bool IsCurrentModuleType(ITypeSymbol? type)
	{
		if (_moduleRootType is null || type is null)
			return false;

		for (var current = type; current is not null; current = current.ContainingType)
		{
			if (SymbolEqualityComparer.Default.Equals(current, _moduleRootType) ||
				SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, _moduleRootType.OriginalDefinition))
				return true;
		}

		return false;
	}

	/// <summary>
	/// 为 ECMAScript 运行时静态成员选择最终宿主。
	///
	/// 这里解决的是“声明宿主”和“真实 JS 宿主”不一定相同的问题：
	/// - 普通映射场景应优先使用运行时宿主，例如 <c>System.Console -> console</c>。
	/// - 如果静态成员声明在基类/泛型基类上，而调用点实际使用的是更具体的运行时类型，
	///   则必须保留那个更具体的宿主，例如
	///   <c>TypedArray&lt;T, TArray&gt;</c> 上声明的成员，在
	///   <c>Uint8Array.Of(...)</c> / <c>Uint8Array.BYTES_PER_ELEMENT</c> 上
	///   仍应输出到 <c>Uint8Array</c>。
	///
	/// 选择顺序：
	/// 1. 先从声明宿主推导一个稳定的运行时宿主。
	/// 2. 再从调用点语法定位 symbol，并恢复“用户真正写下的宿主类型”。
	/// 3. 只有当调用点宿主与声明宿主在继承/接口/泛型原型定义上兼容时，才允许覆盖。
	/// 4. 语义宿主无法恢复时不猜测源码标识符，交给后续 symbol-based 路径处理。
	/// </summary>
	private bool TryBuildPreferredRuntimeStaticMemberAccess(
		ISymbol symbol,
		SyntaxNode syntax,
		SemanticModel semanticModel,
		string memberName,
		SenseArgument? context,
		out Expression? expression)
	{
		expression = null;
		var isRuntime = Util.IsECMAScriptRuntimeSymbol(symbol);
		if (!isRuntime)
			return false;

		var hostType = symbol switch
		{
			IMethodSymbol { IsStatic: true } method => method.ReceiverType ?? method.ContainingType,
			_ => symbol.ContainingType!
		};

		var runtimeHost = TryBuildRuntimeHostExpression(hostType, context);
		if (runtimeHost is null)
			return false;

		// 优先用语义模型恢复调用点宿主，而不是只信语法文本。
		// 这样 using Bytes = Uint8Array 这类别名最终仍会落到 Uint8Array，而不是 Bytes。
		var sourceHostType = TryGetStaticSourceHostTypeFromSyntax(syntax, semanticModel);
		if (sourceHostType is not null &&
			IsStaticHostOverrideCompatible(sourceHostType, hostType))
		{
			var sourceRuntimeHost = TryBuildRuntimeHostExpression(sourceHostType, context);
			if (sourceRuntimeHost is not null)
			{
				expression = BuildAliasedPropertyAccess(sourceRuntimeHost, memberName, optional: false);
				return true;
			}
		}

		// The normal runtime-host path immediately following this preference probe already
		// resolves self-typed generic hosts. This method only claims a source-host override.
		return false;
	}

	/// <summary>
	/// 从静态访问的语法节点中恢复调用点宿主对应的语义类型。
	///
	/// 这里不能只取语法文本：
	/// - <c>Bytes.Of(...)</c> 里的 <c>Bytes</c> 可能是 using alias；
	/// - <c>Namespace.Type.Member</c> / <c>Outer.Inner.Member</c> 需要拿到最终绑定后的类型；
	/// - Roslyn 在属性、方法组、调用三种静态访问上给出的 syntax 颗粒度并不一致。
	/// </summary>
	private static INamedTypeSymbol? TryGetStaticSourceHostTypeFromSyntax(SyntaxNode syntax, SemanticModel semanticModel)
	{
		var targetSyntax = syntax switch
		{
			InvocationExpressionSyntax invocation when invocation.Expression is MemberAccessExpressionSyntax memberAccess => memberAccess.Expression,
			MemberAccessExpressionSyntax memberAccess => memberAccess.Expression,
			_ => null
		};
		if (targetSyntax is null)
			return null;

		// For a bound static member access the receiver syntax denotes a type. Roslyn resolves
		// type aliases to that target in SymbolInfo, so no syntax-name or alias registry is needed.
		return semanticModel.GetSymbolInfo(targetSyntax).Symbol as INamedTypeSymbol;
	}

	/// <summary>
	/// 判断调用点宿主是否可以安全覆盖声明宿主。
	///
	/// 允许覆盖的前提是：调用点宿主必须就是声明宿主本身，或者能通过
	/// “继承链 / 接口实现 / 泛型原型定义一致”证明两者属于同一套运行时 API。
	/// 这样既能支持基类声明、子类复用的静态成员，也能避免把无关类型错误改写到一起。
	/// </summary>
	private static bool IsStaticHostOverrideCompatible(INamedTypeSymbol sourceHostType, ITypeSymbol declaredHostType)
	{
		if (SymbolEqualityComparer.Default.Equals(sourceHostType, declaredHostType) ||
			SymbolEqualityComparer.Default.Equals(sourceHostType.OriginalDefinition, declaredHostType.OriginalDefinition))
			return true;

		for (var current = sourceHostType.BaseType; current is not null; current = current.BaseType)
		{
			if (SymbolEqualityComparer.Default.Equals(current, declaredHostType) ||
				SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, declaredHostType.OriginalDefinition))
				return true;
		}

		return sourceHostType.AllInterfaces.Any(@interface =>
			SymbolEqualityComparer.Default.Equals(@interface.OriginalDefinition, declaredHostType.OriginalDefinition));
	}

	private static string? TryExtractExtensionReceiverDisplayName(ITypeSymbol type)
	{
		var display = type.OriginalDefinition.ToDisplayString(Format.NameFormat);
		const string marker = ".extension(";
		var start = display.IndexOf(marker, System.StringComparison.Ordinal);
		if (start < 0)
			return null;

		start += marker.Length;
		var end = display.LastIndexOf(')');
		return display.Substring(start, end - start);
	}

	private static string? TryGetTypeAliasFromWhiteList(string displayName)
	{
        if (TryGetWhiteListValue(WhiteList.Types, displayName, out _, out var entry) &&
            entry.Op == Op.Alias)
			return entry.Value;

		return null;
	}

	/// <summary>
	/// 尝试从“自类型泛型约束”里恢复真实运行时宿主。
	///
	/// 典型例子是 <c>TypedArray&lt;T, TArray&gt;</c>：
	/// 静态成员声明在泛型基类上，但第二个类型参数才是真正的 JS 构造器，
	/// 例如 <c>Uint8Array</c>、<c>BigInt64Array</c>。
	///
	/// 这里不靠类型名硬编码，而是查找“某个类型参数的约束再次引用了当前泛型定义本身”。
	/// 一旦命中这种 self-typed 约束，并且对应类型实参本身也是 ECMAScript 运行时类型，
	/// 就把它视为更具体的最终宿主。
	/// </summary>
	private static ITypeSymbol? TryGetSpecializedRuntimeHostType(ITypeSymbol type)
	{
		if (type is not INamedTypeSymbol namedType || !namedType.IsGenericType)
			return null;

		var originalDefinition = namedType.OriginalDefinition;
		var count = System.Math.Min(namedType.TypeParameters.Length, namedType.TypeArguments.Length);
		for (var index = 0; index < count; index++)
		{
			var typeArgument = namedType.TypeArguments[index];
			if (typeArgument.TypeKind == TypeKind.TypeParameter)
				continue;

			var typeParameter = namedType.TypeParameters[index];
			var matchesSelfTypedConstraint = typeParameter.ConstraintTypes.Any(constraintType =>
				constraintType is INamedTypeSymbol constraintNamed &&
				SymbolEqualityComparer.Default.Equals(constraintNamed.OriginalDefinition, originalDefinition));
			if (!matchesSelfTypedConstraint)
				continue;

			// A concrete self type is necessarily named and inherits the protocol from this generic
			// definition. Uint8Array therefore carries TypedArray's marker through its base chain.
			if (Util.HasECMAScriptSupportMarkerBaseType((INamedTypeSymbol)typeArgument))
				return typeArgument;
		}

		return null;
	}

	/// <summary>
	/// 根据现有类型映射推导运行时宿主表达式。
	///
	/// 这里不引入额外的 StaticHost 表，直接复用当前设计里已经稳定存在的两类信息：
	/// - 类型别名白名单，例如 <c>System.Console -> console</c>
	/// - ECMAScript 扩展宿主上的接收者类型
	/// </summary>
	private Expression? TryBuildRuntimeHostExpression(ITypeSymbol type, SenseArgument? context = null)
	{
		// 先尝试恢复“语义上更具体”的运行时宿主。
		// 这能避开 C# using 类型别名等纯语法名字，把 TypedArray<T, TArray> 正确落到 Uint8Array 之类的真实 JS host。
		var specializedRuntimeHostType = TryGetSpecializedRuntimeHostType(type);
		if (specializedRuntimeHostType is not null)
		{
			var specializedHost = BuildFullTypeName(specializedRuntimeHostType, context);
			if (specializedHost is not null)
				return specializedHost;
		}

		// 优先走现有类型映射。
		// 这条路径已经覆盖白名单别名、模块导入和名称边界，能直接复用当前设计。
		var host = BuildFullTypeName(type, context);
		if (host is not null)
			return host;

		// 兜底处理 ECMAScript 扩展宿主。
		// 某些 API 的声明宿主不是最终 JS 对象本身，而是 extension(receiver) 这种桥接类型。
		var receiverDisplayName = TryExtractExtensionReceiverDisplayName(type);
		if (string.IsNullOrEmpty(receiverDisplayName))
			return null;

		var alias = TryGetTypeAliasFromWhiteList(receiverDisplayName!);
		return string.IsNullOrEmpty(alias) ? null : new Identifier(alias!);
	}

	private static string GetRuntimeHostSourceName(ITypeSymbol type)
		// Bound runtime methods always have a named receiver or containing type.
		=> type.Name;

	private Expression? TryBuildExtensionHostTarget(IMethodSymbol method, SenseArgument? context)
	{
		if (!method.IsStatic ||
			!Util.IsECMAScriptRuntimeSymbol(method))
			return null;

		if (method.ReceiverType is null)
			return null;

		return TryBuildRuntimeHostExpression(method.ReceiverType, context);
	}

	// The extension block is a Roslyn declaration container. At runtime its
	// authored functions live on the enclosing class or as private module bindings.
	private Expression? TryBuildSourceExtensionCallee(IMethodSymbol method)
	{
		if (SourceExtensionMember.GetAuthoredMethod(method) is not { } authoredMethod)
			return null;
		var block = authoredMethod.ContainingType;
		if (TryGetCurrentModuleDeclaredName(authoredMethod, out var helper))
			return new Identifier(helper);
		if (!TryGetCurrentModuleDeclaredName(block.ContainingType, out var owner))
			return null;
		return BuildAliasedPropertyAccess(new Identifier(owner), SourceExtensionMember.GetHelperName(authoredMethod), optional: false);
	}

	private Expression? TryBuildSourceExtensionCall(IMethodSymbol method, Expression? instance, List<Expression> arguments)
	{
		var callee = TryBuildSourceExtensionCallee(method);
		if (callee is null)
			return null;

		// The receiver precedes the source-order argument evaluation sequence.
		var operands = new List<Expression>(arguments.Count + (instance is null ? 0 : 1));
		if (instance is not null)
			operands.Add(instance);
		operands.AddRange(arguments);
		return new CallExpression(callee, NodeList.From(operands), optional: false);
	}

	private bool TryBuildImportedModulePropertyAccess(IPropertySymbol property, SenseArgument context, out Expression? expression)
	{
		expression = null;
		if (LibraryImports?.ContainsMember(property) == true)
		{
			expression = new MemberExpression(BuildFullTypeName(property.ContainingType, context)!,
				new Identifier(LibraryImports.GetMemberName(property)), false, false);
			return true;
		}
		var explicitImportName = Util.GetSymbolConfigName(property.GetMethod!) ?? Util.GetSymbolConfigName(property);
		if (!string.IsNullOrEmpty(explicitImportName))
			return TryBuildImportedModuleMember(property.ContainingType, explicitImportName!, context, out expression, property);

		var getterName = GetMethodConfigOrWhiteListName(property.GetMethod!);
		if (!TryBuildImportedModuleMember(property.ContainingType, getterName, context, out var getter, property) ||
			getter is null)
			return false;

		expression = new CallExpression(getter, NodeList.Empty<Expression>(), optional: false);
		return true;
	}

	private bool TryBuildCurrentModulePropertyGetterCall(IPropertySymbol property, out Expression? expression)
	{
		expression = null;
		if (!TryGetCurrentModuleDeclaredName(property.GetMethod!, out var getterName))
			return false;

		expression = new CallExpression(new Identifier(getterName), NodeList.Empty<Expression>(), optional: false);
		return true;
	}

	private bool TryBuildCurrentModulePropertySetterCall(IPropertySymbol property, Expression value, out Expression? expression)
	{
		expression = null;
		if (!property.IsStatic || property.SetMethod is null)
			return false;

		if (!TryGetCurrentModuleDeclaredName(property.SetMethod, out var setterName))
			return false;

		expression = new CallExpression(new Identifier(setterName), NodeList.From(value), optional: false);
		return true;
	}

	private bool IsCurrentModuleRuntimeIndexer(IPropertySymbol property)
		=> !property.IsStatic &&
			(property.IsIndexer || property.Parameters.Length > 0) &&
			(TryGetCurrentModuleDeclaredName(property.ContainingType, out _) || LibraryImports?.ContainsMember(property) == true);

	private void RejectUnboundRangeIndexer(IPropertyReferenceOperation operation)
	{
		// A Range carries two Index values. JS computed access would coerce this object to a key.
		if (operation.Property.IsIndexer && operation.Property.Parameters.Length == 1 &&
			IsSystemRangeType(operation.Property.Parameters[0].Type))
			HandleTransformationFailure<Node>(operation,
				$"Range-based indexer '{operation.Property.OriginalDefinition.ToDisplayString(Format.NameFormat)}' must be bound to an emitted accessor or an explicit host mapping.");
	}

	private bool TryBuildCurrentModuleIndexerGetterCall(
		IPropertySymbol property,
		Expression? instance,
		IReadOnlyList<Expression> arguments,
		out Expression? expression)
	{
		expression = null;
		if (instance is null ||
			property.GetMethod is null ||
			!IsCurrentModuleRuntimeIndexer(property))
		{
			return false;
		}

		var helper = new MemberExpression(
			instance,
			new Identifier(LibraryImports?.ContainsMember(property.GetMethod) == true
				? LibraryImports.GetMemberName(property.GetMethod) : Util.GetMemberIndexerAccessorHelperName(property.GetMethod)),
			computed: false,
			optional: false);
		expression = new CallExpression(helper, NodeList.From(arguments), optional: false);
		return true;
	}

	private bool TryBuildCurrentModuleIndexerSetterCall(
		IPropertySymbol property,
		Expression? instance,
		IReadOnlyList<Expression> arguments,
		Expression value,
		out Expression? expression)
	{
		expression = null;
		if (instance is null ||
			property.SetMethod is null ||
			!IsCurrentModuleRuntimeIndexer(property))
		{
			return false;
		}

		var setterArguments = new List<Expression>(arguments.Count + 1);
		setterArguments.AddRange(arguments);
		setterArguments.Add(value);
		var helper = new MemberExpression(
			instance,
			new Identifier(LibraryImports?.ContainsMember(property.SetMethod) == true
				? LibraryImports.GetMemberName(property.SetMethod) : Util.GetMemberIndexerAccessorHelperName(property.SetMethod)),
			computed: false,
			optional: false);
		expression = new CallExpression(helper, NodeList.From(setterArguments), optional: false);
		return true;
	}

	private bool TryBuildImportedModulePropertySetterCall(IPropertySymbol property, SenseArgument context, Expression value, out Expression? expression)
	{
		expression = null;
		if (!property.IsStatic || property.SetMethod is null)
			return false;
		if (LibraryImports?.ContainsMember(property) == true)
		{
			var target = new MemberExpression(BuildFullTypeName(property.ContainingType, context)!,
				new Identifier(LibraryImports.GetMemberName(property)), false, false);
			expression = new AssignmentExpression(Operator.Assignment, target, value);
			return true;
		}

		var setterName = GetMethodConfigOrWhiteListName(property.SetMethod);
		if (!TryBuildImportedModuleMember(property.ContainingType, setterName, context, out var setter, property) ||
			setter is null)
			return false;

		expression = new CallExpression(setter, NodeList.From(value), optional: false);
		return true;
	}

	/// <summary>
	/// 归一化已经拼好的成员访问表达式，让方法组引用和普通调用共用同一套宿主规则。
	/// </summary>
	private Expression NormalizeRuntimeReceiverHostCallee(Expression callee, IMethodSymbol method)
	{
		var hostType = method.ReceiverType ?? method.ContainingType;
		if (callee is not MemberExpression { Object: Identifier identifier, Property: var property, Computed: var computed, Optional: var optional })
			return callee;

		var sourceName = GetRuntimeHostSourceName(hostType);
		if (!string.Equals(identifier.Name, sourceName, System.StringComparison.Ordinal))
			return callee;

		// 保留原成员名与可选/计算属性形态，只替换宿主部分。
		return new MemberExpression(TryBuildRuntimeHostExpression(hostType)!, property, computed, optional);
	}

	private Expression GetFieldName(IFieldSymbol symbol)
	{
		// CLR host constants have already passed through WhiteList above this fallback.
		// Keep source-defined constants on the shared literal path so there is only one
		// place that owns numeric width, string-enum and special-value semantics.
		if (symbol.IsConst)
			return BuildValueLiteral(symbol.Type, symbol.ConstantValue)!;

		return new Identifier(GetRuntimeFieldName(symbol));
	}

	private string GetRuntimeFieldName(IFieldSymbol field)
		=> TryGetCurrentModuleDeclaredName(field.ContainingType, out _)
			? Util.GetRuntimeClassFieldName(field)
			: GetCurrentModuleDeclaredOrConfigName(field);

	private bool IsPrivateRuntimeClassField(IFieldSymbol field)
	{
		if (field.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal ||
			Util.RequiresProtectedFieldStorage(field) ||
			field.ContainingType is null ||
			_moduleRootType is null ||
			SymbolEqualityComparer.Default.Equals(field.ContainingType.OriginalDefinition, _moduleRootType.OriginalDefinition))
		{
			return false;
		}

		return TryGetCurrentModuleDeclaredName(field.ContainingType, out _);
	}

	private static bool TryBuildStringEnumLiteral(IFieldSymbol symbol, out Expression expression)
	{
		expression = null!;
		if (!symbol.HasConstantValue ||
			symbol.ContainingType?.TypeKind != TypeKind.Enum ||
			!Util.IsStringEnumType(symbol.ContainingType))
			return false;

		expression = CreateStringLiteral(GetStringEnumLiteralText(symbol));
		return true;
	}

	private static bool TryBuildStringEnumValueLiteral(INamedTypeSymbol enumType, object value, out Expression expression)
	{
		expression = null!;
		if (!Util.IsStringEnumType(enumType))
			return false;

		foreach (var member in enumType.GetMembers().OfType<IFieldSymbol>())
		{
			if (!member.HasConstantValue ||
				!Equals(member.ConstantValue, value))
			{
				continue;
			}

			expression = CreateStringLiteral(GetStringEnumLiteralText(member));
			return true;
		}

		return false;
	}

	private static string GetStringEnumLiteralText(IFieldSymbol symbol)
	{
		// An empty ECMAScriptName on a string enum is a literal wire value.
		var metadata = Util.GetJavaScriptNameMetadata(symbol);
		return (metadata.HasECMAScriptNameAttribute ? metadata.ECMAScriptName : metadata.DescriptionName)
			?? symbol.Name;
	}

	private static bool IsErasedUnionProjectionProperty(IPropertySymbol property)
	{
		if (property.IsStatic ||
			property.Parameters.Length != 0 ||
			property.GetMethod is null ||
			!IsErasedUnionProjectionPropertyName(property.Name))
			return false;

		return property.ContainingType is INamedTypeSymbol namedType &&
			ImplementsErasedUnionContract(namedType);
	}

	private static bool IsErasedUnionProjectionPropertyName(string propertyName)
		=> propertyName == "Value" || propertyName.StartsWith("As", System.StringComparison.Ordinal);

	private static bool ImplementsErasedUnionContract(INamedTypeSymbol type)
	{
		return Util.IsHostErasedUnionType(type.OriginalDefinition);
	}

	private static bool IsUnsupportedUnionProjectionProperty(IPropertySymbol property)
	{
		if (property.IsStatic ||
			property.Parameters.Length != 0 ||
			property.GetMethod is null ||
			!IsErasedUnionProjectionPropertyName(property.Name) ||
			property.ContainingType is not INamedTypeSymbol namedType)
			return false;

		var originalDefinition = namedType.OriginalDefinition;
		if (Util.IsHostErasedUnionType(originalDefinition))
			return false;

		return Util.IsSystemUnionType(originalDefinition) ||
			Util.IsRuntimeIUnionType(originalDefinition);
	}

	private static Expression BuildAliasedPropertyAccess(Expression instance, string propertyName, bool optional)
	{
		return TryBuildComputedAliasProperty(propertyName, out var computedProperty)
			? new MemberExpression(instance, computedProperty, computed: true, optional: optional)
			: new MemberExpression(instance, new Identifier(propertyName), computed: false, optional: optional);
	}

	private Expression BuildFieldAccess(Expression instance, IFieldSymbol field, string fieldName, bool optional)
	{
		if (field.ContainingType.IsTupleType && field.CorrespondingTupleField is { } positionalField)
		{
			// ItemN and its friendly name denote one slot. The receiver's static tuple
			// view owns the emitted key even when the author spells the access as ItemN.
			var element = field.ContainingType.TupleElements.First(candidate =>
				SymbolEqualityComparer.Default.Equals(candidate.CorrespondingTupleField, positionalField));
			fieldName = GetTupleRuntimeFieldName(element);
		}
		if (!IsPrivateRuntimeClassField(field))
			return BuildAliasedPropertyAccess(instance, fieldName, optional);

		var storageName = RuntimeClassPrivateStorageNames.GetFieldStorageName(
			_runtimeClassPrivateStorage,
			field,
			fieldName);
		Expression storage = _runtimeClassPrivateStorage == RuntimeClassPrivateStorage.ProxySafeMangledProperties
			? new Identifier(storageName)
			: new PrivateIdentifier(storageName);
		return new MemberExpression(instance, storage, computed: false, optional: optional);
	}

	private static bool TryBuildComputedAliasProperty(string propertyName, out Expression property)
	{
		if (TryParseExplicitComputedAliasProperty(propertyName, out property, out _))
			return true;

		if (IsJavaScriptIdentifierName(propertyName))
		{
			property = null!;
			return false;
		}

		property = CreateStringLiteral(propertyName);
		return true;
	}

	private static string GetAliasedPropertyKey(string propertyName)
	{
		return TryParseExplicitComputedAliasProperty(propertyName, out _, out var propertyKey)
			? propertyKey
			: propertyName;
	}

	private static bool TryParseExplicitComputedAliasProperty(string propertyName, out Expression property, out string propertyKey)
	{
		property = null!;
		propertyKey = propertyName;
		if (propertyName.Length < 3 ||
			propertyName[0] != '[' ||
			propertyName[propertyName.Length - 1] != ']')
		{
			return false;
		}

		var inner = propertyName.Substring(1, propertyName.Length - 2).Trim();
		if (int.TryParse(inner, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var numericIndex))
		{
			propertyKey = numericIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
			property = new NumericLiteral(numericIndex, propertyKey);
			return true;
		}

		if (inner.Length >= 2 &&
			((inner[0] == '"' && inner[inner.Length - 1] == '"') ||
			 (inner[0] == '\'' && inner[inner.Length - 1] == '\'')))
		{
			propertyKey = inner.Substring(1, inner.Length - 2);
			property = CreateStringLiteral(propertyKey);
			return true;
		}

		return false;
	}

	private static bool IsJavaScriptIdentifierName(string name)
	{
		if (string.IsNullOrEmpty(name) ||
			!IsJavaScriptIdentifierStart(name[0]))
		{
			return false;
		}

		for (var index = 1; index < name.Length; index++)
		{
			var character = name[index];
			if (!IsJavaScriptIdentifierPart(character))
				return false;
		}

		return true;
	}

	private static bool IsJavaScriptIdentifierStart(char character)
		=> character == '_' ||
			character == '$' ||
			(character >= 'A' && character <= 'Z') ||
			(character >= 'a' && character <= 'z');

	private static bool IsJavaScriptIdentifierPart(char character)
		=> IsJavaScriptIdentifierStart(character) ||
			(character >= '0' && character <= '9');

	private static Expression BuildArrayFrom(Expression value) =>
		new CallExpression(
			new MemberExpression(new Identifier("Array"), new Identifier("from"), computed: false, optional: false),
			NodeList.From(value),
			optional: false);

	private static ThrowStatement BuildThrowTypeErrorStatement(string message)
	{
		var errorExpression = new NewExpression(
			new Identifier("TypeError"),
			NodeList.From<Expression>(CreateStringLiteral(message)));
		return new ThrowStatement(errorExpression);
	}

	private static ThrowStatement BuildArgumentNullThrowStatement(string parameterName)
		=> BuildArgumentNullTypeErrorThrowStatement(parameterName);

	private static ThrowStatement BuildArgumentNullTypeErrorThrowStatement(string parameterName)
		=> BuildThrowTypeErrorStatement(parameterName);

	private static bool IsEnumerableContractType(ITypeSymbol? typeSymbol)
		=> HasContractType(typeSymbol, static displayName =>
			displayName is "System.Collections.IEnumerable" or "System.Collections.Generic.IEnumerable<T>");

	private static bool IsDictionaryContractType(ITypeSymbol? typeSymbol)
		=> HasContractType(typeSymbol, static displayName =>
			displayName is "System.Collections.IDictionary" or "System.Collections.Generic.IDictionary<TKey, TValue>");

	private static bool IsSetContractType(ITypeSymbol? typeSymbol)
		=> HasContractType(typeSymbol, static displayName =>
			displayName is "System.Collections.Generic.ISet<T>");

	private static bool IsListLikeContractType(ITypeSymbol? typeSymbol)
	{
		if (IsDictionaryContractType(typeSymbol) || IsSetContractType(typeSymbol))
			return false;

		// ICollection 与 IEnumerable 归同一组，统一走可迭代物化路径；
		// 仅 IList 视为“可直接数组方法”的强契约。
		return HasContractType(typeSymbol, static displayName =>
			displayName is
				"System.Collections.IList" or
				"System.Collections.Generic.IList<T>");
	}

	private static bool HasContractType(ITypeSymbol? typeSymbol, Func<string, bool> matcher)
	{
		if (typeSymbol is null)
			return false;

		var pending = new Queue<ITypeSymbol>();
		var visited = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
		pending.Enqueue(typeSymbol);

		while (pending.Count > 0)
		{
			var current = pending.Dequeue();
			if (!visited.Add(current))
				continue;

			var displayName = current.OriginalDefinition.ToDisplayString(Format.NameFormat);
			if (matcher(displayName))
				return true;

			foreach (var iface in current.AllInterfaces)
				pending.Enqueue(iface);

			if (current is ITypeParameterSymbol typeParameter)
			{
				foreach (var constraint in typeParameter.ConstraintTypes)
					pending.Enqueue(constraint);
			}
		}

		return false;
	}

	private bool IsConcreteArrayLikeType(ITypeSymbol? typeSymbol)
	{
		if (typeSymbol is null)
			return false;

		return GetMapperType(typeSymbol).Mapper == TypeMapper.Array;
	}

	private static bool IsArrayProducingExpression(Expression expression)
	{
		switch (expression)
		{
			case ArrayExpression:
				return true;

			case NewExpression { Callee: Identifier { Name: "Array" } }:
				return true;

			case CallExpression { Callee: MemberExpression { Object: Identifier { Name: "Array" }, Property: Identifier { Name: "from" or "of" } } }:
				return true;

			case CallExpression { Callee: MemberExpression { Property: Identifier { Name: var methodName } } }:
				return FreshArrayResultMethodNames.Contains(methodName);

			default:
				return false;
		}
	}

	private bool TryBuildEnumerableArrayLikeIntrinsic(
		IMethodSymbol method,
		List<Expression> arguments,
		ITypeSymbol? sourceType,
		SenseArgument context,
		out Expression? expression)
	{
		expression = null;
		if (!EnumerableArrayLikeIntrinsics.TryGetValue(method.Name, out var intrinsic) ||
			method.Parameters.Length != intrinsic.ParameterCount ||
			method.Parameters[0].Type.OriginalDefinition.SpecialType != SpecialType.System_Collections_Generic_IEnumerable_T ||
			method.ContainingType.OriginalDefinition.ToDisplayString(Format.NameFormat) != "System.Linq.Enumerable" ||
			!TryGetWhiteListValue(WhiteList.Members, method, out _, out var memberEntry) ||
			memberEntry.Op is not (Op.Import or Op.Compile))
			return false;

		var sourceExpression = arguments[0];
		var sourceIsArrayProducingExpression = IsArrayProducingExpression(sourceExpression);
		var sourceIsEnumerableContract = IsEnumerableContractType(sourceType);
		var sourceSupportsArrayMethods =
			IsListLikeContractType(sourceType) ||
			(IsConcreteArrayLikeType(sourceType) && !sourceIsEnumerableContract) ||
			sourceIsArrayProducingExpression;

		var sourceParameter = new Identifier("__src");
		var sourceArgument = sourceParameter as Expression;

		// Enumerable 的 source 已由 Roslyn 绑定为 IEnumerable<T>。IEnumerable/ICollection 的
		// Array alias 不代表运行时必有 Array 方法；仅 IList、宿主 Array 或新数组结果可直通。
		var normalizedSource = sourceSupportsArrayMethods
			? sourceArgument
			: BuildArrayFrom(sourceArgument);

		Identifier? callbackParameter = null;
		Expression? callbackArgument = null;
		if (intrinsic.CallbackNullParameterName is not null)
		{
			callbackParameter = new Identifier("__callback");
			callbackArgument = callbackParameter;
		}

		Expression intrinsicExpression = intrinsic.ArrayMethodName is not null
			? BuildInstanceMethodCall(normalizedSource, intrinsic.ArrayMethodName, callbackArgument!)
			: sourceIsArrayProducingExpression ? sourceArgument : BuildArrayFrom(sourceArgument);
		if (method.Name == "ToList")
		{
			// ToList transfers a fresh Array into List<T> ownership. The runtime marker is the
			// interface-mutation contract; ToArray deliberately remains an unmarked fixed array.
			// 硬编码的 carrier 引用必须使用与声明一致的路径（含 clr/ 前缀），
			// 否则产物图边的键与 manifest 的模块键不一致。
			var markAsMutableListCarrier = context.BindProjectSourceImportSpecifier(
				"clr/System/RuntimeModule.js",
				"MarkAsMutableListCarrier");
			intrinsicExpression = new CallExpression(
				markAsMutableListCarrier,
				NodeList.From(intrinsicExpression),
				optional: false);
		}

		var statements = new List<Statement>
		{
			new IfStatement(
				new NonLogicalBinaryExpression(Operator.Equality, sourceParameter, Null),
				BuildArgumentNullThrowStatement("source"),
				null)
		};
		var parameters = new List<Node> { sourceParameter };
		var callArguments = new List<Expression> { sourceExpression };

		if (callbackParameter is not null)
		{
			parameters.Add(callbackParameter);
			callArguments.Add(arguments[1]);
			statements.Add(new IfStatement(
				new NonLogicalBinaryExpression(Operator.Equality, callbackParameter, Null),
				BuildArgumentNullThrowStatement(intrinsic.CallbackNullParameterName!),
				null));
		}

		statements.Add(new ReturnStatement(intrinsicExpression));
		var body = new FunctionBody(NodeList.From(statements), strict: true);
		var iife = new ArrowFunctionExpression(
			NodeList.From(parameters),
			body,
			expression: false,
			async: false);
		expression = new CallExpression(iife, NodeList.From(callArguments), optional: false);

		return true;
	}

	private static Expression BuildInstanceMethodCall(Expression instance, string methodName, params Expression[] arguments) =>
		new CallExpression(
			new MemberExpression(instance, new Identifier(methodName), computed: false, optional: false),
			NodeList.From(arguments),
			optional: false);

private static IOperation UnwrapImplicitConversions(IOperation operation)
{
	while (operation is IConversionOperation { IsImplicit: true } conversion)
		operation = conversion.Operand;

	return operation;
}

private const string PreserveAttributeFullName = "ECMAScript.PreserveAttribute";
private const string ECMAScriptInlineAttributeFullName = "ECMAScript.ECMAScriptInlineAttribute";

private static bool HasPreserveAttribute(IParameterSymbol parameter)
	=> parameter.GetAttributes().Any(static attribute =>
		attribute.AttributeClass!.ToDisplayString() == PreserveAttributeFullName);

	private static bool TryGetEcmascriptInlineTemplate(IMethodSymbol method, out string template)
	{
	foreach (var attribute in method.GetAttributes())
	{
		if (attribute.AttributeClass!.ToDisplayString() != ECMAScriptInlineAttributeFullName)
			continue;

		// ECMAScriptInlineAttribute has one declared string argument. The attribute may receive
		// null or whitespace, which deliberately disables the template and falls through.
		var value = (string?)attribute.ConstructorArguments[0].Value;
		if (!string.IsNullOrWhiteSpace(value))
		{
			template = value!;
			return true;
		}
	}

	template = string.Empty;
		return false;
	}

	private bool TryExpandEcmascriptParamsArgument(
	IMethodSymbol method,
	IArgumentOperation arg,
	SenseArgument argument,
		List<Expression> destination)
{
	if (!Util.IsECMAScriptRuntimeSymbol(method) ||
		!arg.Parameter!.IsParams ||
		arg.Parameter.Type is not IArrayTypeSymbol arrayType)
		return false;

	if (HasPreserveAttribute(arg.Parameter))
		return false;

	var value = UnwrapImplicitConversions(arg.Value);
	switch (value)
	{
			case IArrayCreationOperation { Initializer: not null } arrayCreation:
				foreach (var element in arrayCreation.Initializer.ElementValues)
					destination.Add(TranslateTupleForTarget(element, arrayType.ElementType, argument));
				return true;

			case ICollectionExpressionOperation collectionExpression:
				foreach (var element in collectionExpression.Elements)
					destination.Add(Translate<Expression>(element, argument));
				return true;
		}

		var spreadTarget = TranslateTupleForTarget(arg.Value, arg.Parameter.Type, argument);
		destination.Add(new SpreadElement(spreadTarget));
		return true;
	}

	private static bool TryExpandEcmascriptParamsArgument(
		IMethodSymbol method,
		IParameterSymbol? parameter,
		Expression value,
		List<Expression> destination)
	{
		if (!Util.IsECMAScriptRuntimeSymbol(method) ||
			parameter?.IsParams != true ||
			HasPreserveAttribute(parameter))
			return false;

		// Bound-argument canonicalization has already evaluated the source params value into a
		// stable cache. Spreading that cache preserves the same call contract without re-reading
		// or reconstructing the original collection expression.
		destination.Add(new SpreadElement(value));
		return true;
	}

	private bool TryBuildIntrinsicMethodInvocation(IInvocationOperation operation, IMethodSymbol method, Expression? instance, List<Expression> arguments, SenseArgument argument, out Expression? expression)
	{
		expression = null;
		if (TryBuildEcmascriptInlineExpression(method, instance, arguments, argument, out expression))
			return true;

		if (TryBuildEnumerableArrayLikeIntrinsic(
			method,
			arguments,
			operation.Arguments.Length > 0
				? UnwrapImplicitConversions(operation.Arguments[0].Value).Type
				: null,
			argument,
			out expression))
			return true;

		return TryBuildIntegerHexToStringIntrinsic(method, instance, arguments, out expression);
	}

	private bool TryBuildEcmascriptInlineExpression(IMethodSymbol method, Expression? instance, List<Expression> arguments, SenseArgument argument, out Expression? expression)
	{
		expression = null;
		if (!TryGetEcmascriptInlineTemplate(method, out var inlineTemplate))
			return false;

		var signature = method.OriginalDefinition.ToDisplayString(Format.NameFormat);
		var inlineArguments = CreateLegacyWhiteListArguments(method, arguments, instance);
		var importedIdentifierName = default(string);
		Identifier? importedBinding = null;
		var importOwner = Util.GetECMAScriptModuleImportPath(method) is not null
			? method
			: method.AssociatedSymbol ?? method;
		var memberImportPath = method.IsStatic
			? Util.GetECMAScriptModuleImportPath(importOwner)
			: null;
		var modulePath = method.IsStatic
			? memberImportPath ?? GetModuleImportPath(method.ContainingType)
			: null;
		if (!string.IsNullOrWhiteSpace(modulePath))
		{
			importedIdentifierName = Util.GetSymbolConfigName(method) ?? Util.GetConfigOrSymbolName(importOwner);
			if (!string.IsNullOrWhiteSpace(importedIdentifierName))
				importedBinding = BindResolvedModuleImport(argument, importOwner, modulePath!, importedIdentifierName!);
		}

		expression = InstantiateInlineTemplate(signature, inlineTemplate, inlineArguments, importedIdentifierName, importedBinding);
		return true;
	}

	private static bool TryBuildIntegerHexToStringIntrinsic(
		IMethodSymbol method,
		Expression? instance,
		IReadOnlyList<Expression> arguments,
		out Expression expression)
	{
		expression = null!;
		if (instance is null ||
			arguments.Count != 1 ||
			method.Name != nameof(object.ToString) ||
			arguments[0] is not StringLiteral formatLiteral ||
			method.ContainingType.SpecialType is not (SpecialType.System_Int32 or SpecialType.System_UInt32))
		{
			return false;
		}

		var format = formatLiteral.Value;
		var isUpperHex = format == "X";
		var isLowerHex = format == "x";
		if (!isUpperHex && !isLowerHex)
			return false;

		var numericSource = method.ContainingType.SpecialType == SpecialType.System_Int32
			? new NonLogicalBinaryExpression(Operator.UnsignedRightShift, instance, new NumericLiteral(0, "0"))
			: instance;
		var hexText = BuildInstanceMethodCall(numericSource, "toString", new NumericLiteral(16, "16"));
		expression = BuildInstanceMethodCall(hexText, isUpperHex ? "toUpperCase" : "toLowerCase");
		return true;
	}

	/// <summary>
	/// 处理数组元素访问操作，不支持多维数组
	/// C# 示例：
	/// array[0]        // 一维数组访问
	/// array[i, j]     // 多维数组访问（不支持）
	/// array[^1]       // 从末尾开始的索引访问
	/// 复杂情况：array[1..^4] 转换为 array.slice(1, array.length - 4)
	/// 转换结果：array[0]/不支持多维数组/array[array.length - 1]
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitArrayElementReference(IArrayElementReferenceOperation operation, SenseArgument argument)
	{
		var initializations = new List<Expression>();
		var expr = BuildArrayElementReadAccess(operation, argument, initializations);
		if (initializations.Count == 0)
			return WithOriginIfMissing(expr, operation);

		var expressions = new List<Expression>(initializations.Count + 1);
		expressions.AddRange(initializations);
		expressions.Add(expr);
		return WithOrigin(new SequenceExpression(NodeList.From(expressions)), operation);
	}

	private Expression BuildArrayElementReadAccess(
		IArrayElementReferenceOperation operation,
		SenseArgument argument,
		List<Expression> initializations)
	{
		Expression expr = Translate<Expression>(operation.ArrayReference, argument);
		for (var i = 0; i < operation.Indices.Length; i++)
		{
			var indexOperation = operation.Indices[i];
			expr = BuildArrayIndexAccess(operation, expr, indexOperation, argument, initializations);
		}

		return expr;
	}

	private Expression BuildArrayElementMutationTarget(
		IArrayElementReferenceOperation operation,
		SenseArgument argument,
		List<Expression> initializations,
		bool cacheForRepeatedReadWrite = false,
		bool snapshotLocals = false)
	{
		Expression expr = Translate<Expression>(operation.ArrayReference, argument);
		// 自定义 operator 会把复合更新展开成 target = helper(target, rhs)。
		// receiver、索引和中间维度必须先物化，确保 read/write 两端复用同一引用组成部分。
		if (cacheForRepeatedReadWrite)
		{
			expr = MaterializePropertyMutationOperand(
				expr,
				operation,
				argument,
				initializations,
				"array", snapshotLocals);
		}

		// Roslyn 只会为可赋值数组左值提供非空、非 Range 的索引集合；
		// array[Range] 是产生新数组的读取表达式，不会进入 mutation target。
		for (var i = 0; i < operation.Indices.Length; i++)
		{
			var indexOperation = operation.Indices[i];
			expr = BuildArrayIndexAccess(
				operation,
				expr,
				indexOperation,
				argument,
				initializations,
				cacheIndexForRepeatedReadWrite: cacheForRepeatedReadWrite, snapshotLocals: snapshotLocals);
			if (cacheForRepeatedReadWrite && i < operation.Indices.Length - 1)
			{
				expr = MaterializePropertyMutationOperand(
					expr,
					operation,
					argument,
					initializations,
					$"array{i + 1}");
			}
		}

		return expr;
	}

	private Expression BuildArrayIndexAccess(
		IOperation ownerOperation,
		Expression target,
		IOperation indexOperation,
		SenseArgument argument,
		List<Expression> initializations,
		bool cacheIndexForRepeatedReadWrite = false,
		bool snapshotLocals = false)
	{
		if (RequiresArrayReceiverCaching(indexOperation))
			target = MaterializePropertyMutationOperand(target, ownerOperation, argument, initializations, $"array{initializations.Count}");

		if (TryUnwrapArrayFromEndIndex(indexOperation, out var unary))
		{
			var lengthAccess = new MemberExpression(target, new Identifier("length"), computed: false, optional: false);
			var innerIndex = Translate<Expression>(unary.Operand, argument);
			Expression fromEndIndex = new NonLogicalBinaryExpression(Operator.Subtraction, lengthAccess, innerIndex);
			if (cacheIndexForRepeatedReadWrite)
			{
				fromEndIndex = MaterializePropertyMutationOperand(
					fromEndIndex,
					ownerOperation,
					argument,
					initializations,
					$"index{initializations.Count}");
			}
			return new MemberExpression(target, fromEndIndex, computed: true, optional: false);
		}

		if (indexOperation is IRangeOperation range)
		{
			var start = BuildArrayRangeBoundary(ownerOperation, target, range.LeftOperand, argument);
			var end = BuildArrayRangeBoundary(ownerOperation, target, range.RightOperand, argument);

			var slice = new MemberExpression(target, new Identifier("slice"), computed: false, optional: false);
			var args = NodeList.Empty<Expression>();
			if (start is not null && end is not null)
				args = NodeList.From(start, end);
			else if (start is not null)
				args = NodeList.From(start);
			else if (end is not null)
				args = NodeList.From<Expression>(new NumericLiteral(0, "0"), end);

			return new CallExpression(slice, args, optional: false);
		}

		if (IsSystemRangeType(indexOperation.Type))
		{
			var rangeType = (INamedTypeSymbol)indexOperation.Type!;
			var (offset, length) = BuildMaterializedRangeOffsetAndLength(
				ownerOperation,
				indexOperation,
				rangeType,
				() => new MemberExpression(target, new Identifier("length"), computed: false, optional: false),
				argument,
				initializations,
				ownerOperation);
			var slice = new MemberExpression(target, new Identifier("slice"), computed: false, optional: false);
			// Range.GetOffsetAndLength returns (offset, length), while Array.prototype.slice takes
			// (start, endExclusive). The projection is materialized above, so reusing its offset
			// for the end calculation preserves the single carrier invocation.
			var endExclusive = new NonLogicalBinaryExpression(Operator.Addition, offset, length);
			return new CallExpression(slice, NodeList.From(offset, endExclusive), optional: false);
		}

		if (IsSystemIndexType(indexOperation.Type))
		{
			var indexType = (INamedTypeSymbol)indexOperation.Type!;
			var length = new MemberExpression(target, new Identifier("length"), computed: false, optional: false);
			var offset = BuildMaterializedIndexOffset(ownerOperation, indexOperation, indexType, length, argument);
			return new MemberExpression(target, offset, computed: true, optional: false);
		}

		var indexCalculation = Translate<Expression>(indexOperation, argument);
		if (cacheIndexForRepeatedReadWrite)
		{
			indexCalculation = MaterializePropertyMutationOperand(
				indexCalculation,
				ownerOperation,
				argument,
				initializations,
				$"index{initializations.Count}", snapshotLocals);
		}
		return new MemberExpression(target, indexCalculation, computed: true, optional: false);
	}

	private Expression? BuildArrayRangeBoundary(
		IOperation ownerOperation,
		Expression target,
		IOperation? boundaryOperation,
		SenseArgument argument)
	{
		if (boundaryOperation is null)
			return null;

		if (TryUnwrapArrayFromEndIndex(boundaryOperation, out var fromEnd))
			return BuildArrayFromEndIndex(target, fromEnd, argument);

		// The language-level array range protocol uses numeric offsets. An implicit int -> Index
		// conversion belongs to that protocol and must not materialize a JIndex carrier.
		if (TryUnwrapFromStartIndexArgument(boundaryOperation, out var fromStart))
			return Translate<Expression>(fromStart, argument);

		// The only remaining valid range-boundary shape is a materialized System.Index.
		// Convert its carrier to the numeric offset expected by Array.prototype.slice.
		var indexType = (INamedTypeSymbol)boundaryOperation.Type!;
		var length = new MemberExpression(target, new Identifier("length"), computed: false, optional: false);
		return BuildMaterializedIndexOffset(ownerOperation, boundaryOperation, indexType, length, argument);
	}

	private static bool RequiresArrayReceiverCaching(IOperation indexOperation)
	{
		if (TryUnwrapArrayFromEndIndex(indexOperation, out _))
			return true;

		if (indexOperation is IRangeOperation range)
		{
			return RequiresArrayRangeBoundaryLength(range.LeftOperand) ||
				RequiresArrayRangeBoundaryLength(range.RightOperand);
		}

		// Stored Index/Range carriers call a mapper with receiver.length and therefore need a
		// stable receiver. Language-level ranges above only need caching when a boundary reads it.
		return IsSystemIndexType(indexOperation.Type) || IsSystemRangeType(indexOperation.Type);
	}

	private static bool RequiresArrayRangeBoundaryLength(IOperation? boundaryOperation)
	{
		if (boundaryOperation is null)
			return false;

		if (TryUnwrapArrayFromEndIndex(boundaryOperation, out _))
			return true;

		return IsSystemIndexType(boundaryOperation.Type) &&
			!TryUnwrapFromStartIndexArgument(boundaryOperation, out _);
	}

	private static bool TryUnwrapArrayFromEndIndex(IOperation? operation, out IUnaryOperation unary)
	{
		if (operation is IUnaryOperation { OperatorKind: UnaryOperatorKind.Hat } hat)
		{
			unary = hat;
			return true;
		}

		if (operation is IConversionOperation conversion)
			return TryUnwrapArrayFromEndIndex(conversion.Operand, out unary);

		unary = null!;
		return false;
	}

	private Expression BuildArrayFromEndIndex(Expression target, IUnaryOperation unary, SenseArgument argument)
	{
		var left = new MemberExpression(target, new Identifier("length"), computed: false, optional: false);
		var right = Translate<Expression>(unary.Operand, argument);
		return new NonLogicalBinaryExpression(Operator.Subtraction, left, right);
	}

	/// <summary>
	/// 处理非数组类型上的隐式 System.Index/System.Range 索引器引用。
	/// 这里不能裸写 JavaScript length/index/slice 语义，而要基于 Roslyn 提供的
	/// LengthSymbol / IndexerSymbol 做受控 lowering：
	/// - Index: 归一化为真实 int 偏移后，再走底层 indexer/read helper
	/// - Range: 归一化为 start/end-exclusive，再走底层 slice/indexer helper
	/// - 仅支持可直接归一化的语言级写法（如 `^1`、`1..^1`、隐式 int -> Index）
	/// - 显式的 System.Index/System.Range 值对象若不能在当前节点直接归一化，则拒绝生成
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitImplicitIndexerReference(IImplicitIndexerReferenceOperation operation, SenseArgument argument)
	{
		PrepareImplicitIndexerAccess(
			operation,
			operation,
			argument,
			cacheForRepeatedReadWrite: false,
			out var initializations,
			out var instance,
			out var arguments,
			out var hostType);

		var expr = BuildImplicitIndexerReadExpression(operation, instance, arguments, argument, hostType);
		if (initializations.Count == 0)
			return WithOriginIfMissing(expr, operation);

		var expressions = new List<Expression>(initializations.Count + 1);
		expressions.AddRange(initializations);
		expressions.Add(expr);
		return WithOrigin(new SequenceExpression(NodeList.From(expressions)), operation);
	}

	private void PrepareImplicitIndexerAccess(
		IImplicitIndexerReferenceOperation operation,
		IOperation ownerOperation,
		SenseArgument argument,
		bool cacheForRepeatedReadWrite,
		out List<Expression> initializations,
		out Expression instance,
		out List<Expression> arguments,
		out ITypeSymbol hostType)
	{
		initializations = [];
		// A valid bound implicit indexer always has a typed receiver.
		var resolvedHostType = operation.Instance.Type!;
		var translatedInstance = Translate<Expression>(operation.Instance, argument);

		if (cacheForRepeatedReadWrite || RequiresImplicitIndexerLengthAccess(operation.Argument))
			translatedInstance = MaterializePropertyMutationOperand(translatedInstance, ownerOperation, argument, initializations, "iinst");

		Expression? lengthExpr = null;
		Expression GetLengthExpr()
		{
			if (lengthExpr is not null)
				return lengthExpr;

			lengthExpr = BuildImplicitIndexerLengthAccess(operation, operation.LengthSymbol, translatedInstance, argument, resolvedHostType);
			return lengthExpr;
		}

		if (TryGetRangeArgument(operation.Argument, out var rangeArgument))
		{
			var startExpr = BuildImplicitRangeBoundaryExpression(operation, rangeArgument.LeftOperand, GetLengthExpr, argument)
				?? new NumericLiteral(0, "0");
			var endExpr = BuildImplicitRangeBoundaryExpression(operation, rangeArgument.RightOperand, GetLengthExpr, argument)
				?? GetLengthExpr();
			// Slice(start, length) consumes start twice: once as its first argument and once in
			// end - start. Materialize calls and other unstable boundaries before composing it.
			startExpr = MaterializePropertyMutationOperand(
				startExpr,
				ownerOperation,
				argument,
				initializations,
				"irange-start");
			arguments = BuildImplicitRangeArguments(startExpr, endExpr);
		}
		else if (IsSystemRangeType(operation.Argument.Type))
		{
			arguments = BuildMaterializedRangeArguments(
				operation,
				operation.Argument,
				GetLengthExpr,
				argument,
				ownerOperation,
				initializations);
		}
		else
		{
			var lengthForIndex = RequiresImplicitIndexerLengthAccess(operation.Argument)
				? GetLengthExpr()
				: null;
			arguments =
			[
				BuildImplicitIndexArgumentExpression(operation, operation.Argument, lengthForIndex, argument)
			];
		}

		if (!cacheForRepeatedReadWrite)
		{
			hostType = resolvedHostType;
			instance = translatedInstance;
			return;
		}

		for (var i = 0; i < arguments.Count; i++)
			arguments[i] = MaterializePropertyMutationOperand(arguments[i], ownerOperation, argument, initializations, $"iarg{i}");

		hostType = resolvedHostType;
		instance = translatedInstance;
	}

	private Expression BuildImplicitIndexerReadExpression(
		IImplicitIndexerReferenceOperation operation,
		Expression instance,
		List<Expression> arguments,
		SenseArgument argument,
		ITypeSymbol hostType)
	{
		var usage = TryGetRangeArgument(operation.Argument, out _) || IsSystemRangeType(operation.Argument.Type)
			? "implicit range access"
			: "implicit indexer access";
		return BuildListPatternBoundAccess(
			operation,
			operation.IndexerSymbol,
			instance,
			arguments,
			argument,
			usage,
			hostType);
	}

	private void PrepareImplicitIndexerSetterAccess(
		IImplicitIndexerReferenceOperation operation,
		IOperation ownerOperation,
		SenseArgument argument,
		bool cacheForRepeatedReadWrite,
		out List<Expression> initializations,
		out Expression instance,
		out List<Expression> arguments,
		out IPropertySymbol property,
		out ITypeSymbol hostType)
	{
		PrepareImplicitIndexerAccess(
			operation,
			ownerOperation,
			argument,
			cacheForRepeatedReadWrite,
			out initializations,
			out instance,
			out arguments,
			out hostType);

		// Assignable implicit indexer operations are bound by Roslyn to a property symbol.
		// Array element assignments use IArrayElementReferenceOperation instead.
		property = (IPropertySymbol)operation.IndexerSymbol;
	}

	private void PrepareImplicitIndexerMutationAccess(
		IImplicitIndexerReferenceOperation operation,
		IOperation ownerOperation,
		SenseArgument argument,
		out List<Expression> initializations,
		out Expression readExpression,
		out Expression instance,
		out List<Expression> arguments,
		out IPropertySymbol property)
	{
		PrepareImplicitIndexerSetterAccess(
			operation,
			ownerOperation,
			argument,
			cacheForRepeatedReadWrite: true,
			out initializations,
			out instance,
			out arguments,
			out property,
			out var hostType);

		readExpression = BuildImplicitIndexerReadExpression(operation, instance, arguments, argument, hostType);
	}

	private static bool RequiresImplicitIndexerLengthAccess(IOperation argumentOperation)
	{
		if (IsSystemRangeType(argumentOperation.Type))
			return true;

		return IsFromEndIndexArgument(argumentOperation) ||
			(IsSystemIndexType(argumentOperation.Type) &&
			 !TryUnwrapFromStartIndexArgument(argumentOperation, out _));
	}

	private static bool IsFromEndIndexArgument(IOperation operation)
	{
		if (operation is IUnaryOperation { OperatorKind: UnaryOperatorKind.Hat })
			return true;

		return operation is IConversionOperation conversion &&
			IsFromEndIndexArgument(conversion.Operand);
	}

	private Expression BuildImplicitIndexerSetterAssignment(
		IImplicitIndexerReferenceOperation operation,
		SenseArgument argument,
		IPropertySymbol property,
		Expression instance,
		List<Expression> arguments,
		Expression value)
	{
		var setter = property.SetMethod!;
		var setterArguments = new List<Expression>(arguments.Count + 1);
		setterArguments.AddRange(arguments);
		setterArguments.Add(value);

		var mapperExpr = GetWhiteListExpression(setter, argument, setterArguments, instance, out var setterAlias);
		if (mapperExpr is not null)
			return mapperExpr;

		if (TryBuildCurrentModuleIndexerSetterCall(property, instance, arguments, value, out var indexerSetterCall) &&
			indexerSetterCall is not null)
		{
			return indexerSetterCall;
		}

		if (string.IsNullOrEmpty(setterAlias))
			RejectUnsupportedRuntimeFallback(operation, setter, "implicit indexer assignment", operation.Instance.Type!);

		var target = BuildImplicitIndexerWriteTarget(operation, instance, arguments, property);
		return new AssignmentExpression(Operator.Assignment, target, value);
	}

	private Expression BuildImplicitIndexerWriteTarget(
		IImplicitIndexerReferenceOperation operation,
		Expression instance,
		List<Expression> arguments,
		IPropertySymbol property)
	{
		return new MemberExpression(instance, arguments[0], computed: true, optional: false);
	}

	private Expression BuildImplicitIndexerLengthAccess(
		IOperation ownerOperation,
		ISymbol lengthSymbol,
		Expression instance,
		SenseArgument argument,
		ITypeSymbol hostType)
	{
		return BuildListPatternBoundAccess(
			ownerOperation,
			lengthSymbol,
			instance,
			[],
			argument,
			"implicit indexer length access",
			hostType);
	}

	private Expression BuildImplicitIndexArgumentExpression(
		IOperation ownerOperation,
		IOperation argumentOperation,
		Expression? lengthExpr,
		SenseArgument argument)
	{
		if (TryBuildFromEndIndexExpression(argumentOperation, lengthExpr, argument, out var fromEndExpr))
			return fromEndExpr;

		if (TryUnwrapFromStartIndexArgument(argumentOperation, out var fromStartOperand))
			return Translate<Expression>(fromStartOperand, argument);

		// Direct numeric and '^' forms returned above. The remaining valid implicit-indexer
		// argument is a materialized System.Index, and length was requested before this call.
		var indexType = (INamedTypeSymbol)argumentOperation.Type!;
		return BuildMaterializedIndexOffset(ownerOperation, argumentOperation, indexType, lengthExpr!, argument);
	}

	private static bool TryGetRangeArgument(IOperation operation, out IRangeOperation rangeOperation)
	{
		if (operation is IRangeOperation range)
		{
			rangeOperation = range;
			return true;
		}

		if (operation is IConversionOperation conversion &&
			IsSystemRangeType(conversion.Type) &&
			TryGetRangeArgument(conversion.Operand, out range))
		{
			rangeOperation = range;
			return true;
		}

		rangeOperation = null!;
		return false;
	}

	private bool TryBuildFromEndIndexExpression(
		IOperation operation,
		Expression? lengthExpr,
		SenseArgument argument,
		out Expression expr)
	{
		if (operation is IUnaryOperation unary && unary.OperatorKind == UnaryOperatorKind.Hat)
		{
			expr = new NonLogicalBinaryExpression(
				Operator.Subtraction,
				lengthExpr!,
				Translate<Expression>(unary.Operand, argument));
			return true;
		}

		if (operation is IConversionOperation conversion &&
			IsSystemIndexType(conversion.Type))
		{
			return TryBuildFromEndIndexExpression(conversion.Operand, lengthExpr, argument, out expr);
		}

		expr = null!;
		return false;
	}

	private static bool TryUnwrapFromStartIndexArgument(IOperation operation, out IOperation operand)
	{
		if (operation is IConversionOperation conversion &&
			IsSystemIndexType(conversion.Type) &&
			!IsSystemIndexType(conversion.Operand.Type))
		{
			operand = conversion.Operand;
			return true;
		}

		operand = null!;
		return false;
	}

	private Expression? BuildImplicitRangeBoundaryExpression(
		IOperation ownerOperation,
		IOperation? boundaryOperation,
		Func<Expression> getLengthExpr,
		SenseArgument argument)
	{
		if (boundaryOperation is null)
			return null;

		if (TryBuildFromEndIndexExpression(boundaryOperation, getLengthExpr(), argument, out var fromEndExpr))
			return fromEndExpr;

		// Direct range syntax is normalized by this implicit-indexer protocol. Do not route an
		// implicit int -> Index conversion through the standalone JIndex carrier path.
		if (TryUnwrapFromStartIndexArgument(boundaryOperation, out var fromStartOperand))
			return Translate<Expression>(fromStartOperand, argument);

		// Range operands are either implicit int -> Index conversions, '^' expressions, or
		// materialized Index values. The first two returned above; normalize the carrier here.
		var indexType = (INamedTypeSymbol)boundaryOperation.Type!;
		return BuildMaterializedIndexOffset(ownerOperation, boundaryOperation, indexType, getLengthExpr(), argument);
	}

	private List<Expression> BuildImplicitRangeArguments(
		Expression startExpr,
		Expression endExpr)
		// Roslyn only creates IImplicitIndexerReferenceOperation when the bound Slice/Substring
		// member exposes the language-required (int start, int length) contract.
		=>
		[
			startExpr,
			BuildImplicitRangeLengthExpression(startExpr, endExpr)
		];

	/// <summary>
	/// Converts a stored System.Range value to the bound Slice/Substring integer pair.
	/// </summary>
	/// <remarks>
	/// GetOffsetAndLength validates the whole range in one CLR carrier call. Its tuple result is
	/// cached before exposing offset and length so range expressions, range properties, and checks
	/// are evaluated exactly once.
	/// </remarks>
	private List<Expression> BuildMaterializedRangeArguments(
		IImplicitIndexerReferenceOperation operation,
		IOperation rangeOperation,
		Func<Expression> getLengthExpression,
		SenseArgument argument,
		IOperation ownerOperation,
		List<Expression> initializations)
	{
		var (offset, length) = BuildMaterializedRangeOffsetAndLength(
			operation,
			rangeOperation,
			(INamedTypeSymbol)rangeOperation.Type!,
			getLengthExpression,
			argument,
			initializations,
			ownerOperation);

		// GetOffsetAndLength already returns the exact (start, length) pair. Reusing the
		// literal-range end-minus-start helper here would subtract the offset a second time.
		return [offset, length];
	}

	private (Expression Offset, Expression Length) BuildMaterializedRangeOffsetAndLength(
		IOperation operation,
		IOperation rangeOperation,
		INamedTypeSymbol rangeType,
		Func<Expression> getLengthExpression,
		SenseArgument argument,
		List<Expression> initializations,
		IOperation materializationOwner)
	{
		// The two callers enter only after Roslyn has bound System.Range. Its sole public
		// GetOffsetAndLength(int) member returns the canonical two-value tuple, so repeating a
		// reflective shape probe here would add unreachable protocol branches.
		var getOffsetAndLength = rangeType.GetMembers("GetOffsetAndLength")
			.OfType<IMethodSymbol>()
			.Single();
		var tupleType = (INamedTypeSymbol)getOffsetAndLength.ReturnType;

		var range = Translate<Expression>(rangeOperation, argument);
		var projection = GetWhiteListExpression(
			getOffsetAndLength,
			argument,
			[getLengthExpression()],
			range,
			out _,
			operation);
		var offsets = MaterializePropertyMutationOperand(
			projection!,
			materializationOwner,
			argument,
			initializations,
			"irange");
		return (
			new MemberExpression(
				offsets,
				new Identifier(GetTupleRuntimeFieldName(tupleType.TupleElements[0])),
				computed: false,
				optional: false),
			new MemberExpression(
				offsets,
				new Identifier(GetTupleRuntimeFieldName(tupleType.TupleElements[1])),
				computed: false,
				optional: false));
	}

	private Expression BuildMaterializedIndexOffset(
		IOperation ownerOperation,
		IOperation indexOperation,
		INamedTypeSymbol indexType,
		Expression lengthExpr,
		SenseArgument argument)
	{
		// This helper is reached only after the bound System.Index path requested Length/Count.
		// System.Index has one public GetOffset(int) member; probing alternatives here cannot alter
		// lowering and only obscures the fixed BCL contract.
		var getOffset = indexType.GetMembers("GetOffset")
			.OfType<IMethodSymbol>()
			.Single();

		var index = Translate<Expression>(indexOperation, argument);
		return GetWhiteListExpression(getOffset, argument, [lengthExpr], index, out _, ownerOperation)
			?? HandleTransformationFailure<Expression>(
				ownerOperation,
				"System.Index.GetOffset(int) requires the generated System.Index mapping.");
	}

	private Expression BuildImplicitRangeLengthExpression(Expression startExpr, Expression endExpr)
	{
		if (startExpr is NumericLiteral { Raw: "0" })
			return endExpr;

		return new NonLogicalBinaryExpression(Operator.Subtraction, endExpr, startExpr);
	}

	/// <summary>
	/// 处理局部变量引用操作
	/// C# 示例：
	/// int localVar = 5;
	/// Console.WriteLine(localVar);  // localVar 引用
	/// 转换结果：localVar
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitLocalReference(ILocalReferenceOperation operation, SenseArgument argument)
	{
		if (Host?.RewriteLocalReference(operation, argument) is Expression hostExpression)
			return WithOriginIfMissing(hostExpression, operation);

		return WithOrigin(new Identifier(GetJavaScriptBindingName(operation.Local)), operation);
	}

	/// <summary>
	/// 处理参数引用操作
	/// C# 示例：
	/// void Method(int param) {
	///     Console.WriteLine(param);  // param 引用
	/// }
	/// 转换结果：param
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitParameterReference(IParameterReferenceOperation operation, SenseArgument argument)
	{
		if (Host?.RewriteParameterReference(operation, argument) is Expression hostExpression)
			return WithOriginIfMissing(hostExpression, operation);

		return WithOrigin(new Identifier(GetJavaScriptBindingName(operation.Parameter)), operation);
	}

	/// <summary>
	/// 处理字段引用操作
	/// C# 示例：
	/// obj.field        // 实例字段访问
	/// MyClass.field    // 静态字段访问
	/// 转换结果：obj.field / MyClass.field
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitFieldReference(IFieldReferenceOperation operation, SenseArgument argument)
	{
		var isBaseAccess = IsBaseInstanceReference(operation.Instance);
		if (isBaseAccess && !TryGetCurrentModuleDeclaredName(operation.Field.ContainingType, out _))
		{
			return HandleTransformationFailure<Node>(
				operation,
				$"Base field access '{operation.Field.Name}' requires compiler-owned instance storage.");
		}

		// The field symbol selects the slot on the instance. JavaScript super looks
		// on the prototype and cannot address an instance-owned field.
		var instance = isBaseAccess ? new ThisExpression() : Translate<Expression>(operation.Instance, argument, null);
		var runtimeHostType = GetRuntimeMemberHostType(operation, operation.Field, operation.Instance?.Type);

		if (Host?.RewriteFieldReference(operation, argument, instance) is Expression hostExpression)
			return WithOriginIfMissing(hostExpression, operation);

		// 检查白名单映射
		// 字段没有 GetMethod/SetMethod，直接使用字段符号进行白名单查询
		var mapperExpr = GetWhiteListExpression(operation.Field, argument, [], instance, out var alias);
		if (mapperExpr is not null)
			return WithOriginIfMissing(mapperExpr, operation);

		if (StructuralRecordSupport.IsRecordConstant(operation.Field))
			return WithOriginIfMissing(GetFieldName(operation.Field), operation);

		if (StructuralRecordSupport.IsModuleLocalRecordStaticMember(operation.Field) &&
			TryGetCurrentModuleDeclaredName(operation.Field, out var recordStorageName))
			return WithOriginIfMissing(new Identifier(recordStorageName), operation);

		if (string.IsNullOrEmpty(alias) && IsStructuralMember(operation.Field))
		{
			alias = GetCurrentModuleDeclaredOrConfigName(operation.Field);
		}

		if (string.IsNullOrEmpty(alias))
			RejectUnsupportedRuntimeFallback(operation, operation.Field, "field access", runtimeHostType);

		// 对于实例字段访问，需要创建成员访问表达式
		// ImplicitReceiver 指那些语法上不需要、也不能写 this 的隐式实例引用
		if (operation.Instance is IInstanceReferenceOperation instanceReferenceOp &&
			instanceReferenceOp.ReferenceKind == InstanceReferenceKind.ImplicitReceiver)
		{
			// 隐式接收者（如对象初始化器中的字段引用）
			// 如果是常量字段，返回字面量；否则返回字段名
			var fieldExpr = GetFieldName(operation.Field);
			return WithOriginIfMissing(fieldExpr, operation);
		}

		// 获取字段名称（支持别名）
		var fieldName = string.IsNullOrEmpty(alias)
			? GetRuntimeFieldName(operation.Field)
			: alias;

		if (instance is not null)
		{
			var optional = operation.Instance is IConditionalAccessInstanceOperation;
			var access = BuildFieldAccess(instance, operation.Field, fieldName!, optional);
			return WithOriginIfMissing(access, operation);
		}

		// 静态成员：生成完整的限定名
		// public 静态类带[ECMAScriptModule]是模块类
		// A valid bound field reference with no translated instance is static. Its symbol's
		// containing type and any source-host override are therefore both named types.
		var namedRuntimeHost = (INamedTypeSymbol)runtimeHostType;
		if (TryBuildStringEnumLiteral(operation.Field, out var stringEnumLiteral))
			return WithOriginIfMissing(stringEnumLiteral, operation);

		if (operation.Field.IsConst)
			return WithOriginIfMissing(GetFieldName(operation.Field), operation);

		if (TryBuildImportedModuleMember(namedRuntimeHost, fieldName!, argument, out var importedMember, operation.Field) &&
			importedMember is not null)
			return WithOriginIfMissing(importedMember, operation);

		var runtimeHost = TryBuildRuntimeHostExpression(runtimeHostType, argument);
		if (runtimeHost is not null)
			return WithOriginIfMissing(BuildFieldAccess(runtimeHost, operation.Field, fieldName!, optional: false), operation);

		return WithOriginIfMissing(GetFieldName(operation.Field), operation);
	}

	/// <summary>
	/// 处理属性引用操作
	/// C# 示例：
	/// obj.Property     // 实例属性访问
	/// MyClass.Property // 静态属性访问
	/// 转换结果：obj.property / MyClass.property
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitPropertyReference(IPropertyReferenceOperation operation, SenseArgument argument)
	{
		if (operation.Property.Name == "Rank" &&
			operation.Instance?.Type is IArrayTypeSymbol arrayType)
			return WithOrigin(new NumericLiteral(arrayType.Rank, arrayType.Rank.ToString()), operation);

		var runtimeHostType = GetRuntimeMemberHostType(operation, operation.Property, operation.Instance?.Type);

		RejectUnsupportedNativeMapSetEqualityBoundaryIfNeeded(
			operation,
			runtimeHostType,
			"property access");

		// 处理属性调用的实例对象
		var instance = Translate<Expression>(operation.Instance, argument, null);

		var arguments = new List<Expression>(operation.Arguments.Length);
		foreach (var propertyArgument in operation.Arguments)
			arguments.Add(Translate<Expression>(propertyArgument.Value, argument));

		if (Host?.RewritePropertyReference(operation, argument, instance, arguments) is Expression hostExpression)
			return WithOriginIfMissing(NormalizeOptionalRead(operation.Property, hostExpression), operation);

		// 检查白名单映射。索引器 getter 也必须先走这里，
		// 否则会绕过运行时 helper，丢失越界/缺键等 CLR 语义。
		var mapperExpr = GetWhiteListExpression(operation.Property.GetMethod!, argument, arguments, instance, out var alias, operation);
		if (mapperExpr is not null)
			return WithOriginIfMissing(mapperExpr, operation);

		// Extension getters are accessor symbols, not invocations. Consume their explicit
		// host template here so a typed projection cannot silently become receiver.Files.
		if (string.IsNullOrEmpty(alias) &&
			TryBuildEcmascriptInlineExpression(operation.Property.GetMethod!, instance, arguments, argument, out var inlineGetter) &&
			inlineGetter is not null)
			return WithOriginIfMissing(inlineGetter, operation);

		if (string.IsNullOrEmpty(alias) &&
			TryBuildSourceExtensionCall(operation.Property.GetMethod!, instance, arguments) is { } extensionGetter)
			return WithOriginIfMissing(extensionGetter, operation);

		// Explicit host/whitelist mappings own their semantics. Type-derived union
		// projections are the ordinary path after those mappings, including Inline.
		if (instance is not null && string.IsNullOrEmpty(alias) && IsErasedUnionProjectionProperty(operation.Property))
			return WithOriginIfMissing(BuildErasedUnionProjection(operation, instance, argument), operation);

		if (TryBuildCurrentModuleIndexerGetterCall(operation.Property, instance, arguments, out var indexerGetterCall) &&
			indexerGetterCall is not null)
		{
			return WithOriginIfMissing(indexerGetterCall, operation);
		}

		RejectUnboundRangeIndexer(operation);

		if (instance is not null && TryGetRecordInstanceHelper(operation.Property.GetMethod!, out var getterHelper))
			return WithOriginIfMissing(BuildRecordInstanceHelperCall(getterHelper, instance, []), operation);

		if (string.IsNullOrEmpty(alias) && IsStructuralMember(operation.Property))
		{
			alias = GetCurrentModuleDeclaredOrConfigName(operation.Property);
		}

		if (string.IsNullOrEmpty(alias))
			RejectUnsupportedRuntimeFallback(operation, operation.Property.GetMethod!, "property access", runtimeHostType);

		// Optional named properties and sparse indexers both read undefined as null.
		// The assignment target must remain the original JavaScript lvalue.
		bool ReadsOptionalMember() => Util.HasOptionalRead(operation.Property) &&
			!(operation.Parent is IAssignmentOperation assignment && ReferenceEquals(assignment.Target, operation)) &&
			operation.Parent is not IIncrementOrDecrementOperation;

		if (instance is not null &&
			arguments.Count > 0 &&
			(operation.Property.IsIndexer || operation.Property.Parameters.Length > 0))
		{
			if (arguments.Count != 1)
				return HandleTransformationFailure<Node>(operation, "JavaScript fallback for indexers only supports a single translated index argument.");

			var indexerOptional = operation.Instance is IConditionalAccessInstanceOperation;
			var member = new MemberExpression(instance, arguments[0], computed: true, optional: indexerOptional);
			return WithOriginIfMissing<Expression>(ReadsOptionalMember() ? new LogicalExpression(Operator.NullishCoalescing, member, Null) : member, operation);
		}

		// 获取方法名称
		var propertyName = string.IsNullOrEmpty(alias)
			? GetCurrentModuleDeclaredOrConfigName(operation.Property)
			: alias;

		var property = new Identifier(propertyName!);
		if (instance is not null)
		{
			var optional = operation.Instance is IConditionalAccessInstanceOperation;
			if (Util.HasRequiredRead(operation.Property) &&
				!(operation.Parent is ISimpleAssignmentOperation assignment && ReferenceEquals(assignment.Target, operation)))
				return WithOriginIfMissing(BuildRequiredPropertyRead(instance, propertyName!), operation);
			if (ReadsOptionalMember())
			{
				var member = new MemberExpression(instance, new StringLiteral(propertyName!, SymbolDisplay.FormatLiteral(propertyName!, true)),
					computed: true, optional: optional);
				return WithOriginIfMissing(new LogicalExpression(Operator.NullishCoalescing, member, Null), operation);
			}
			return WithOriginIfMissing(
				BuildAliasedPropertyAccess(instance, propertyName!, optional),
				operation);
		}

		// todo：后续需要清理和白名单整合
		// 静态成员：生成完整的限定名（如 DateTime.Now）
		// 检查属性是否是静态成员
		if (operation.Property.IsStatic && runtimeHostType is INamedTypeSymbol)
		{
			if (TryBuildCurrentModulePropertyGetterCall(operation.Property, out var currentModuleProperty) &&
				currentModuleProperty is not null)
				return WithOriginIfMissing(currentModuleProperty, operation);

			if (TryBuildImportedModulePropertyAccess(operation.Property, argument, out var importedProperty) &&
				importedProperty is not null)
				return WithOriginIfMissing(NormalizeOptionalRead(operation.Property, importedProperty), operation);

			if (TryBuildPreferredRuntimeStaticMemberAccess(operation.Property, operation.Syntax, operation.SemanticModel!, propertyName!, argument, out var preferredStaticProperty) &&
				preferredStaticProperty is not null)
				return WithOriginIfMissing(preferredStaticProperty, operation);

			var runtimeHost = TryBuildRuntimeHostExpression(runtimeHostType, argument);
			if (runtimeHost is not null)
				return WithOriginIfMissing(new MemberExpression(runtimeHost, property, computed: false, optional: false), operation);

		}

		return WithOriginIfMissing(property, operation);
	}

	/// <summary>
	/// 处理方法引用操作（不调用）
	/// C# 示例：
	/// Action action = obj.Method;  // 方法引用（委托）
	/// 转换结果：obj.method
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitMethodReference(IMethodReferenceOperation operation, SenseArgument argument)
	{
		RejectGenericSourceStructBoxing(operation, operation.Method);
		if (RuntimeWitnesses?.GetSlots(operation.Method).IsDefaultOrEmpty == false)
			return HandleTransformationFailure<Node>(operation, GenericRuntimeWitness.DirectCallRequired);

		var reference = TranslateMethodReference(operation, argument);
		var fixedArguments = ReadFixedArguments(operation.Method);
		var adaptsArguments = operation.Method.Parameters.Any(NeedsArgumentAdapter);
		if (reference is not Expression callee || fixedArguments.Length == 0 && !adaptsArguments && !Util.HasOptionalRead(operation.Method))
			return reference;

		// Capture the already-bound callable when the method group is created.
		// Forward the supplied arity and normalize the result when it is invoked.
		var target = new Identifier("__jz_optionalCall");
		var supplied = new Identifier("__jz_optionalArgs");
		List<Expression> forwarded;
		NodeList<Node> parameters;
		if (fixedArguments.Length == 0 && !adaptsArguments)
		{
			forwarded = [new SpreadElement(supplied)];
			parameters = NodeList.From<Node>(new RestElement(supplied));
		}
		else
		{
			var identifiers = Enumerable.Range(0, operation.Method.Parameters.Length)
				.Select(index => new Identifier($"__jz_fixedArg{index}")).ToArray();
			parameters = NodeList.From<Node>(identifiers);
			forwarded = identifiers.Select((value, index) => AdaptArgument(operation.Method.Parameters[index], value)).ToList();
			InsertFixedArguments(forwarded, fixedArguments);
		}
		var invoke = new CallExpression(target, NodeList.From(forwarded), optional: false);
		var adapter = new ArrowFunctionExpression(parameters, NormalizeOptionalRead(operation.Method, invoke), expression: true, async: false);
		var capture = new ArrowFunctionExpression(NodeList.From<Node>(target), adapter, expression: true, async: false);
		return WithOriginIfMissing(new CallExpression(capture, NodeList.From(callee), optional: false), operation);
	}

	private Node? TranslateMethodReference(IMethodReferenceOperation operation, SenseArgument argument)
	{
		if (IsPartialRecordRead(operation.Method))
			return HandleTransformationFailure<Node>(operation, "PartialRecord requires a direct call with a property selector.");
		if (operation.Method.Parameters.Any(PropertyPathSelector.IsPathParameter))
			return HandleTransformationFailure<Node>(operation, PropertyPathSelector.DirectCallRequired);

		if (Host?.RewriteMethodReferencePreorder(operation, argument) is Expression preorderHostExpression)
			return WithOriginIfMissing(preorderHostExpression, operation);

		if (operation.Instance is not null && TryGetRecordInstanceHelper(operation.Method, out var recordMethod))
		{
			var receiver = Translate<Expression>(operation.Instance, argument);
			// Binding evaluates the receiver at delegate creation. Dereference it here
			// as a CLR method group does even if the delegate is never invoked.
			var target = new Identifier("__jz_recordReceiver");
			var requireReceiver = new IfStatement(
				new NonLogicalBinaryExpression(Operator.Equality, target, Null),
				new ThrowStatement(new NewExpression(new Identifier("TypeError"),
					NodeList.From<Expression>(CreateStringLiteral("Record receiver is null.")))), null);
			var bind = new CallExpression(new MemberExpression(recordMethod, new Identifier("bind"), false, false),
				NodeList.From<Expression>(target), optional: false);
			var capture = new ArrowFunctionExpression(NodeList.From<Node>(target),
				new FunctionBody(NodeList.From<Statement>(requireReceiver, new ReturnStatement(bind)), strict: true),
				expression: false, async: false);
			return WithOriginIfMissing(new CallExpression(capture, NodeList.From(receiver), optional: false), operation);
		}

		RejectErasedRecordInstanceMethod(operation);
		var runtimeHostType = GetRuntimeMemberHostType(operation, operation.Method, operation.Instance?.Type);

		RejectUnsupportedNativeMapSetEqualityBoundaryIfNeeded(
			operation,
			runtimeHostType,
			"method reference");

		if (operation.Method.MethodKind == MethodKind.LocalFunction)
		{
			var localFunction = new Identifier(GetJavaScriptBindingName(operation.Method));
			if (operation.Method.IsStatic || IsLexicallyStaticLocalFunction(operation.Method) || operation.Instance is null)
				return WithOriginIfMissing(localFunction, operation);

			// Roslyn exposes the captured containing instance on a non-static local-function method group.
			// The function is still a lexical declaration, so bind that declaration instead of probing this.LocalFunction.
			var capturedInstance = Translate<Expression>(operation.Instance, argument);

			var boundLocalFunction = new CallExpression(
				new MemberExpression(localFunction, new Identifier("bind"), computed: false, optional: false),
				NodeList.From(capturedInstance),
				optional: false);
			return WithOriginIfMissing(_moduleDeclaredNames is null
				? boundLocalFunction
				: EventDelegateProtocol.KeepMethodIdentity(boundLocalFunction, localFunction, capturedInstance), operation);
		}

		// 如果是白名单方法调用，需要生成本地代理方法
		// 生成代理方法参数
		var name = AllocateUniqueName(operation, argument, LoweringSite.MethodReferenceProxy());
		var boundExtensionReceiverOperation = GetBoundExtensionMethodReferenceReceiver(operation);
		var hasBoundExtensionReceiver = boundExtensionReceiverOperation is not null;
		var count = hasBoundExtensionReceiver
			? GetMethodReferenceDelegateParameterCount(operation)
			: operation.Method.Parameters.Length + (operation.Method.IsStatic ? 0 : 1);
		var args = Enumerable.Range(0, count)
			.Select(i => new Identifier($"{name}${i}") as Expression)
			.ToList();

		// Method-reference proxies model the receiver as their first JavaScript parameter. Split it
		// before dispatch so Compile, Inline, and Import all observe the normal invocation contract.
		var proxyInstance = operation.Method.IsStatic ? null : args[0];
		// Keep delegate parameters independent from invocation arguments. A bound extension receiver
		// is inserted only into the static call; mutating args would incorrectly expose it as a
		// caller-supplied delegate parameter.
		var explicitArgs = operation.Method.IsStatic ? [.. args] : args.Skip(1).ToList();
		var boundExtensionInitializations = new List<Expression>();
		Expression? boundExtensionReceiver = null;
		if (hasBoundExtensionReceiver)
		{
			// A reduced extension method group evaluates its receiver when the delegate is created,
			// not when the delegate is invoked. Preserve that timing and pass it through the same
			// static CLR/host dispatch shape as an ordinary extension invocation.
			boundExtensionReceiver = MaterializeMethodReferenceReceiver(
				Translate<Expression>(boundExtensionReceiverOperation!, argument),
				operation,
				argument,
				boundExtensionInitializations);
			explicitArgs.Insert(0, boundExtensionReceiver);
		}
		var valueExpr = GetWhiteListExpression(operation.Method, argument, explicitArgs, proxyInstance, out var alias, operation);
		if (valueExpr is not null)
		{
			// 生成箭头函数表达式作为代理方法
			var func = new ArrowFunctionExpression(
				NodeList.From<Node>(args),
				valueExpr,
				expression: false,
				async: false
			);

			// 方法内不含this访问，直接返回箭头函数；否则需要绑定this
			if (boundExtensionInitializations.Count == 0)
				return func;

			boundExtensionInitializations.Add(func);
			return new SequenceExpression(NodeList.From(boundExtensionInitializations));
		}

		if (string.IsNullOrEmpty(alias) && operation.Method.IsStatic &&
			Util.GetECMAScriptModuleImportPath(operation.Method) is not null &&
			TryBuildEcmascriptInlineExpression(operation.Method, null, explicitArgs, argument, out var inline))
		{
			// A shorter projected method group replays the direct invocation's slot layout.
			var forward = new ArrowFunctionExpression(NodeList.From<Node>(args), inline!, expression: true, async: false);
			if (boundExtensionInitializations.Count == 0)
				return WithOriginIfMissing(forward, operation);

			boundExtensionInitializations.Add(forward);
			return WithOriginIfMissing(new SequenceExpression(NodeList.From(boundExtensionInitializations)), operation);
		}

		if (string.IsNullOrEmpty(alias) && TryBuildSourceExtensionCallee(operation.Method) is { } sourceExtension)
		{
			if (operation.Instance is null)
				return WithOriginIfMissing(sourceExtension, operation);

			// The reduced extension's receiver is an explicit helper argument. Binding it
			// here preserves its value across local reassignments and repeated conversions.
			var receiver = Translate<Expression>(operation.Instance, argument);
			var bind = new MemberExpression(sourceExtension, new Identifier("bind"), computed: false, optional: false);
			return WithOriginIfMissing(new CallExpression(bind, NodeList.From<Expression>(Null, receiver), optional: false), operation);
		}

		if (string.IsNullOrEmpty(alias))
			RejectUnsupportedRuntimeFallback(operation, operation.Method, "method reference", runtimeHostType);

		var instance = hasBoundExtensionReceiver
			? boundExtensionReceiver
			: Translate<Expression>(operation.Instance, argument, null);
		if (Host?.RewriteMethodReference(operation, argument, instance) is Expression hostExpression)
		{
			if (boundExtensionInitializations.Count == 0)
				return WithOriginIfMissing(hostExpression, operation);

			boundExtensionInitializations.Add(hostExpression);
			return WithOriginIfMissing(new SequenceExpression(NodeList.From(boundExtensionInitializations)), operation);
		}
		var methodName = string.IsNullOrEmpty(alias) ? GetCurrentModuleDeclaredOrConfigName(operation.Method) : alias;
		if (hasBoundExtensionReceiver)
		{
			var originalMethod = operation.Method.ReducedFrom ?? operation.Method;
			if (string.IsNullOrEmpty(alias) && !Util.IsECMAScriptRuntimeSymbol(originalMethod))
			{
				// Bind the receiver value immediately. Each delegate gets its own receiver
				// even if a local is reassigned or the same method group runs again.
				var extensionCallee = TryGetCurrentModuleDeclaredName(originalMethod, out var localExtension)
					? new Identifier(localExtension)
					: BuildStaticMethodReferenceCallee(operation, methodName!, argument, originalMethod.ContainingType);
				var bind = new MemberExpression(extensionCallee, new Identifier("bind"), computed: false, optional: false);
				var bound = new CallExpression(bind, NodeList.From<Expression>(Null, boundExtensionReceiver!), optional: false);
				if (boundExtensionInitializations.Count == 0)
					return WithOriginIfMissing(bound, operation);

				boundExtensionInitializations.Add(bound);
				return WithOriginIfMissing(new SequenceExpression(NodeList.From(boundExtensionInitializations)), operation);
			}

			var call = new CallExpression(
				BuildStaticMethodReferenceCallee(operation, methodName!, argument, runtimeHostType),
				NodeList.From(explicitArgs),
				optional: false);
			var func = new ArrowFunctionExpression(
				NodeList.From<Node>(args),
				call,
				expression: true,
				async: false);
			if (boundExtensionInitializations.Count == 0)
				return WithOriginIfMissing(func, operation);

			boundExtensionInitializations.Add(func);
			return WithOriginIfMissing(new SequenceExpression(NodeList.From(boundExtensionInitializations)), operation);
		}

		var initializations = new List<Expression>();
		if (instance is not null)
		{
			if (IsBaseInstanceReference(operation.Instance))
			{
				var forwardedParameters = operation.Method.Parameters
					.Select(static parameter => new Identifier(parameter.Name))
					.ToList();
				var forwardedArguments = forwardedParameters
					.Select(static parameter => (Expression)parameter)
					.ToList();
				var baseMethod = new MemberExpression(new Super(), new Identifier(methodName!), computed: false, optional: false);
				var forward = new ArrowFunctionExpression(
					NodeList.From<Node>(forwardedParameters),
					new CallExpression(baseMethod, NodeList.From(forwardedArguments), optional: false),
					expression: true,
					async: false);
				return IsModuleDeclaredEventHandlerMethod(operation.Method)
					? EventDelegateProtocol.KeepMethodIdentity(forward, baseMethod, new ThisExpression())
					: forward;
			}

			if (!operation.Method.IsStatic)
				instance = MaterializeMethodReferenceReceiver(instance, operation, argument, initializations);
		}
		Expression callee = new Identifier(methodName!);
		if (instance is null)
		{
			if (operation.Method.IsStatic)
				callee = BuildStaticMethodReferenceCallee(operation, methodName!, argument, runtimeHostType);
		}
		else
		{
			// A static method can only have an instance here as a reduced extension method, and
			// that shape returned through hasBoundExtensionReceiver above. The remaining instance
			// path is therefore either an instance method group or a delegate invocation target.
			if (operation.Method.MethodKind == MethodKind.DelegateInvoke)
			{
				callee = instance;
			}
			else
			{
				var member = (MemberExpression)BuildAliasedPropertyAccess(instance, methodName!, optional: false);
				// 实例方法组必须绑定到实际接收者，而不是当前 lexical this。
				callee = new CallExpression(
					callee: new MemberExpression(member, new Identifier("bind"), computed: false, optional: false),
					args: NodeList.From<Expression>(instance),
					false);
				if (IsModuleDeclaredEventHandlerMethod(operation.Method) ||
				    operation.Method.IsExtern && HasEcmascriptSupportMarker(operation.Method))
					callee = EventDelegateProtocol.BindSavedMethodGroup(instance, member.Property, member.Computed);
			}
		}

		callee = NormalizeRuntimeReceiverHostCallee(callee, operation.Method);
		if (operation.Method.IsStatic && operation.Method.IsExtern && HasEcmascriptSupportMarker(operation.Method) &&
		    callee is MemberExpression staticMember && operation.Parent is IDelegateCreationOperation)
			callee = EventDelegateProtocol.BindMethodGroup(staticMember.Object, staticMember.Property, staticMember.Computed);
		if (initializations.Count > 0)
		{
			var expressions = new List<Expression>(initializations.Count + 1);
			expressions.AddRange(initializations);
			expressions.Add(callee);
			return new SequenceExpression(NodeList.From(expressions));
		}

		return callee;
	}

	private static IOperation? GetBoundExtensionMethodReferenceReceiver(IMethodReferenceOperation operation)
	{
		if (!operation.Method.IsExtensionMethod && operation.Method.ReducedFrom is null)
			return null;

		// Roslyn's bound method-reference operation is authoritative: a reduced extension method
		// carries its captured receiver in Instance, whereas an explicit static method group does not.
		return operation.Instance;
	}

	private bool TryGetRecordInstanceHelper(IMethodSymbol method, out Identifier helper)
	{
		if (StructuralRecordSupport.IsModuleLocalRecordInstanceHelper(method) &&
			TryGetCurrentModuleDeclaredName(method, out var name))
		{
			helper = new Identifier(name);
			return true;
		}

		helper = null!;
		return false;
	}

	private static CallExpression BuildRecordInstanceHelperCall(Identifier helper, Expression receiver, List<Expression> arguments)
	{
		arguments.Insert(0, receiver);
		return new CallExpression(new MemberExpression(helper, new Identifier("call"), false, false),
			NodeList.From(arguments), optional: false);
	}

	private Expression BuildStaticMethodReferenceCallee(
		IMethodReferenceOperation operation,
		string methodName,
		SenseArgument argument,
		ITypeSymbol runtimeHostType)
	{
		if (StructuralRecordSupport.IsModuleLocalRecordStaticMember(operation.Method) &&
			TryGetCurrentModuleDeclaredName(operation.Method, out var recordMethodName))
			return new Identifier(recordMethodName);

		if (runtimeHostType is INamedTypeSymbol namedRuntimeHost &&
			TryBuildImportedModuleMember(namedRuntimeHost, methodName, argument, out var importedMethod, operation.Method) &&
			importedMethod is not null)
		{
			return importedMethod;
		}

		if (TryBuildPreferredRuntimeStaticMemberAccess(operation.Method, operation.Syntax, operation.SemanticModel!, methodName, argument, out var preferredStaticCallee) &&
			preferredStaticCallee is not null)
		{
			return preferredStaticCallee;
		}

		var extensionHost = TryBuildExtensionHostTarget(operation.Method, argument);
		if (extensionHost is not null)
			return BuildAliasedPropertyAccess(extensionHost, methodName, optional: false);

		var containing = BuildFullTypeName(runtimeHostType, argument);
		return containing is not null
			? BuildAliasedPropertyAccess(containing, methodName, optional: false)
			: new Identifier(methodName);
	}

	private static int GetMethodReferenceDelegateParameterCount(IMethodReferenceOperation operation)
	{
		// C# method groups have no standalone value: Roslyn only binds this operation under
		// a delegate conversion/creation, so either the operation or its parent owns the type.
		var delegateType = (INamedTypeSymbol)(operation.Type ?? operation.Parent!.Type!);
		return delegateType.DelegateInvokeMethod!.Parameters.Length;
	}

	private static bool IsLexicallyStaticLocalFunction(IMethodSymbol localFunction)
	{
		// A static containing local function or lambda also cuts off the instance receiver.
		for (var scope = localFunction; scope is not null; scope = scope.ContainingSymbol as IMethodSymbol)
		{
			if (scope.IsStatic)
				return true;
		}

		return false;
	}

	private Expression MaterializeMethodReferenceReceiver(
		Expression receiver,
		IOperation ownerOperation,
		SenseArgument argument,
		List<Expression> initializations)
	{
		if (!NeedsSingleEvaluationCaching(receiver))
			return receiver;

		var tempId = new Identifier(AllocateUniqueName(ownerOperation, argument, LoweringSite.MethodReferenceReceiver()));
		argument.AddVarDeclarator(new VariableDeclarator(tempId, null), _recursionDepth);
		initializations.Add(new AssignmentExpression(Operator.Assignment, tempId, receiver));
		return tempId;
	}

	/// <summary>
	/// 处理实例引用操作（this 关键字）
	/// C# 示例：
	/// this.Property   // 引用当前实例
	/// this            // 直接使用 this
	/// 转换结果：this
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitInstanceReference(IInstanceReferenceOperation operation, SenseArgument argument)
	{
		// InstanceReferenceKind
		// ContainingTypeInstance - 语言特性：类实例引用
		// ImplicitReceiver - 语言特性：对象初始化
		// PatternInput - 语言特性：模式匹配
		// InterpolatedStringHandler - 语言特性：内插字符串 

		if (IsBaseInstanceReference(operation))
			return WithOrigin(new Super(), operation);

		if (Host?.RewriteInstanceReference(operation, argument) is Expression hostExpression)
			return WithOriginIfMissing(hostExpression, operation);

		if (operation.ReferenceKind == InstanceReferenceKind.ContainingTypeInstance)
			return new ThisExpression();

		if (operation.ReferenceKind == InstanceReferenceKind.InterpolatedStringHandler &&
			_handlerBody is { } handler && BelongsToHandler(operation, handler.Operation))
			return handler.Instance;

		return null;
	}

	private static bool IsBaseInstanceReference(IOperation? operation)
		=> operation is IInstanceReferenceOperation
		{
			ReferenceKind: InstanceReferenceKind.ContainingTypeInstance,
			Syntax: BaseExpressionSyntax
		};

	/// <summary>
	/// 处理方法调用操作
	/// C# 示例：
	/// obj.Method(arg1, arg2)      // 实例方法调用
	/// StaticClass.Method(arg)     // 静态方法调用
	/// obj.ExtensionMethod(arg)     // 扩展方法调用
	/// 转换结果：obj.method(arg1, arg2) / staticClass.method(arg) / obj.extensionMethod(arg)
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitInvocation(IInvocationOperation operation, SenseArgument argument)
	{
		if (IsPartialRecordRead(operation.TargetMethod))
			return WithOriginIfMissing(TranslatePartialRecordRead(operation, argument), operation);

		if (Host?.RewriteInvocationPreorder(operation, argument) is Expression preorderHostExpression)
			return WithOriginIfMissing(preorderHostExpression, operation);

		var dependencies = CreateHandlerDependencies(operation, argument);
		if (dependencies is null)
			return LowerInvocation(operation, argument, null);

		var previous = _handlerDependencies;
		_handlerDependencies = dependencies;
		try
		{
			return LowerInvocation(operation, argument, dependencies);
		}
		finally
		{
			_handlerDependencies = previous;
		}
	}

	private Node LowerInvocation(IInvocationOperation operation, SenseArgument argument, HandlerDependencies? dependencies)
	{
		if (StructuralRecordEquality.Bind(operation) is { } equality)
			return BuildStructuralRecordEquality(operation, equality, argument);

		// 处理方法调用的实例对象
		var instance = Translate<Expression>(operation.Instance, argument, null);
		if (instance is not null && dependencies?.Receiver is { } receiver)
			instance = new AssignmentExpression(Operator.Assignment, receiver, instance);
		var runtimeHostType = GetRuntimeMemberHostType(operation, operation.TargetMethod, operation.Instance?.Type);
		var refParas = new List<Expression?>();
		var hasReturn = !operation.TargetMethod.ReturnsVoid;

		// 处理方法调用的参数
		var arguments = new List<Expression>();
		var fixedArguments = ReadFixedArguments(operation.TargetMethod);
		// A fixed JavaScript slot keeps preceding omitted C# parameters in place.
		var lastFixedPrecedingOrdinal = fixedArguments.Length == 0 ? -1 : fixedArguments[fixedArguments.Length - 1].Index - fixedArguments.Length;
		if (RequiresBoundArgumentCanonicalization(operation.Arguments))
		{
			var loweredArguments = new List<LoweredBoundArgument>(operation.Arguments.Length);
			var lastSuppliedParameterOrdinal = Math.Max(lastFixedPrecedingOrdinal, GetLastSuppliedParameterOrdinal(operation.Arguments));
			for (var index = 0; index < operation.Arguments.Length; index++)
			{
				var arg = operation.Arguments[index];
				if (Util.IsECMAScriptRuntimeSymbol(operation.TargetMethod) &&
					arg.ArgumentKind == ArgumentKind.DefaultValue &&
					arg.Parameter!.Ordinal > lastSuppliedParameterOrdinal)
					continue;
				var argContext = arg.Parameter!.RefKind is RefKind.Out
					? argument.With(Sense.OutParameter)
					: argument;
				var hostArgument = LowerOmittedHostArgument(arg) ?? Host?.RewriteInvocationArgumentPreorder(operation, arg, index, argContext);
				loweredArguments.Add(CaptureHandlerArgument(dependencies, index, LowerBoundArgument(operation, arg, argument, hostArgument)));
			}

			var orderedArguments = CanonicalizeBoundArguments(operation, loweredArguments, argument);
			for (var index = 0; index < orderedArguments.Count; index++)
			{
				var arg = orderedArguments[index];
				if (TryExpandEcmascriptParamsArgument(operation.TargetMethod, arg.Operation.Parameter, arg.Value, arguments))
					continue;

				if (arg.Operation.Parameter!.RefKind is RefKind.Out or RefKind.Ref)
					refParas.Add(arg.WriteBackTarget);

				arguments.Add(arg.Value);
			}
		}
		else
		{
			for (var index = 0; index < operation.Arguments.Length; index++)
			{
				var arg = operation.Arguments[index];
				// 为 out 参数传递 OutParameter 上下文
				var argContext = arg.Parameter!.RefKind is RefKind.Out
					? argument.With(Sense.OutParameter)
					: argument;

				var isTrailingEcmascriptDefaultArgument =
					Util.IsECMAScriptRuntimeSymbol(operation.TargetMethod) &&
					arg.ArgumentKind == ArgumentKind.DefaultValue &&
					arg.Parameter!.Ordinal > lastFixedPrecedingOrdinal &&
					operation.Arguments.Skip(index).All(static x => x.ArgumentKind == ArgumentKind.DefaultValue);
				if (isTrailingEcmascriptDefaultArgument)
					continue;

				if ((LowerOmittedHostArgument(arg) ?? Host?.RewriteInvocationArgumentPreorder(operation, arg, index, argContext)) is Expression hostArgument)
				{
					var hostLoweredArgument = CaptureHandlerArgument(dependencies, index, LowerBoundArgument(operation, arg, argument, hostArgument));
					if (arg.Parameter!.RefKind is RefKind.Out or RefKind.Ref)
						refParas.Add(hostLoweredArgument.WriteBackTarget);
					arguments.Add(hostLoweredArgument.Value);
					continue;
				}

				if (TryExpandEcmascriptParamsArgument(operation.TargetMethod, arg, argContext, arguments))
					continue;

				var loweredArgument = CaptureHandlerArgument(dependencies, index, LowerBoundArgument(operation, arg, argument));
				// ref 引用 或 out 变量引用，记住回写位置。
				if (arg.Parameter!.RefKind is RefKind.Out or RefKind.Ref)
					refParas.Add(loweredArgument.WriteBackTarget);

				// 当作普通参数传入
				arguments.Add(loweredArgument.Value);
			}
		}

		RejectGenericSourceStructBoxing(operation, operation.TargetMethod);
		AppendRuntimeWitnesses(operation, argument, arguments);

		InsertFixedArguments(arguments, fixedArguments);
		if (Host?.RewriteInvocation(operation, argument, instance, arguments) is Expression hostExpression)
			return WithOriginIfMissing(NormalizeOptionalInvocation(operation, hostExpression), operation);

		var callExpr = BuildMethodCallExpression(
			operation,
			operation.TargetMethod,
			operation.Syntax,
			operation.SemanticModel,
			instance,
			arguments,
			argument,
			runtimeHostType,
			allowIntrinsic: true,
			invocationOperation: operation);
		return WithOriginIfMissing(NormalizeOptionalInvocation(operation, BuildInvExpr(hasReturn, callExpr, refParas, argument)), operation);

		Expression BuildInvExpr(bool hasReturns, in Expression expr, in List<Expression?> refs, in SenseArgument ctx)
		{
			var expressions = new List<Expression>();
			if (refs.Count > 0)
			{
				// 如果存在ref参数，需要生成逗号表达式，方法调用存临时变量，然后返写参数
				var tempId = new Identifier(AllocateUniqueName(operation, ctx, LoweringSite.ReferenceTemp()));
				var declarator = new VariableDeclarator(tempId, null);
				ctx.AddVarDeclarator(declarator, _recursionDepth);

				expressions.Add(new AssignmentExpression(Operator.Assignment, tempId, expr));
				for (var i = 0; i < refs.Count; i++)
				{
					if (refs[i] is null)
						continue;

					var index = hasReturns ? i + 1 : i;
					var indexer = new NumericLiteral(index, index.ToString());
					var member = new MemberExpression(tempId, indexer, computed: true, optional: false);
					var assignExpr = new AssignmentExpression(Operator.Assignment, refs[i]!, member);
					expressions.Add(assignExpr);
				}
				// 最后如果有返回调用结果
				if (hasReturns)
				{
					var indexer = new NumericLiteral(0, "0");
					var member = new MemberExpression(tempId, indexer, computed: true, optional: false);
					expressions.Add(member);
				}
				return new SequenceExpression(NodeList.From(expressions));
			}

			return expr;
		}
	}

	private Expression BuildRequiredPropertyRead(Expression instance, string name)
	{
		// Capture the property value once. Only undefined represents a missing value.
		var value = new Identifier("$requiredValue");
		var receiver = new Identifier("$requiredReceiver");
		var hasOwn = new CallExpression(new MemberExpression(new Identifier("Object"), new Identifier("hasOwn"), computed: false, optional: false),
			NodeList.From<Expression>(receiver, CreateStringLiteral(name)), optional: false);
		var read = new ConditionalExpression(hasOwn, BuildAliasedPropertyAccess(receiver, name, optional: false), CreateUndefined());
		var missing = new NonLogicalBinaryExpression(Operator.StrictEquality, value, CreateUndefined());
		var error = new NewExpression(new Identifier("Error"),
			NodeList.From<Expression>(CreateStringLiteral($"Required property '{name}' is undefined.")));
		var body = new FunctionBody(NodeList.From<Statement>(
			new VariableDeclaration(VariableDeclarationKind.Const, NodeList.From(new VariableDeclarator(value, read))),
			new IfStatement(missing, new ThrowStatement(error), null),
			new ReturnStatement(value)), strict: true);
		return new CallExpression(new ArrowFunctionExpression(NodeList.From<Node>(receiver), body, expression: false, async: false),
			NodeList.From(instance), optional: false);
	}

	private static Expression NormalizeOptionalRead(ISymbol symbol, Expression expression) =>
		Util.HasOptionalRead(symbol) ? new LogicalExpression(Operator.NullishCoalescing, expression, Null) : expression;

	private static Expression NormalizeOptionalInvocation(IInvocationOperation operation, Expression expression)
	{
		var definition = operation.TargetMethod.OriginalDefinition;
		// Only a return that forwards the selector's declared generic slot has
		// the selected member's absence semantics. Compare before substitution.
		if (definition.ReturnType is ITypeParameterSymbol && operation.Arguments.Any(argument =>
			PropertyPathSelector.IsSingleKeyParameter(argument.Parameter!) &&
			(argument.Parameter!.OriginalDefinition.Type as INamedTypeSymbol)?.DelegateInvokeMethod is { } selector &&
			SymbolEqualityComparer.Default.Equals(definition.ReturnType, selector.ReturnType) &&
			PropertyPathSelector.TrySelect(argument.Value, out var properties) && Util.HasOptionalRead(properties.Peek())))
			return new LogicalExpression(Operator.NullishCoalescing, expression, Null);
		return NormalizeOptionalRead(operation.TargetMethod, expression);
	}

	// The standard [Optional] flag with no CLR default represents an unfilled host slot.
	// Use void 0 so a lexical binding named undefined cannot affect the call.
	private static Expression? LowerOmittedHostArgument(IArgumentOperation argument) =>
		argument.ArgumentKind == ArgumentKind.DefaultValue &&
		argument.Parameter is { IsOptional: true, HasExplicitDefaultValue: false, ContainingSymbol: IMethodSymbol method } &&
		Util.IsECMAScriptRuntimeSymbol(method)
			? new NonUpdateUnaryExpression(Operator.Void, new NumericLiteral(0, "0"))
			: null;

	private static (int Index, bool Value)[] ReadFixedArguments(IMethodSymbol method)
	{
		var attributes = method.GetAttributes();
		if (attributes.IsDefaultOrEmpty)
			return [];
		return attributes
			.Where(attribute => attribute.AttributeClass?.ToDisplayString() == "ECMAScript.ECMAScriptFixedBooleanArgumentAttribute")
			.Select(attribute => (Index: (int)attribute.ConstructorArguments[0].Value!, Value: (bool)attribute.ConstructorArguments[1].Value!))
			.OrderBy(argument => argument.Index)
			.ToArray();
	}

	private static void InsertFixedArguments(List<Expression> arguments, (int Index, bool Value)[] fixedArguments)
	{
		foreach (var (index, value) in fixedArguments)
			arguments.Insert(index, new BooleanLiteral(value, value ? "true" : "false"));
	}

	private static bool IsPartialRecordRead(IMethodSymbol method) =>
		method.IsGenericMethod && method.Name is "Get" or "GetValue" &&
		method.ContainingType.OriginalDefinition.ToDisplayString() == "ECMAScript.Vue.PartialRecord<TRecord>";

	private Expression TranslatePartialRecordRead(IInvocationOperation operation, SenseArgument argument)
	{
		const string invalidSelector = "PartialRecord requires a lambda selecting a record data property path.";
		if (!PropertyPathSelector.TrySelect(UnwrapImplicitConversions(operation.Arguments[0].Value), out var path))
			return HandleTransformationFailure<Expression>(operation, invalidSelector)!;
		var property = path.Last();
		if (!SymbolEqualityComparer.Default.Equals(property.Type, operation.TargetMethod.TypeArguments[0]) &&
			!(property.Type is INamedTypeSymbol nullable &&
				nullable.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
				SymbolEqualityComparer.Default.Equals(nullable.TypeArguments[0], operation.TargetMethod.TypeArguments[0])))
			return HandleTransformationFailure<Expression>(operation, invalidSelector)!;

		// Selectors describe JS property paths. Emit one chain so missing parents
		// short-circuit without repeating the receiver or any earlier access.
		var access = Translate<Expression>(operation.Instance, argument, null)!;
		var nested = path.Count > 1;
		var optional = false;
		foreach (var segment in path)
		{
			var name = GetCurrentModuleDeclaredOrConfigName(segment);
			access = new MemberExpression(access, new StringLiteral(name, SymbolDisplay.FormatLiteral(name, true)),
				computed: true, optional: optional);
			optional = true;
		}
		if (nested)
			access = new ChainExpression(access);
		return new LogicalExpression(Operator.NullishCoalescing, access, Null);
	}

	private Expression BuildMethodCallExpression(
		IOperation ownerOperation,
		IMethodSymbol targetMethod,
		SyntaxNode syntax,
		SemanticModel? semanticModel,
		Expression? instance,
		List<Expression> arguments,
		SenseArgument argument,
		ITypeSymbol hostType,
		bool allowIntrinsic = false,
		IInvocationOperation? invocationOperation = null)
	{
		RejectUnsupportedNativeMapSetEqualityBoundaryIfNeeded(
			ownerOperation,
			hostType,
			"method invocation");

		// Host extensions are an explicit override boundary and must see the already-lowered
		// operands before CLR dispatch. Compiler-owned intrinsics remain a fallback after mappings.
		if (allowIntrinsic && invocationOperation is not null && Host is not null)
		{
			var hostContext = new SemanticInvocationLoweringContext(
				argument,
				TryBuildImportedModuleMember,
				GetModuleImportPath,
				GetMapperType,
				EnumerateNamedTypeHierarchyBaseFirst,
				CreateOperationTransformationException);
			if (Host.RewriteInvocationIntrinsic(invocationOperation, instance, arguments, hostContext) is Expression hostIntrinsic)
				return hostIntrinsic;
		}

		// CLR mappings own supported member semantics. Compiler intrinsics are only a fallback for
		// members without Compile/Alias/Inline/Import mappings.
		var mapperExpr = GetWhiteListExpression(targetMethod, argument, arguments, instance, out var alias, ownerOperation);
		if (mapperExpr is not null)
			return mapperExpr;

		if (instance is not null && TryGetRecordInstanceHelper(targetMethod, out var recordMethod))
			return BuildRecordInstanceHelperCall(recordMethod, instance, arguments);

		if (invocationOperation is not null)
			RejectErasedRecordInstanceMethod(invocationOperation);

		if (allowIntrinsic &&
			invocationOperation is not null &&
			string.IsNullOrEmpty(alias) &&
			TryBuildIntrinsicMethodInvocation(invocationOperation, targetMethod, instance, arguments, argument, out var intrinsicExpr) &&
			intrinsicExpr is not null)
			return intrinsicExpr;

		if (string.IsNullOrEmpty(alias) &&
			TryBuildSourceExtensionCall(targetMethod, instance, arguments) is { } extensionCall)
			return extensionCall;

		if (string.IsNullOrEmpty(alias))
			RejectUnsupportedRuntimeFallback(ownerOperation, targetMethod, "method invocation", hostType);

		if (RequiresVueHNamedSlotPropsPlaceholder(targetMethod, arguments.Count))
		{
			// Vue interprets h(component, object) as props. The C# slot-only overload has no
			// props argument, so preserve its contract with an explicit null placeholder before
			// the named-slots object. Host hooks above still receive source-bound arguments.
			arguments.Insert(1, Null);
		}

		var methodName = string.IsNullOrEmpty(alias) ? GetCurrentModuleDeclaredOrConfigName(targetMethod) : alias;
		var property = new Identifier(methodName!);
		if (targetMethod.MethodKind == MethodKind.LocalFunction)
		{
			// Roslyn direct calls do not carry a receiver. A regular JS function declaration
			// preserves hoisting and generators, so bind its lexical instance at the call site.
			if (IsLexicallyStaticLocalFunction(targetMethod))
				return new CallExpression(property, NodeList.From(arguments), optional: false);

			arguments.Insert(0, new ThisExpression());
			var call = new MemberExpression(property, new Identifier("call"), computed: false, optional: false);
			return new CallExpression(call, NodeList.From(arguments), optional: false);
		}

		Expression callee = property;
		if (instance is null)
		{
			if (targetMethod.IsStatic)
			{
				if (TryGetCurrentModuleDeclaredName(targetMethod, out var localMethodName))
					callee = new Identifier(localMethodName);
				else if (hostType is INamedTypeSymbol namedRuntimeHost &&
					TryBuildImportedModuleMember(namedRuntimeHost, methodName!, argument, out var importedMethod, targetMethod) &&
					importedMethod is not null)
					callee = importedMethod;
				else if (TryBuildPreferredRuntimeStaticMemberAccess(targetMethod, syntax, semanticModel!, methodName!, argument, out var preferredStaticCallee) &&
					preferredStaticCallee is not null)
					callee = preferredStaticCallee;
				else
				{
					// Building an extension host can register an import. Defer it until member-level
					// module dispatch has failed, otherwise `Module.Get()` also imports the phantom
					// `Module` class even though the emitted call only needs `Get`.
					// extension host 的构造会登记 import，必须在按成员导入失败后才触发。
					var extensionHost = TryBuildExtensionHostTarget(targetMethod, argument);
					if (extensionHost is not null)
					{
						callee = BuildAliasedPropertyAccess(extensionHost, methodName!, optional: false);
					}
					else
					{
						var containing = BuildFullTypeName(hostType, argument);
						if (containing is not null)
							callee = BuildAliasedPropertyAccess(containing, methodName!, optional: false);
					}
				}
			}
		}
		else
		{
			if (targetMethod.IsStatic)
			{
				var extensionHost = TryBuildExtensionHostTarget(targetMethod, argument);
				callee = extensionHost is not null
					? BuildAliasedPropertyAccess(extensionHost, methodName!, optional: false)
					: BuildAliasedPropertyAccess(instance, methodName!, optional: false);
			}
			else
			{
				callee = targetMethod.MethodKind != MethodKind.DelegateInvoke
					? BuildAliasedPropertyAccess(instance, methodName!, optional: false)
					: instance;
			}
		}

		callee = NormalizeRuntimeReceiverHostCallee(callee, targetMethod);
		return new CallExpression(callee, NodeList.From(arguments), optional: false);
	}

	private static bool RequiresVueHNamedSlotPropsPlaceholder(IMethodSymbol method, int argumentCount)
	{
		if (!Util.IsECMAScriptRuntimeSymbol(method) ||
			!method.IsStatic ||
			method.Name != "H" ||
			method.Parameters.Length != 2 ||
			argumentCount != 2 ||
			method.ContainingType.OriginalDefinition.ToDisplayString(Format.NameFormat) != "ECMAScript.Vue")
		{
			return false;
		}

		return IsVueSlotsContractType(method.Parameters[1].Type);
	}

	private static bool IsVueSlotsContractType(ITypeSymbol? typeSymbol)
	{
		if (typeSymbol is ITypeParameterSymbol typeParameter)
			return typeParameter.ConstraintTypes.Any(IsVueSlotsContractType);

		if (typeSymbol is not INamedTypeSymbol namedType)
			return false;

		for (var current = namedType; current is not null; current = current.BaseType)
		{
			if (current.OriginalDefinition.ToDisplayString(Format.NameFormat) == "ECMAScript.Vue.VueSlots")
				return true;
		}

		return false;
	}
}
