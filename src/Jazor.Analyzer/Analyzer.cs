using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using ECMAScript.Contract;
using Jazor.Compiler;
using Jazor.Common;

namespace Jazor.Analyzer;

/// <summary>
/// 分析前端编译根及其源码依赖，在作者源码中报告不支持的类型、成员和操作。
/// </summary>
/// <remarks>
/// 模块根与源码依赖确定分析范围；普通类型无需宿主标注来获得编译许可。
/// class 与 structural record（含 record struct）同时分析声明和方法体，interface 与 delegate 只分析其声明签名。
/// <para>1、范围内的源码类型按支持的操作检查；外部类型需要已有擦除语义、宿主契约或类型白名单</para>
/// <para>2、分析器对泛型实参、数组元素类型、局部推断类型、集合表达式等擦除位置做严格入口诊断；若出现闭合的外部具体类型，要求该类型本身受支持</para>
/// <para>3、分析器不追踪类型参数 T 的真实来源；类型参数本身允许通过，等到具体运行时敏感的类型或成员用法再诊断</para>
/// <para>4、源码及宿主成员按各自语义检查；其他外部构造函数、字段、属性、方法和索引器需要匹配白名单</para>
/// <para>5、仅允许模块 runtime 成员类中的非静态字段式事件；custom/static 事件仍在分析期拒绝</para>
/// <para>6、前端分析范围内的类不支持析构函数</para>
/// <para>7、Lambda、委托、枚举、接口、匿名类型、抽象类和类型参数沿用各自既有支持边界</para>
/// <para>8、声明上的特性仅作为元数据，不纳入其 CLR 实现的依赖分析</para>
/// <para>9、interface 与 delegate 只检查声明签名；enum 不需要 runtime member 白名单诊断，非 record 的 struct 不在声明级分析范围</para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public partial class Analyzer : DiagnosticAnalyzer
{
    // Each compilation registers its own session. No mutable import state is shared across
    // concurrent project/TFM analyses or stored in process-global symbol registries.
    private Lazy<OrdinaryLibraryImportPlan?>? _libraryImports;
    private string? _libraryImportFailure;
    private OrdinaryLibraryImportPlan? ImportedLibraries
    {
        get
        {
            try { return _libraryImports?.Value; }
            catch (OperationCanceledException) { throw; }
            catch (Exception exception) { _libraryImportFailure = exception.Message; return null; }
        }
    }
    private static readonly DiagnosticDescriptor LibraryImportFailureRule = new(
        "JAZOR007", "Ordinary library import failed", "Ordinary library import failed: {0}",
        "Jazor.Compiler", DiagnosticSeverity.Error, isEnabledByDefault: true,
        customTags: [WellKnownDiagnosticTags.CompilationEnd]);
	private const string Attribute = "Attribute";
	private const string DiagnosticId = "JAZOR001";
	private const string AmbiguousRuntimeTypeFilterDiagnosticId = "JAZOR002";
	private const string InvalidSpreadUsageDiagnosticId = "JAZOR003";
	private const string ConflictingSpreadPropertyNameDiagnosticId = "JAZOR004";
	private const string ConflictingJavaScriptNameMetadataDiagnosticId = "JAZOR005";
	private const string ConflictingJavaScriptNameDiagnosticId = "JAZOR006";
	private const string InvalidPropertyPathDiagnosticId = "JAZOR008";
	private const string Title = "Jazor";
	private const string MessageFormat = "Jazor does not support ECMAScript emission for '{0}'";
	private const string AmbiguousRuntimeTypeFilterMessageFormat = "[{0}] cannot be used for {1} because runtime alias '{2}' is shared with incompatible supported types: {3}";
	private const string InvalidSpreadUsageMessageFormat = "[Spread] is only valid on instance record properties that participate in structural object lowering";
	private const string ConflictingSpreadPropertyNameMessageFormat = "[Spread] cannot be combined with explicit JavaScript property-name attributes on '{0}'";
	private const string ConflictingJavaScriptNameMetadataMessageFormat = "'{0}' declares Description name '{1}' and ECMAScriptName '{2}', which resolve to different JavaScript names";
	private const string ConflictingJavaScriptNameMessageFormat = "JavaScript name '{0}' is declared by both '{1}' and '{2}' in the same emitted scope";
	private const string Category = "Security";

	/// <summary>
	/// 表示用于定义特定分析器诊断特征的诊断规则。
	/// </summary>
	/// <remarks>
	/// 此规则包含诊断 ID、标题、消息格式、类别、严重性以及是否默认启用等信息。用于配置和描述分析器报告的诊断行为。
	/// </remarks>
	private static readonly DiagnosticDescriptor Rule = new(
		DiagnosticId,
		Title,
		MessageFormat,
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor AmbiguousRuntimeTypeFilterRule = new(
		AmbiguousRuntimeTypeFilterDiagnosticId,
		Title,
		AmbiguousRuntimeTypeFilterMessageFormat,
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor InvalidSpreadUsageRule = new(
		InvalidSpreadUsageDiagnosticId,
		Title,
		InvalidSpreadUsageMessageFormat,
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor ConflictingSpreadPropertyNameRule = new(
		ConflictingSpreadPropertyNameDiagnosticId,
		Title,
		ConflictingSpreadPropertyNameMessageFormat,
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor ConflictingJavaScriptNameMetadataRule = new(
		ConflictingJavaScriptNameMetadataDiagnosticId,
		Title,
		ConflictingJavaScriptNameMetadataMessageFormat,
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor ConflictingJavaScriptNameRule = new(
		ConflictingJavaScriptNameDiagnosticId,
		Title,
		ConflictingJavaScriptNameMessageFormat,
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor InvalidPropertyPathRule = new(
		InvalidPropertyPathDiagnosticId, "Invalid JavaScript property path", "{0}", Category,
		DiagnosticSeverity.Error, isEnabledByDefault: true);

	/// <summary>
	/// <inheritdoc/>
	/// </summary>
	public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
		[Rule, AmbiguousRuntimeTypeFilterRule, InvalidSpreadUsageRule, ConflictingSpreadPropertyNameRule,
			ConflictingJavaScriptNameMetadataRule, ConflictingJavaScriptNameRule, InvalidPropertyPathRule, LibraryImportFailureRule];

	internal static readonly ImmutableArray<OperationKind> AnalysisOperationKinds =
	[
		OperationKind.FieldInitializer,
		OperationKind.PropertyInitializer,
		OperationKind.ParameterInitializer,
		OperationKind.VariableDeclarator,
		OperationKind.LocalReference,
		OperationKind.ObjectCreation,
		OperationKind.ArrayCreation,
		OperationKind.CollectionExpression,
		OperationKind.Invocation,
		OperationKind.BinaryOperator,
		OperationKind.UnaryOperator,
		OperationKind.Increment,
		OperationKind.Decrement,
		OperationKind.CompoundAssignment,
		OperationKind.FieldReference,
		OperationKind.PropertyReference,
		OperationKind.MethodReference,
		OperationKind.IsType,
		OperationKind.IsPattern,
		OperationKind.Switch,
		OperationKind.SwitchExpression,
		OperationKind.CatchClause,
		OperationKind.TypeOf,
		OperationKind.Conversion,
		OperationKind.ConditionalAccess,
		OperationKind.DefaultValue,
		OperationKind.Await,
		OperationKind.Using,
		OperationKind.EventReference,
		OperationKind.EventAssignment,
		OperationKind.AnonymousFunction,
		OperationKind.LocalFunction
	];

	private static readonly OperationKind[] AnalysisOperationKindArray = AnalysisOperationKinds.ToArray();

	public override void Initialize(AnalysisContext context)
	{
		context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
		context.EnableConcurrentExecution();
		context.RegisterCompilationStartAction(compilationContext =>
		{
            var session = new Analyzer();
            var runtimeWitnesses = new ConcurrentDictionary<INamedTypeSymbol, GenericRuntimeWitness>(SymbolEqualityComparer.Default);
            session._libraryImports = new Lazy<OrdinaryLibraryImportPlan?>(() =>
            {
                LibraryImportContext.Configure(compilationContext.Compilation,
                    LibraryImportContext.ReadInputs(compilationContext.Options.AdditionalFiles, compilationContext.CancellationToken));
                return LibraryImportContext.ForCompilation(compilationContext.Compilation);
            });
            compilationContext.RegisterCompilationEndAction(end =>
            {
                if (session._libraryImportFailure is { } failure)
                    end.ReportDiagnostic(Diagnostic.Create(LibraryImportFailureRule, Location.None, failure));
            });
            // Compilation-local scope prevents ordinary backend classes from entering frontend
            // analysis. Source helpers are reached from roots, not opted in one attribute at a time.
            var scope = new Lazy<ImmutableHashSet<INamedTypeSymbol>>(() =>
            {
                var compilation = compilationContext.Compilation;
                IEnumerable<INamedTypeSymbol> FindRoots(INamespaceOrTypeSymbol owner)
                {
                    foreach (var member in owner.GetMembers())
                    {
                        if (member is INamedTypeSymbol type &&
                            type.Locations.Any(static location => location.IsInSource) && HasECMAScriptAttribute(type))
                            yield return type;
                        if (member is INamespaceOrTypeSymbol container)
                            foreach (var root in FindRoots(container))
                                yield return root;
                    }
                }
                return SourceTypeClosure.Collect(compilation, FindRoots(compilation.Assembly.GlobalNamespace),
                        cancellationToken: compilationContext.CancellationToken, includeTypeAnnotations: true)
                    .ToImmutableHashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            });
            bool InScope(INamedTypeSymbol type)
            {
                for (var current = type; current is not null; current = current.ContainingType)
                    if (scope.Value.Contains(current.OriginalDefinition))
                        return true;
                return false;
            }

            compilationContext.RegisterSymbolAction(ctx =>
            {
                if (InScope((INamedTypeSymbol)ctx.Symbol))
                    session.AnalyzeContractTypeSignature(ctx);
            }, SymbolKind.NamedType);
            compilationContext.RegisterSymbolAction(AnalyzeSpreadPropertyUsage, SymbolKind.Property);
            compilationContext.RegisterSymbolAction(ctx =>
            {
                if (InScope(ctx.Symbol.ContainingType))
                    session.AnalyzeEventSymbol(ctx);
            }, SymbolKind.Event);
            compilationContext.RegisterSymbolStartAction(startContext =>
            {
                var symbol = (INamedTypeSymbol)startContext.Symbol;
                if ((symbol.TypeKind != TypeKind.Class && !StructuralRecordSupport.IsStructuralRecordType(symbol)) ||
                    !InScope(symbol))
                    return;
                startContext.RegisterOperationAction(ctx => session.AnalysisOperationAction(ctx, runtimeWitnesses), AnalysisOperationKindArray);
                startContext.RegisterSymbolEndAction(session.AnalysisSymbolEndAction);
            }, SymbolKind.NamedType);

        });
	}

	private void AnalyzeEventSymbol(SymbolAnalysisContext ctx)
	{
		var eventSymbol = (IEventSymbol)ctx.Symbol;
		if (!IsSourceOrHostType(eventSymbol.ContainingType))
			return;

		CheckType(ctx.ReportDiagnostic, eventSymbol.Type, GetLocation(eventSymbol.Locations));
		if (IsSupportedRuntimeMemberEvent(eventSymbol))
			return;

		ctx.ReportDiagnostic(Diagnostic.Create(
			Rule,
			GetLocation(eventSymbol.Locations),
			$"Event '{eventSymbol.Name}'"));
	}

	private void AnalyzeContractTypeSignature(SymbolAnalysisContext ctx)
	{
		var symbol = (INamedTypeSymbol)ctx.Symbol;
		if (symbol.TypeKind is not (TypeKind.Interface or TypeKind.Delegate) ||
			(!HasECMAScriptAttribute(symbol) && !IsSourceOrHostType(symbol)))
		{
			return;
		}

		if (symbol.TypeKind == TypeKind.Interface)
		{
			AnalysisSymbolEndAction(ctx);
			return;
		}

		CheckJavaScriptNameMetadataConflict(ctx.ReportDiagnostic, symbol);

		// Delegate 的 synthesized members（BeginInvoke/EndInvoke 等）不是作者声明的契约；
		// only inspect Invoke so diagnostics stay tied to the authored callback signature.
		if (symbol.DelegateInvokeMethod is { } invokeMethod)
			CheckMethodSignature(ctx.ReportDiagnostic, invokeMethod, GetLocation(symbol.Locations));

		CheckTypeParameterConstraints(ctx.ReportDiagnostic, symbol.TypeParameters);
	}

	private static bool IsOwnedRecordModuleMember(OperationAnalysisContext context, ISymbol member)
	{
		var owner = member.ContainingType.ContainingType;
		for (var current = context.ContainingSymbol.ContainingType; current is not null; current = current.ContainingType)
			if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, owner.OriginalDefinition))
				return true;

		return false;
	}

	private static bool IsSourceOrHostType(ITypeSymbol typeSymbol)
	{
		// Source declarations are checked through the compilation-root scope. This predicate
		// answers member/type support inside that scope, independently of host metadata.
		if (typeSymbol.Locations.Any(static location => location.IsInSource))
			return true;
		ISymbol current;
		if (typeSymbol.ContainingType is null)
			current = typeSymbol;
		else
		{
			current = typeSymbol.ContainingType;
			while (current.ContainingType is not null)
			{
				if (current.ContainingType.TypeKind == TypeKind.Class)
					current = current.ContainingType;
				else
					break;
			}
		}

		return current
			.GetAttributes()
            .Any(Util.IsECMAScriptSupportMarkerAttributeData);
	}

	private static bool HasECMAScriptAttribute(ITypeSymbol typeSymbol)
		=> typeSymbol.GetAttributes()
            .Any(Util.IsECMAScriptSupportMarkerAttributeData);

	private static bool IsWhiteListedType(ITypeSymbol typeSymbol)
		=> WhiteListLookup.TryGetValue(
			WhiteList.Types,
			typeSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat),
			out _,
			out _);

	private static bool IsWhiteListedMember(ISymbol symbol)
		=> WhiteListLookup.TryGetValue(WhiteList.Members, symbol, out _, out _);

	private static bool ReportErasedRecordInstanceMethod(OperationAnalysisContext context)
	{
		if (Util.GetErasedRecordInstanceMethod(context.Operation) is not { } method)
			return false;

		context.ReportDiagnostic(Diagnostic.Create(Rule, context.Operation.Syntax.GetLocation(),
			method.OriginalDefinition.ToDisplayString(Format.NameFormat)));
		return true;
	}

	private static bool ReportStructuralRecordRuntimeSemanticUse(OperationAnalysisContext context, IMethodSymbol method)
	{
		// Direct calls and method references to a source-owned helper use the authored
		// body. The record equality guard still applies to synthesized or indirect calls.
		if (StructuralRecordSupport.IsModuleLocalRecordInstanceHelper(method) &&
			IsOwnedRecordModuleMember(context, method) &&
			(context.Operation is IInvocationOperation ||
			 context.Operation is IMethodReferenceOperation { Parent.Parent: not IEventAssignmentOperation }))
			return false;

		if (!StructuralRecordSupport.IsStructuralRecordRuntimeSemanticUse(context.Operation))
			return false;

		context.ReportDiagnostic(Diagnostic.Create(Rule, context.Operation.Syntax.GetLocation(),
			method.OriginalDefinition.ToDisplayString(Format.NameFormat)));
		return true;
	}

	private static bool IsRenderTreeBuilderEventModifier(IMethodSymbol method)
	{
		var original = (method.ReducedFrom ?? method).OriginalDefinition;
		return original.ContainingType.ToDisplayString() ==
				"Microsoft.AspNetCore.Components.Web.WebRenderTreeBuilderExtensions" &&
			(original.Name == "AddEventPreventDefaultAttribute" ||
			 original.Name == "AddEventStopPropagationAttribute");
	}

	private static bool IsWhiteListedProperty(IPropertyReferenceOperation operation)
	{
		var property = operation.Property;
		if (IsWhiteListedMember(property))
			return true;

		// A getter mapping does not authorize a setter. Compound updates consume both accessors.
		IOperation target = operation;
		while (target.Parent is ITupleOperation tuple)
			target = tuple;
		var writeOnly = target.Parent is IAssignmentOperation assignment &&
			assignment is ISimpleAssignmentOperation or IDeconstructionAssignmentOperation &&
			ReferenceEquals(assignment.Target, target);
		var readWrite = operation.Parent is ICompoundAssignmentOperation compound && ReferenceEquals(compound.Target, operation) ||
			operation.Parent is ICoalesceAssignmentOperation coalesce && ReferenceEquals(coalesce.Target, operation) ||
			operation.Parent is IIncrementOrDecrementOperation update && ReferenceEquals(update.Target, operation);
		return (writeOnly || property.GetMethod is not null && IsWhiteListedMember(property.GetMethod)) &&
			(!(writeOnly || readWrite) || property.SetMethod is not null && IsWhiteListedMember(property.SetMethod));
	}

    private void CheckOperator(Action<Diagnostic> report, IMethodSymbol? method, Location location)
    {
        if (method is null || Util.IsSourceRuntimeOperator(method) || ImportedLibraries?.ContainsMember(method) == true)
            return;

        if (StructuralRecordSupport.IsNonStructuralRecordRuntimeMember(method) ||
            (!IsWhiteListedMember(method) &&
             !method.GetAttributes().Any(Util.IsECMAScriptSupportMarkerAttributeData) &&
             !Util.HasECMAScriptSupportMarker(method.ContainingType)))
        {
            report(Diagnostic.Create(Rule, location, method.OriginalDefinition.ToDisplayString(Format.NameFormat)));
        }
    }

	private static bool TryGetClassLikeRuntimeAlias(ITypeSymbol typeSymbol, out string runtimeAlias)
	{
		if (typeSymbol is null ||
			!WhiteListLookup.TryGetValue(
				WhiteList.Types,
				typeSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat),
				out _,
				out var entry) ||
			entry.Op != Op.Alias ||
			string.IsNullOrWhiteSpace(entry.Value))
		{
			runtimeAlias = string.Empty;
			return false;
		}

		runtimeAlias = entry.Value!;
		return runtimeAlias is not ("String" or "Object" or "Array" or "Number" or "Date" or "BigInt" or "Map" or "Set" or "Boolean");
	}

	private static void CheckAmbiguousRuntimeTypeFilter(
		Action<Diagnostic> report,
		Compilation compilation,
		ITypeSymbol? typeSymbol,
		Location location,
		string usage)
	{
		if (typeSymbol is null ||
			!TryGetClassLikeRuntimeAlias(typeSymbol, out var runtimeAlias))
			return;

		var targetDisplayName = typeSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat);
		var targetErasedDisplayName = EraseGenericDisplayArguments(targetDisplayName);
		var conflicts = WhiteList.Types
			.Where(static pair => pair.Value.Op == Op.Alias)
			.Where(pair => string.Equals(pair.Value.Value, runtimeAlias, StringComparison.Ordinal))
			.Where(pair => !string.Equals(pair.Key, targetDisplayName, StringComparison.Ordinal))
			.Where(pair => !string.Equals(EraseGenericDisplayArguments(pair.Key), targetErasedDisplayName, StringComparison.Ordinal))
			.Where(pair =>
			{
				var candidateType = TryResolveWhiteListAliasType(compilation, pair.Key);
				return candidateType is null || !IsRuntimeAliasAssignableToTarget(candidateType, typeSymbol);
			})
			.Select(static pair => pair.Key)
			.OrderBy(static name => name, StringComparer.Ordinal)
			.ToArray();

		if (conflicts.Length == 0)
			return;

		report(Diagnostic.Create(
			AmbiguousRuntimeTypeFilterRule,
			location,
			targetDisplayName,
			usage,
			runtimeAlias,
			string.Join(", ", conflicts)));
	}

	private static void CheckAmbiguousRuntimePattern(
		Action<Diagnostic> report,
		Compilation compilation,
		IPatternOperation? pattern,
		Location location)
	{
		if (pattern is null)
			return;

		switch (pattern)
		{
			case IDeclarationPatternOperation declarationPattern:
				CheckAmbiguousRuntimeTypeFilter(report, compilation, declarationPattern.MatchedType, location, "type checks");
				break;
			case ITypePatternOperation typePattern:
				CheckAmbiguousRuntimeTypeFilter(report, compilation, typePattern.MatchedType, location, "type checks");
				break;
			case IRecursivePatternOperation recursivePattern:
				if (recursivePattern.MatchedType is ITypeSymbol matchedType &&
					!matchedType.IsAnonymousType &&
					!matchedType.IsTupleType &&
					matchedType.SpecialType != SpecialType.System_Object)
				{
					CheckAmbiguousRuntimeTypeFilter(report, compilation, matchedType, location, "type checks");
				}

				foreach (var subpattern in recursivePattern.DeconstructionSubpatterns)
					CheckAmbiguousRuntimePattern(report, compilation, subpattern, location);

				foreach (var subpattern in recursivePattern.PropertySubpatterns)
					CheckAmbiguousRuntimePattern(report, compilation, subpattern.Pattern, location);
				break;
			case IBinaryPatternOperation binaryPattern:
				CheckAmbiguousRuntimePattern(report, compilation, binaryPattern.LeftPattern, location);
				CheckAmbiguousRuntimePattern(report, compilation, binaryPattern.RightPattern, location);
				break;
			case INegatedPatternOperation negatedPattern:
				CheckAmbiguousRuntimePattern(report, compilation, negatedPattern.Pattern, location);
				break;
			case IListPatternOperation listPattern:
				foreach (var subpattern in listPattern.Patterns)
					CheckAmbiguousRuntimePattern(report, compilation, subpattern, location);
				break;
			case ISlicePatternOperation slicePattern:
				CheckAmbiguousRuntimePattern(report, compilation, slicePattern.Pattern, location);
				break;
		}
	}

	private void CheckPatternTypes(
		Action<Diagnostic> report,
		IPatternOperation? pattern,
		Location location)
	{
		if (pattern is null)
			return;

		switch (pattern)
		{
			case IDeclarationPatternOperation declarationPattern:
				CheckType(report, declarationPattern.MatchedType, location);
				break;
			case ITypePatternOperation typePattern:
				CheckType(report, typePattern.MatchedType, location);
				break;
			case IRecursivePatternOperation recursivePattern:
				CheckType(report, recursivePattern.MatchedType, location);
				foreach (var subpattern in recursivePattern.DeconstructionSubpatterns)
					CheckPatternTypes(report, subpattern, location);
				foreach (var subpattern in recursivePattern.PropertySubpatterns)
					CheckPatternTypes(report, subpattern.Pattern, location);
				break;
			case IBinaryPatternOperation binaryPattern:
				CheckPatternTypes(report, binaryPattern.LeftPattern, location);
				CheckPatternTypes(report, binaryPattern.RightPattern, location);
				break;
			case INegatedPatternOperation negatedPattern:
				CheckPatternTypes(report, negatedPattern.Pattern, location);
				break;
			case IListPatternOperation listPattern:
				foreach (var subpattern in listPattern.Patterns)
					CheckPatternTypes(report, subpattern, location);
				break;
			case ISlicePatternOperation slicePattern:
				CheckPatternTypes(report, slicePattern.Pattern, location);
				break;
		}
	}

	private static ITypeSymbol? TryResolveWhiteListAliasType(Compilation compilation, string displayName)
	{
		return displayName switch
		{
			"bool" => compilation.GetSpecialType(SpecialType.System_Boolean),
			"byte" => compilation.GetSpecialType(SpecialType.System_Byte),
			"char" => compilation.GetSpecialType(SpecialType.System_Char),
			"decimal" => compilation.GetSpecialType(SpecialType.System_Decimal),
			"double" => compilation.GetSpecialType(SpecialType.System_Double),
			"float" => compilation.GetSpecialType(SpecialType.System_Single),
			"int" => compilation.GetSpecialType(SpecialType.System_Int32),
			"long" => compilation.GetSpecialType(SpecialType.System_Int64),
			"object" => compilation.GetSpecialType(SpecialType.System_Object),
			"sbyte" => compilation.GetSpecialType(SpecialType.System_SByte),
			"short" => compilation.GetSpecialType(SpecialType.System_Int16),
			"string" => compilation.GetSpecialType(SpecialType.System_String),
			"uint" => compilation.GetSpecialType(SpecialType.System_UInt32),
			"ulong" => compilation.GetSpecialType(SpecialType.System_UInt64),
			"ushort" => compilation.GetSpecialType(SpecialType.System_UInt16),
			_ => compilation.GetTypeByMetadataName(displayName)
		};
	}

	private static bool IsRuntimeAliasAssignableToTarget(ITypeSymbol candidateType, ITypeSymbol targetType)
	{
		if (SymbolEqualityComparer.Default.Equals(candidateType.OriginalDefinition, targetType.OriginalDefinition))
			return true;

		if (candidateType is not INamedTypeSymbol namedCandidate)
			return false;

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

	private static string EraseGenericDisplayArguments(string displayName)
	{
		if (displayName.IndexOf('<') < 0)
			return displayName;

		var builder = new System.Text.StringBuilder(displayName.Length);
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

	private void CheckDirectType(Action<Diagnostic> report, ITypeSymbol typeSymbol, Location location)
	{
		// 普通 DLL 的实现按需恢复。已由源码、宿主或白名单支持的类型无需启动整次导入分析。
		if (IsSourceOrHostType(typeSymbol) || IsWhiteListedType(typeSymbol) ||
			StructuralRecordSupport.IsStructuralRecordType(typeSymbol) || IsLibraryComponent(typeSymbol) ||
			ImportedLibraries?.ContainsType(typeSymbol) == true)
			return;
		report(Diagnostic.Create(Rule, location, typeSymbol.ToDisplayString(Format.NameFormat)));
	}

	private void CheckMethodSignature(Action<Diagnostic> report, IMethodSymbol method, Location location)
	{
		if (method.MethodKind != MethodKind.Constructor)
			CheckType(report, method.ReturnType, location);

		foreach (var param in method.Parameters)
			CheckType(report, param.Type, GetLocation(param.Locations));

		CheckTypeParameterConstraints(report, method.TypeParameters);
	}

	private void CheckPropertySignature(Action<Diagnostic> report, IPropertySymbol property)
	{
		CheckType(report, property.Type, GetLocation(property.Locations));
		foreach (var parameter in property.Parameters)
			CheckType(report, parameter.Type, GetLocation(parameter.Locations));
	}

	private void CheckTypeParameterConstraints(
		Action<Diagnostic> report,
		ImmutableArray<ITypeParameterSymbol> typeParameters)
	{
		foreach (var typeParam in typeParameters)
			foreach (var constraint in typeParam.ConstraintTypes)
				CheckType(report, constraint, GetLocation(typeParam.Locations));
	}

	private void CheckTypeArguments(Action<Diagnostic> report, ImmutableArray<ITypeSymbol> typeArguments, Location location)
	{
		foreach (var typeArgument in typeArguments)
			CheckType(report, typeArgument, location);
	}

	private void CheckType(Action<Diagnostic> report, ITypeSymbol? typeSymbol, Location location)
	{
		if (typeSymbol is null || typeSymbol is ITypeParameterSymbol)
			return;

		if (typeSymbol is IArrayTypeSymbol arrayType)
		{
			// 默认支持数组类型，不检查数组类型，只递归检查其元素类型
			CheckType(report, arrayType.ElementType, location);
			return;
		}

		if (typeSymbol is INamedTypeSymbol namedType)
		{
			if (namedType.IsTupleType)
			{
				// 递归检查元组的每个元素类型
				foreach (var field in namedType.TupleElements)
					CheckType(report, field.Type, location);

				return;
			}

			// 接口、委托、抽象类和 structural record 只豁免外层容器本身；
			// their closed generic arguments still enter the ECMAScript runtime boundary and must be checked.
			// Nested symbols carry only their own arguments; Outer<Concrete>.Inner still closes Outer<T>.
			for (var current = namedType; current is not null; current = current.ContainingType)
				CheckTypeArguments(report, current.TypeArguments, location);
		}

		// 允许枚举、接口、委托、匿名类型、抽象类、特性和结构化 record 的外层类型。
		if (typeSymbol.TypeKind == TypeKind.Enum ||
			typeSymbol.TypeKind == TypeKind.Interface ||
			typeSymbol.TypeKind == TypeKind.Delegate ||
			StructuralRecordSupport.IsStructuralRecordType(typeSymbol) ||
			typeSymbol.IsAnonymousType ||
			typeSymbol.IsAbstract ||
			IsAttribute(typeSymbol))
			return;

		CheckDirectType(report, typeSymbol.OriginalDefinition, location);
	}

    private static GenericRuntimeWitness? GetModuleRuntimeWitnesses(OperationAnalysisContext context,
        ConcurrentDictionary<INamedTypeSymbol, GenericRuntimeWitness> runtimeWitnesses)
    {
        for (var module = context.ContainingSymbol.ContainingType; module is not null; module = module.ContainingType)
            if (HasECMAScriptModuleAttribute(module))
                return runtimeWitnesses.GetOrAdd(module, symbol => new(context.Compilation, symbol));

        return null;
    }

	private static void ReportInvalidPropertyPaths(OperationAnalysisContext context, ImmutableArray<IArgumentOperation> arguments)
	{
		foreach (var argument in arguments)
		{
			if (argument.Parameter is { } parameter && PropertyPathSelector.IsPathParameter(parameter) &&
				PropertyPathSelector.GetError(argument) is { } error)
				context.ReportDiagnostic(Diagnostic.Create(InvalidPropertyPathRule, argument.Value.Syntax.GetLocation(), error));
		}
	}

	private void AnalysisOperationAction(OperationAnalysisContext ctx,
        ConcurrentDictionary<INamedTypeSymbol, GenericRuntimeWitness> runtimeWitnesses)
	{
		if (ctx.Operation.Syntax.AncestorsAndSelf().Any(static syntax => syntax is AttributeSyntax))
			return;

		switch (ctx.Operation.Kind)
		{
			case OperationKind.FieldInitializer:
				{
					var initializer = (IFieldInitializerOperation)ctx.Operation;
					CheckType(ctx.ReportDiagnostic, initializer.Value.Type, initializer.Syntax.GetLocation());
					foreach (var field in initializer.InitializedFields)
						CheckType(ctx.ReportDiagnostic, field.Type, GetLocation(field.Locations));
				}
				break;
			case OperationKind.PropertyInitializer:
				{
					var initializer = (IPropertyInitializerOperation)ctx.Operation;
					CheckType(ctx.ReportDiagnostic, initializer.Value.Type, initializer.Syntax.GetLocation());
					foreach (var property in initializer.InitializedProperties)
						CheckType(ctx.ReportDiagnostic, property.Type, GetLocation(property.Locations));
				}
				break;
			case OperationKind.ParameterInitializer:
				{
					var initializer = (IParameterInitializerOperation)ctx.Operation;
					var property = initializer.Parameter;
					CheckType(ctx.ReportDiagnostic, property.Type, GetLocation(property.Locations));
					CheckType(ctx.ReportDiagnostic, initializer.Value.Type, initializer.Syntax.GetLocation());
				}
				break;
			case OperationKind.VariableDeclarator:
				{
					var declarator = (IVariableDeclaratorOperation)ctx.Operation;
					CheckType(ctx.ReportDiagnostic, declarator.Symbol.Type, GetLocation(declarator.Symbol.Locations));
				}
				break;
            case OperationKind.LocalReference:
                // out var and deconstruction declarations are local references, not variable groups.
                if (ctx.Operation is ILocalReferenceOperation { IsDeclaration: true } local)
                    CheckType(ctx.ReportDiagnostic, local.Local.Type, GetLocation(local.Local.Locations));
                break;
			case OperationKind.ObjectCreation:
				{
					var creation = (IObjectCreationOperation)ctx.Operation;
					var type = creation.Type!;
					var location = creation.Syntax.GetLocation();
					ReportInvalidPropertyPaths(ctx, creation.Arguments);
					CheckType(ctx.ReportDiagnostic, type, location);
					// 特性和[ECMAScript]标注类型不需要检查
					if (creation.Constructor is { } constructor && !IsAttribute(type) &&
						!StructuralRecordSupport.IsStructuralRecordType(type) && !IsSourceOrHostType(type) &&
						!IsWhiteListedMember(constructor) && ImportedLibraries?.ContainsMember(constructor) != true)
					{
						ctx.ReportDiagnostic(Diagnostic.Create(Rule, location,
							constructor.OriginalDefinition.ToDisplayString(Format.NameFormat)));
					}
				}
				break;
			case OperationKind.ArrayCreation:
				{
					var creation = (IArrayCreationOperation)ctx.Operation;
					if (creation.Type is IArrayTypeSymbol arrayType)
						CheckType(ctx.ReportDiagnostic, arrayType.ElementType, creation.Syntax.GetLocation());
				}
				break;
			case OperationKind.CollectionExpression:
				{
					var collection = (ICollectionExpressionOperation)ctx.Operation;
					CheckType(ctx.ReportDiagnostic, collection.Type, collection.Syntax.GetLocation());
				}
				break;
			case OperationKind.Invocation:
				{
					var invocation = (IInvocationOperation)ctx.Operation;
                    if (invocation.TargetMethod is { Arity: 1, DeclaredAccessibility: Accessibility.Private } target &&
                        GenericRuntimeWitness.ContainsOpenType(target.TypeArguments[0]) &&
                        GetModuleRuntimeWitnesses(ctx, runtimeWitnesses) is { } witnesses &&
                        !witnesses.GetSlots(target).IsDefaultOrEmpty &&
                        witnesses.GetForwardingCaller(invocation) is null)
                    {
                        ctx.ReportDiagnostic(Diagnostic.Create(Rule, invocation.Syntax.GetLocation(), GenericRuntimeWitness.ClosedCallRequired));
                        return;
                    }
					if (StructuralRecordEquality.Bind(invocation) is not null)
						return;
					if (ReportStructuralRecordRuntimeSemanticUse(ctx, invocation.TargetMethod))
						return;
					ReportInvalidPropertyPaths(ctx, invocation.Arguments);
					CheckType(ctx.ReportDiagnostic, invocation.TargetMethod.ContainingType, invocation.Syntax.GetLocation());
					// A mapped invocation owns its JavaScript result shape. Its C# return type may only
					// carry compiler protocol metadata (for example Task.Yield's YieldAwaitable), so it
					// must not be diagnosed as an independently materialized runtime type.
					var isMapped = IsWhiteListedMember(invocation.TargetMethod);
					if (!isMapped)
						CheckType(ctx.ReportDiagnostic, invocation.Type, invocation.Syntax.GetLocation());
					// 检查 Instance 是否是委托类型（适用于 myDelegate() 或 event?.Invoke()）
					if (invocation.Instance?.Type?.TypeKind == TypeKind.Delegate)
						return;

					// 检查是否是委托的 Invoke 方法（适用于 myDelegate.Invoke()）
					if (invocation.TargetMethod.Name == "Invoke" &&
						invocation.TargetMethod.ContainingType.TypeKind == TypeKind.Delegate)
						return;

					CheckTypeArguments(ctx.ReportDiagnostic, invocation.TargetMethod.TypeArguments, invocation.Syntax.GetLocation());

					var key = invocation.TargetMethod.OriginalDefinition.ToDisplayString(Format.NameFormat);
					if (StructuralRecordSupport.IsModuleLocalRecordInstanceHelper(invocation.TargetMethod) &&
						IsOwnedRecordModuleMember(ctx, invocation.TargetMethod))
						return;
					if (Util.IsObjectLiteralAddInitializer(invocation) || ReportErasedRecordInstanceMethod(ctx) ||
						(StructuralRecordSupport.IsModuleLocalRecordStaticMember(invocation.TargetMethod) && IsOwnedRecordModuleMember(ctx, invocation.TargetMethod)))
						return;

					if (!Util.IsECMAScriptRecordProxyMember(
							invocation.TargetMethod,
							invocation.Instance?.Type ?? invocation.TargetMethod.ContainingType) &&
						StructuralRecordSupport.IsNonStructuralRecordRuntimeMember(
						invocation.TargetMethod,
						invocation.Instance?.Type ?? invocation.TargetMethod.ContainingType))
					{
						ctx.ReportDiagnostic(Diagnostic.Create(Rule,
							invocation.Syntax.GetLocation(),
							key));
						return;
					}

					if (IsRenderTreeBuilderEventModifier(invocation.TargetMethod) ||
						isMapped)
						return;

					if (IsSourceOrHostType(invocation.TargetMethod.ContainingType) || ImportedLibraries?.ContainsMember(invocation.TargetMethod) == true)
						return;

					ctx.ReportDiagnostic(Diagnostic.Create(Rule,
						invocation.Syntax.GetLocation(),
						key));
				}
				break;
			case OperationKind.BinaryOperator:
				var binary = (IBinaryOperation)ctx.Operation;
				if (binary.ConstrainedToType is ITypeParameterSymbol &&
                    GetModuleRuntimeWitnesses(ctx, runtimeWitnesses)?.TryGetOperatorWitness(binary, out _) == true)
                    break;
				if (StructuralRecordEquality.Bind(binary) is not null)
					break;
				if (EventLowering.IsDelegateComposition(binary.OperatorKind, binary.Type))
					break;
				if (EventLowering.IsEventOrDelegateBinaryOperation(binary))
				{
					if (EventLowering.GetBinaryOperationError(binary) is { } error)
						ctx.ReportDiagnostic(Diagnostic.Create(Rule, binary.Syntax.GetLocation(), error));
				}
				else
					CheckOperator(ctx.ReportDiagnostic, binary.OperatorMethod, binary.Syntax.GetLocation());
				break;
            case OperationKind.UnaryOperator:
                CheckOperator(ctx.ReportDiagnostic, ((IUnaryOperation)ctx.Operation).OperatorMethod, ctx.Operation.Syntax.GetLocation());
                break;
            case OperationKind.Increment:
            case OperationKind.Decrement:
                CheckOperator(ctx.ReportDiagnostic, ((IIncrementOrDecrementOperation)ctx.Operation).OperatorMethod, ctx.Operation.Syntax.GetLocation());
                break;
            case OperationKind.CompoundAssignment:
                var compoundAssignment = (ICompoundAssignmentOperation)ctx.Operation;
                if (!EventLowering.IsDelegateComposition(compoundAssignment.OperatorKind, compoundAssignment.Type))
                    CheckOperator(ctx.ReportDiagnostic, compoundAssignment.OperatorMethod, ctx.Operation.Syntax.GetLocation());
                CheckOperator(ctx.ReportDiagnostic, compoundAssignment.InConversion.MethodSymbol, ctx.Operation.Syntax.GetLocation());
                CheckOperator(ctx.ReportDiagnostic, compoundAssignment.OutConversion.MethodSymbol, ctx.Operation.Syntax.GetLocation());
                break;
			case OperationKind.FieldReference:
				{
					var operation = (IFieldReferenceOperation)ctx.Operation;
					if (IsInsideNameOf(operation))
						return;

                    CheckType(ctx.ReportDiagnostic, operation.Field.ContainingType, operation.Syntax.GetLocation());
                    CheckType(ctx.ReportDiagnostic, operation.Field.Type, operation.Syntax.GetLocation());
					if (StructuralRecordSupport.IsRecordConstant(operation.Field) ||
						(StructuralRecordSupport.IsModuleLocalRecordStaticMember(operation.Field) && IsOwnedRecordModuleMember(ctx, operation.Field)))
						return;
					if (!Util.IsECMAScriptRecordProxyMember(
							operation.Field,
							operation.Instance?.Type ?? operation.Field.ContainingType) &&
						StructuralRecordSupport.IsNonStructuralRecordRuntimeMember(
						operation.Field,
						operation.Instance?.Type ?? operation.Field.ContainingType))
					{
						ctx.ReportDiagnostic(Diagnostic.Create(Rule,
							operation.Syntax.GetLocation(),
							operation.Field.OriginalDefinition.ToDisplayString(Format.NameFormat)));
						return;
					}

					// 枚举字段、特性、白名单内不检查
					if (operation.Field.ContainingType.TypeKind == TypeKind.Enum ||
						StructuralRecordSupport.IsStructuralRecordMember(operation.Field) ||
						IsSourceOrHostType(operation.Field.ContainingType) || IsWhiteListedMember(operation.Field) ||
						ImportedLibraries?.ContainsMember(operation.Field) == true)
						return;

					ctx.ReportDiagnostic(Diagnostic.Create(Rule,
						operation.Syntax.GetLocation(),
						operation.Field.OriginalDefinition.ToDisplayString(Format.NameFormat)));
				}
				break;

			case OperationKind.PropertyReference:
				{
					var operation = (IPropertyReferenceOperation)ctx.Operation;
					if (IsInsideNameOf(operation))
						return;

					var hostType = operation.Instance?.Type ?? operation.Property.ContainingType;
                    CheckType(ctx.ReportDiagnostic, operation.Property.ContainingType, operation.Syntax.GetLocation());
                    CheckType(ctx.ReportDiagnostic, operation.Property.Type, operation.Syntax.GetLocation());
					if (IsSupportedObjectLiteralIndexerReference(operation, hostType) ||
						Util.IsECMAScriptRecordProxyMember(operation.Property, hostType))
					{
						return;
					}

					var recordAccessor = operation.Parent is ISimpleAssignmentOperation assignment &&
						ReferenceEquals(assignment.Target, operation) &&
						assignment.Parent is not IObjectOrCollectionInitializerOperation
						? operation.Property.SetMethod : operation.Property.GetMethod;
					if (recordAccessor is not null &&
						StructuralRecordSupport.IsModuleLocalRecordInstanceHelper(recordAccessor) &&
						IsOwnedRecordModuleMember(ctx, recordAccessor) &&
						operation.Parent is not IMemberInitializerOperation)
						return;

					if (StructuralRecordSupport.IsNonStructuralRecordRuntimeMember(
						operation.Property,
						hostType))
					{
						ctx.ReportDiagnostic(Diagnostic.Create(Rule,
							operation.Syntax.GetLocation(),
							operation.Property.OriginalDefinition.ToDisplayString(Format.NameFormat)));
						return;
					}

					// 匿名类型、特性、白名单内不检查
					if (operation.Property.ContainingType.IsAnonymousType ||
						StructuralRecordSupport.IsStructuralRecordMember(operation.Property) ||
						IsSourceOrHostType(operation.Property.ContainingType) || IsWhiteListedProperty(operation) ||
						ImportedLibraries?.ContainsMember(operation.Property) == true)
						return;

					ctx.ReportDiagnostic(Diagnostic.Create(Rule,
						operation.Syntax.GetLocation(),
						operation.Property.OriginalDefinition.ToDisplayString(Format.NameFormat)));
				}
				break;
			case OperationKind.MethodReference:
				{
					var operation = (IMethodReferenceOperation)ctx.Operation;
					if (IsInsideNameOf(operation) || ReportStructuralRecordRuntimeSemanticUse(ctx, operation.Method))
						return;
                    if (operation.Method is { Arity: 1, DeclaredAccessibility: Accessibility.Private } target &&
                        GetModuleRuntimeWitnesses(ctx, runtimeWitnesses) is { } witnesses &&
                        !witnesses.GetSlots(target).IsDefaultOrEmpty)
                    {
                        ctx.ReportDiagnostic(Diagnostic.Create(Rule, operation.Syntax.GetLocation(), GenericRuntimeWitness.DirectCallRequired));
                        return;
                    }
					if (operation.Method.Parameters.Any(PropertyPathSelector.IsPathParameter))
					{
						ctx.ReportDiagnostic(Diagnostic.Create(InvalidPropertyPathRule, operation.Syntax.GetLocation(), PropertyPathSelector.DirectCallRequired));
						return;
					}

					var key = operation.Method.OriginalDefinition.ToDisplayString(Format.NameFormat);
                    CheckType(ctx.ReportDiagnostic, operation.Method.ContainingType, operation.Syntax.GetLocation());
					CheckTypeArguments(ctx.ReportDiagnostic, operation.Method.TypeArguments, operation.Syntax.GetLocation());
					if (StructuralRecordSupport.IsModuleLocalRecordInstanceHelper(operation.Method) &&
						IsOwnedRecordModuleMember(ctx, operation.Method) &&
						operation.Parent?.Parent is not IEventAssignmentOperation)
						return;
					if (ReportErasedRecordInstanceMethod(ctx) || (StructuralRecordSupport.IsModuleLocalRecordStaticMember(operation.Method) && IsOwnedRecordModuleMember(ctx, operation.Method)))
						return;
					if (!Util.IsECMAScriptRecordProxyMember(
							operation.Method,
							operation.Instance?.Type ?? operation.Method.ContainingType) &&
						StructuralRecordSupport.IsNonStructuralRecordRuntimeMember(
						operation.Method,
						operation.Instance?.Type ?? operation.Method.ContainingType))
					{
						ctx.ReportDiagnostic(Diagnostic.Create(Rule,
							operation.Syntax.GetLocation(),
							key));
						return;
					}

					if (IsWhiteListedMember(operation.Method))
						return;

					if (IsSourceOrHostType(operation.Method.ContainingType) || ImportedLibraries?.ContainsMember(operation.Method) == true)
						return;

					ctx.ReportDiagnostic(Diagnostic.Create(Rule,
						operation.Syntax.GetLocation(),
						key));
				}
				break;
			case OperationKind.IsType:
				{
					var operation = (IIsTypeOperation)ctx.Operation;
					CheckType(
						ctx.ReportDiagnostic,
						operation.TypeOperand,
						operation.Syntax.GetLocation());
					CheckAmbiguousRuntimeTypeFilter(
						ctx.ReportDiagnostic,
						ctx.Compilation,
						operation.TypeOperand,
						operation.Syntax.GetLocation(),
						"type checks");
				}
				break;
			case OperationKind.IsPattern:
				{
					var operation = (IIsPatternOperation)ctx.Operation;
					CheckPatternTypes(ctx.ReportDiagnostic, operation.Pattern, operation.Syntax.GetLocation());
					CheckAmbiguousRuntimePattern(
						ctx.ReportDiagnostic,
						ctx.Compilation,
						operation.Pattern,
						operation.Syntax.GetLocation());
				}
				break;
			case OperationKind.Switch:
				{
					var operation = (ISwitchOperation)ctx.Operation;
					foreach (var @case in operation.Cases)
					{
						foreach (var clause in @case.Clauses.OfType<IPatternCaseClauseOperation>())
						{
							CheckPatternTypes(ctx.ReportDiagnostic, clause.Pattern, clause.Syntax.GetLocation());
							CheckAmbiguousRuntimePattern(
								ctx.ReportDiagnostic,
								ctx.Compilation,
								clause.Pattern,
								clause.Syntax.GetLocation());
						}
					}
				}
				break;
			case OperationKind.SwitchExpression:
				{
					var operation = (ISwitchExpressionOperation)ctx.Operation;
					foreach (var arm in operation.Arms)
					{
						CheckPatternTypes(ctx.ReportDiagnostic, arm.Pattern, arm.Syntax.GetLocation());
						CheckAmbiguousRuntimePattern(
							ctx.ReportDiagnostic,
							ctx.Compilation,
							arm.Pattern,
							arm.Syntax.GetLocation());
					}
				}
				break;
			case OperationKind.CatchClause:
				{
					var operation = (ICatchClauseOperation)ctx.Operation;
					if (operation.ExceptionType is null)
						return;

					CheckType(
						ctx.ReportDiagnostic,
						operation.ExceptionType,
						operation.Syntax.GetLocation());
					CheckAmbiguousRuntimeTypeFilter(
						ctx.ReportDiagnostic,
						ctx.Compilation,
						operation.ExceptionType,
						operation.Syntax.GetLocation(),
						"catch type filtering");
				}
				break;
			case OperationKind.TypeOf:
				{
					var operation = (ITypeOfOperation)ctx.Operation;
					CheckType(ctx.ReportDiagnostic, operation.TypeOperand, operation.Syntax.GetLocation());
				}
				break;
			case OperationKind.DefaultValue:
				CheckType(ctx.ReportDiagnostic, ctx.Operation.Type, ctx.Operation.Syntax.GetLocation());
				break;
			case OperationKind.Conversion:
				CheckType(ctx.ReportDiagnostic, ctx.Operation.Type, ctx.Operation.Syntax.GetLocation());
                var conversion = (IConversionOperation)ctx.Operation;
                CheckOperator(ctx.ReportDiagnostic, conversion.OperatorMethod, conversion.Syntax.GetLocation());
                if (conversion.IsTryCast)
                    CheckAmbiguousRuntimeTypeFilter(ctx.ReportDiagnostic, ctx.Compilation,
                        conversion.Type, conversion.Syntax.GetLocation(), "as type filtering");
				break;
			case OperationKind.ConditionalAccess:
				CheckType(ctx.ReportDiagnostic, ctx.Operation.Type, ctx.Operation.Syntax.GetLocation());
				break;
			case OperationKind.Await:
				CheckType(ctx.ReportDiagnostic, ctx.Operation.Type, ctx.Operation.Syntax.GetLocation());
				break;
			case OperationKind.Using:
				{
					var operation = (IUsingOperation)ctx.Operation;
					CheckType(ctx.ReportDiagnostic, operation.Resources.Type, operation.Syntax.GetLocation());
				}
				break;
			case OperationKind.EventReference:
				{
					var operation = (IEventReferenceOperation)ctx.Operation;
					if (!IsSupportedRuntimeMemberEvent(operation.Event))
					{
						ctx.ReportDiagnostic(Diagnostic.Create(Rule,
							operation.Syntax.GetLocation(),
							$"Event '{operation.Event.Name}'"));
					}
				}
				break;
			case OperationKind.EventAssignment:
				if (ctx.Operation is not IEventAssignmentOperation
					{
						EventReference: IEventReferenceOperation eventReference
					} ||
					!IsSupportedRuntimeMemberEvent(eventReference.Event))
				{
					ctx.ReportDiagnostic(Diagnostic.Create(Rule, ctx.Operation.Syntax.GetLocation(), $"Event"));
				}
				break;
			case OperationKind.AnonymousFunction:
				{
					var operation = (IAnonymousFunctionOperation)ctx.Operation;
					foreach (var param in operation.Symbol.Parameters)
						CheckType(ctx.ReportDiagnostic, param.Type, GetLocation(param.Locations));
				}
				break;
			case OperationKind.LocalFunction:
				{
					var operation = (ILocalFunctionOperation)ctx.Operation;
					CheckMethodSignature(ctx.ReportDiagnostic, operation.Symbol, operation.Syntax.GetLocation());
				}
				break;
		}
	}

	private static bool IsLibraryComponent(ITypeSymbol typeSymbol)
		=> typeSymbol.OriginalDefinition.GetAttributes().Any(static attribute =>
			ECMAScriptComponentMetadata.IsComponentAttribute(attribute));

	private void AnalysisSymbolEndAction(SymbolAnalysisContext ctx)
	{
		var symbol = (INamedTypeSymbol)ctx.Symbol;

		// The effective name resolver is shared with the compiler. This separate metadata check
		// exposes contradictory authored values before a later lowering phase hides one by precedence.
		CheckJavaScriptNameMetadataConflict(ctx.ReportDiagnostic, symbol);

		// 检查基类
		if (symbol.BaseType is not null && symbol.BaseType.SpecialType != SpecialType.System_Object)
			CheckType(ctx.ReportDiagnostic, symbol.BaseType, GetLocation(symbol.Locations));

		// 检查接口
		foreach (var iface in symbol.Interfaces)
			CheckType(ctx.ReportDiagnostic, iface, GetLocation(symbol.Locations));

		// 检查类型参数约束
		CheckTypeParameterConstraints(ctx.ReportDiagnostic, symbol.TypeParameters);

		foreach (var member in symbol.GetMembers())
		{
			CheckJavaScriptNameMetadataConflict(ctx.ReportDiagnostic, member);

			if (member is IFieldSymbol field)
				CheckType(ctx.ReportDiagnostic, field.Type, GetLocation(field.Locations));

			else if (member is IPropertySymbol property)
				CheckPropertySignature(ctx.ReportDiagnostic, property);

			else if (member is IMethodSymbol method)
			{
				if (method.AssociatedSymbol is IPropertySymbol or IEventSymbol)
					continue;

				// 不支持析构函数
				if (method.MethodKind == MethodKind.Destructor)
					ctx.ReportDiagnostic(Diagnostic.Create(Rule, GetLocation(method.Locations), "Destructor"));
				else
					CheckMethodSignature(ctx.ReportDiagnostic, method, GetLocation(method.Locations));
			}

			//else if (member is INamedTypeSymbol nestedType)
			//{
			//	// 内部不支持嵌套成员
			//	ctx.ReportDiagnostic(Diagnostic.Create(Rule, GetLocation(nestedType.Locations), $"Nested '{nestedType.TypeKind}'"));
			//}
		}

		if (HasECMAScriptModuleAttribute(symbol))
			CheckModuleJavaScriptNameScope(ctx.ReportDiagnostic, symbol);
		else if (IsRuntimeMemberClassForNameAnalysis(symbol))
			CheckRuntimeClassJavaScriptNameScope(ctx.ReportDiagnostic, symbol);
		else if (StructuralRecordSupport.IsStructuralRecordType(symbol) &&
			IsSourceOrHostType(symbol))
			CheckStructuralRecordJavaScriptNameScope(ctx.ReportDiagnostic, symbol);
	}

	private static void CheckJavaScriptNameMetadataConflict(
		Action<Diagnostic> report,
		ISymbol symbol)
	{
		var metadata = Util.GetJavaScriptNameMetadata(symbol);
		if (!metadata.HasConflictingExplicitNames)
			return;

		report(Diagnostic.Create(
			ConflictingJavaScriptNameMetadataRule,
			GetLocation(symbol.Locations),
			symbol.ToDisplayString(Format.NameFormat),
			metadata.DescriptionName!,
			metadata.ECMAScriptName!));
	}

	private static bool HasECMAScriptModuleAttribute(ITypeSymbol typeSymbol)
		=> typeSymbol.GetAttributes().Any(attribute =>
			string.Equals(
				attribute.AttributeClass?.ToDisplayString(),
				Util.ECMAScriptModuleAttributeMetadataName,
				StringComparison.Ordinal));

	private static bool IsRuntimeMemberClassForNameAnalysis(INamedTypeSymbol symbol)
	{
		if (symbol.TypeKind != TypeKind.Class ||
			symbol.IsRecord ||
			symbol.ContainingType is null)
		{
			return false;
		}

		for (var current = symbol.ContainingType; current is not null; current = current.ContainingType)
		{
			if (HasECMAScriptModuleAttribute(current))
				return true;
		}

		return false;
	}

	private static void CheckModuleJavaScriptNameScope(
		Action<Diagnostic> report,
		INamedTypeSymbol moduleType)
	{
		var names = new Dictionary<string, ISymbol>(StringComparer.Ordinal);
		foreach (var member in moduleType.GetMembers())
		{
			if (!IsExportedModuleNameCandidate(member))
				continue;

			if (member is IPropertySymbol property)
			{
				// Getter and setter are one logical export. Treating accessors separately would
				// report a legal pair as a collision and would disagree with the public API shape.
				if (!property.IsIndexer)
					CheckJavaScriptNameCollision(report, names, property, Util.GetConfigOrSymbolName(property));
				continue;
			}

			if (member is IFieldSymbol field)
			{
				// Auto-property backing storage is compiler plumbing and is never a public export.
				if (!field.IsImplicitlyDeclared || field.AssociatedSymbol is not IPropertySymbol)
					CheckJavaScriptNameCollision(report, names, field, Util.GetConfigOrSymbolName(field));
				continue;
			}

			if (member is IMethodSymbol method && method.MethodKind == MethodKind.Ordinary)
				CheckJavaScriptNameCollision(report, names, method, Util.GetConfigOrSymbolName(method));
			else if (member is INamedTypeSymbol type)
				CheckJavaScriptNameCollision(report, names, type, Util.GetConfigOrSymbolName(type));
		}
	}

	private static bool IsExportedModuleNameCandidate(ISymbol symbol)
	{
		if (symbol.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal))
			return false;

		return symbol switch
		{
			IFieldSymbol => true,
			IPropertySymbol property => !property.IsIndexer,
			IMethodSymbol method => method.MethodKind == MethodKind.Ordinary &&
				method.AssociatedSymbol is not IEventSymbol &&
				SourceExtensionMember.GetAuthoredMethod(method) is null,
			INamedTypeSymbol type => type.TypeKind == TypeKind.Class && !type.IsRecord,
			_ => false
		};
	}

	private static void CheckRuntimeClassJavaScriptNameScope(
		Action<Diagnostic> report,
		INamedTypeSymbol runtimeType)
	{
		var instanceNames = new Dictionary<string, ISymbol>(StringComparer.Ordinal);
		var staticNames = new Dictionary<string, ISymbol>(StringComparer.Ordinal);

		foreach (var member in runtimeType.GetMembers())
		{
			if (member is IFieldSymbol field)
			{
				if (field.IsImplicitlyDeclared || field.AssociatedSymbol is IEventSymbol)
					continue;

				var name = Util.GetConfigOrSymbolName(field);
				// Private fields emit as #private names; an ordinary method with the same text
				// is a different JavaScript property and does not collide with that storage slot.
				if (field.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal or Accessibility.ProtectedOrInternal)
					name = "#" + name;

				CheckJavaScriptNameCollision(
					report,
					field.IsStatic ? staticNames : instanceNames,
					field,
					name);
				continue;
			}

			if (member is IPropertySymbol property)
			{
				if (!property.IsIndexer)
					CheckJavaScriptNameCollision(
						report,
						property.IsStatic ? staticNames : instanceNames,
						property,
						Util.GetConfigOrSymbolName(property));
				continue;
			}

			if (member is IMethodSymbol method &&
				method.MethodKind == MethodKind.Ordinary &&
				method.AssociatedSymbol is not IEventSymbol &&
				SourceExtensionMember.GetAuthoredMethod(method) is null)
			{
				CheckJavaScriptNameCollision(
					report,
					method.IsStatic ? staticNames : instanceNames,
					method,
					Util.GetConfigOrSymbolName(method));
			}
		}
	}

	private static void CheckStructuralRecordJavaScriptNameScope(
		Action<Diagnostic> report,
		INamedTypeSymbol recordType)
	{
		var names = new Dictionary<string, ISymbol>(StringComparer.Ordinal);
		foreach (var property in recordType.GetMembers().OfType<IPropertySymbol>())
		{
			if (property.IsImplicitlyDeclared ||
				property.IsStatic ||
				property.IsIndexer ||
				!StructuralRecordSupport.IsStructuralRecordMember(property))
			{
				continue;
			}

			CheckJavaScriptNameCollision(
				report,
				names,
				property,
				Util.GetConfigOrSymbolName(property));
		}
	}

	private static void CheckJavaScriptNameCollision(
		Action<Diagnostic> report,
		Dictionary<string, ISymbol> names,
		ISymbol symbol,
		string name)
	{
		if (names.TryGetValue(name, out var existingSymbol))
		{
			if (SymbolEqualityComparer.Default.Equals(existingSymbol, symbol))
				return;

			report(Diagnostic.Create(
				ConflictingJavaScriptNameRule,
				GetLocation(symbol.Locations),
				name,
				existingSymbol.ToDisplayString(Format.NameFormat),
				symbol.ToDisplayString(Format.NameFormat)));
			return;
		}

		names.Add(name, symbol);
	}

	private static bool IsSupportedRuntimeMemberEvent(IEventSymbol eventSymbol)
	{
		// External host events do not use the member-class storage protocol. They are valid only
		// when both accessor symbols have an explicit compiler whitelist mapping; checking the
		// complete pair prevents an incomplete adapter from passing analysis and failing later.
		if (eventSymbol.AddMethod is not null &&
			eventSymbol.RemoveMethod is not null &&
			IsWhiteListedMember(eventSymbol.AddMethod) &&
			IsWhiteListedMember(eventSymbol.RemoveMethod))
		{
			return true;
		}

		if (!EventLowering.IsSupportedEvent(eventSymbol, out _))
			return false;

		var runtimeType = eventSymbol.ContainingType;
		// The default module converter flattens nested runtime classes recursively.
		// Deeper interfaces are outside that walk, but direct module interfaces provide event contracts.
		while (runtimeType.ContainingType is { } parent)
		{
			if (runtimeType.TypeKind != TypeKind.Class && parent.ContainingType is not null ||
				runtimeType.IsRecord)
				return false;

			runtimeType = parent;
		}

		return runtimeType.IsStatic && HasECMAScriptAttribute(runtimeType);
	}

	private static Location GetLocation(ImmutableArray<Location> locations)
		=> locations.FirstOrDefault(x => x.IsInSource) ?? Location.None;

	private static bool IsSupportedObjectLiteralIndexerReference(
		IPropertyReferenceOperation operation,
		ITypeSymbol? hostType)
	{
		if (!IsSingleParameterIndexer(operation.Property) ||
			!Util.IsObjectLiteralHostType(hostType))
		{
			return false;
		}

		return operation.Parent is ISimpleAssignmentOperation assignment &&
			   ReferenceEquals(assignment.Target, operation) &&
			   IsInsideObjectOrCollectionInitializer(assignment);
	}

	private static bool IsSingleParameterIndexer(IPropertySymbol property)
		=> property.IsIndexer && property.Parameters.Length == 1;

	private static bool IsInsideObjectOrCollectionInitializer(IOperation operation)
	{
		for (var current = operation.Parent; current is not null; current = current.Parent)
		{
			if (current is IObjectOrCollectionInitializerOperation)
				return true;

			if (current is IObjectCreationOperation or IAnonymousObjectCreationOperation)
				return false;
		}

		return false;
	}

	private static bool IsInsideNameOf(IOperation operation)
	{
		for (var current = operation.Parent; current is not null; current = current.Parent)
		{
			if (current is INameOfOperation)
				return true;
		}

		return false;
	}

	private static bool IsAttribute(ITypeSymbol typeSymbol)
	{
		if (typeSymbol.TypeKind != TypeKind.Class)
			return false;

		if (!typeSymbol.Name.EndsWith(Attribute, StringComparison.Ordinal))
			return false;

		if (typeSymbol.IsAbstract)
			return true;

		var current = typeSymbol;
		while (current is not null)
		{
			if (current.Name == Attribute)
				return true;

			current = current.BaseType;
		}

		return false;
	}

	private static void AnalyzeSpreadPropertyUsage(SymbolAnalysisContext context)
	{
		if (context.Symbol is not IPropertySymbol property)
			return;

		if (!HasSpreadAttribute(property))
			return;

		var location = GetLocation(property.Locations);
		if (property.IsStatic ||
			property.IsIndexer ||
			property.ContainingType is not INamedTypeSymbol { IsRecord: true })
		{
			context.ReportDiagnostic(Diagnostic.Create(InvalidSpreadUsageRule, location));
			return;
		}

		if (Util.GetSymbolConfigName(property) is not null)
		{
			context.ReportDiagnostic(Diagnostic.Create(
				ConflictingSpreadPropertyNameRule,
				location,
				property.ToDisplayString(Format.NameFormat)));
		}
	}

	private static bool HasSpreadAttribute(IPropertySymbol property)
		=> property.GetAttributes().Any(static attribute => attribute.AttributeClass?.ToDisplayString() == "ECMAScript.SpreadAttribute");

}
