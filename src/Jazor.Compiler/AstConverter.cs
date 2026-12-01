// File: AstConverter.cs
// Purpose: Builds the module-level ESTree artifact from a Roslyn source type.
// 负责成员组织、导入提升和模块声明；方法体语义必须委托给 SemanticWalker，不能在此绕过 lowering。
using Acornima;
using Acornima.Ast;
using ECMAScript.Contract;
using Jazor.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Immutable;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Jazor.Compiler;

/// <summary>
/// C# 到 JavaScript AST 转换器
/// 基于 Roslyn 将语义兼容的C#代码 AST 转换为 Acornima 的 AST (ESTree)
/// INamedTypeSymbol 的 TypeKind 是 TypeKind.Class
/// 当前classSymbol 对应的代码是一个public static 类，最终对应一个 Acornima es6 module
/// 内部发成员有公开的、私有的，有静态字段、静态属性、静态方法、类（非静态）、枚举（非静态）、接口、没有构造函数
/// 内部成员若是非private的，统一走具名导出；模块层不支持 default export
/// 静态字段 转换为 Acornima变量
/// 静态属性 转换为 Acornima方法（考虑get、set）
/// 静态方法 转换为 Acornima方法
/// 成员类 转换为 Acornima类
/// 成员枚举 仅作为编译期值域类型参与，不发射模块级 runtime 声明
/// 其他的如接口、委托、事件等，都忽略
/// 对于代码段，基于operationwalker 根据 IOperation 生成 Acornima AST
/// <para><b>职责边界</b></para>
/// AstConverter 负责模块级声明、成员组织和导入提升；表达式/语句语义统一交给 SemanticWalker。
/// 不要在这里通过字符串拼接绕过 walker，否则会丢失白名单裁决、稳定命名和 source origin。
/// </summary>
public class AstConverter(INamedTypeSymbol classSymbol, SemanticModel classModel, AstConverterOptions? options = null)
{
    private sealed record MemberConstructorLowering(
        IMethodSymbol Symbol,
        IInvocationOperation? Initializer,
        FunctionBody Body,
        string HelperName,
        ImmutableArray<PrimaryConstructorParameterStorage> PrimaryParameterStorage);

    private sealed record PrimaryConstructorParameterStorage(
        IParameterSymbol Parameter,
        string FieldName);

    private sealed record InstanceConstructorInitializer(
        IFieldSymbol Field,
        EqualsValueClauseSyntax Syntax);

    /// <summary>
    /// Projects captured primary-constructor parameters onto compiler-owned private storage.
    /// Primary constructor syntax has no Roslyn constructor-body operation, so later instance
    /// methods need an explicit carrier after the generated JavaScript constructor returns.
    /// </summary>
    private sealed class PrimaryConstructorParameterSemanticWalkerHost(
        IReadOnlyDictionary<string, string> storage,
        RuntimeClassPrivateStorage privateStorage) : SemanticWalkerHost
    {
        public override Expression? RewriteParameterReference(
            IParameterReferenceOperation operation,
            SenseArgument argument)
            => storage.TryGetValue(
                    operation.Parameter.OriginalDefinition.ToDisplayString(Format.NameFormat),
                    out var fieldName)
                ? new MemberExpression(
                    new ThisExpression(),
                    CreatePrivateStorageKey(fieldName),
                    computed: false,
                    optional: false)
                : null;

        private Expression CreatePrivateStorageKey(string fieldName)
            => privateStorage == RuntimeClassPrivateStorage.ProxySafeMangledProperties
                ? new Identifier(RuntimeClassPrivateStorageNames.GetSyntheticStorageName(privateStorage, fieldName))
                : new PrivateIdentifier(fieldName);
    }

    private sealed class ConstructorReferenceHost(IMethodSymbol constructor, bool includesReadonlyReferences = true) : SemanticWalkerHost
    {
        public override Expression? RewriteParameterReference(IParameterReferenceOperation operation, SenseArgument argument)
            => (operation.Parameter.RefKind is RefKind.Ref or RefKind.Out ||
                includesReadonlyReferences && operation.Parameter.RefKind == RefKind.In) &&
               SymbolEqualityComparer.Default.Equals(operation.Parameter.ContainingSymbol, constructor)
                ? Util.CreateConstructorReferenceAccess(new Identifier(operation.Parameter.Name))
                : null;
    }

    private readonly INamedTypeSymbol _classSymbol = classSymbol;
    private readonly SemanticModel _classModel = classModel;
    // GetSemanticModel creates a fresh binder. Partial declarations repeatedly visit the
    // same code-behind tree; reuse its model only within this converter's fixed Compilation.
    // 局部树模型不跨 compilation，也不改变主树传入的 SemanticModel/options。
    private readonly Dictionary<SyntaxTree, SemanticModel> _semanticModels = [];
    private readonly AstConverterOptions _options = options ?? AstConverterOptions.Default;
    private readonly AstConverterModulePolicy _modulePolicy = options?.ModulePolicy ?? AstConverterModulePolicy.Default;
    private readonly Dictionary<string, List<ImportDeclarationSpecifier>> _imports = [];
    private readonly Dictionary<string, string> _importBindings = [];
    private readonly Dictionary<string, string> _importLocalBindings = [];
    private readonly HashSet<string> _moduleCatalogImportPaths = new(StringComparer.Ordinal);

    /// <summary>
    /// 项目源码引用的完整项目路径。写出的 specifier 是相对的，
    /// 因此这个身份无法从生成文本直接取得，必须在 lowering 时显式记录。
    /// </summary>
    private readonly HashSet<string> _projectSourceImportKeys = new(StringComparer.Ordinal);
    private readonly ModuleNamePlan _moduleNamePlan = BuildModuleNamePlan(
        classSymbol,
        classModel,
        options?.MemberFilter,
        options?.ModulePolicy ?? AstConverterModulePolicy.Default,
        options?.Profile ?? AstConverterProfile.Standard,
        options?.SourceDependencyFilter,
        options?.DeclaredNames);
    private readonly IReadOnlyDictionary<ISymbol, string>? _declaredNameOverrides = options?.DeclaredNames;
    private readonly GenericRuntimeWitness _runtimeWitnesses = new(classModel.Compilation, classSymbol);
    private readonly SemanticWalkerHost? _semanticWalkerHost = options?.Host;
    private readonly string? _currentModuleImportPath = Util.GetECMAScriptModuleImportPath(classSymbol);

    /// <summary>
    /// <c>[Style]</c> 声明的样式 side-effect specifier，按声明顺序保留（顺序即 CSS 层叠顺序）。
    /// 这些边没有本地绑定，因此不参与 <see cref="_imports"/> 的死导入过滤。
    /// </summary>
    private readonly List<string> _styleSpecifiers = classSymbol is null
        ? []
        : [.. Util.GetStyleSpecifiers(classSymbol)];
    private HashSet<string>? _moduleDeclaredBindings;

    private HashSet<string> ModuleLocalNames => _moduleNamePlan.LocalNames;

    private IReadOnlyDictionary<ISymbol, string> ModuleDeclaredNames => _effectiveDeclaredNames ??= BuildEffectiveDeclaredNames();
    private IReadOnlyDictionary<ISymbol, string>? _effectiveDeclaredNames;

    /// <summary>
    /// The compiler's effective local bindings, including source helper classes. Hosts reuse
    /// this plan for expressions translated outside the ordinary module-member pass.
    /// </summary>
    public IReadOnlyDictionary<ISymbol, string> DeclaredNames => ModuleDeclaredNames;

    // An editor must recheck consumers when a body embedded from another source tree changes.
    internal ImmutableArray<INamedTypeSymbol> SourceDependencies => _moduleNamePlan.SourceTypes;

    private IReadOnlyDictionary<ISymbol, string> BuildEffectiveDeclaredNames()
    {
        if (_declaredNameOverrides is null)
            return _moduleNamePlan.DeclaredNames;
        var names = new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default);
        foreach (var pair in _declaredNameOverrides)
            names.Add(pair.Key, pair.Value);
        // Host overrides can deliberately omit instance fields projected to state/DI. Only
        // merge newly owned source types; merging ordinary root fields changes that protocol.
        foreach (var pair in _moduleNamePlan.DeclaredNames)
            if (IsRecordModuleHelper(pair.Key) ||
                pair.Key is INamedTypeSymbol type && _moduleNamePlan.SourceTypes.Contains(type, SymbolEqualityComparer.Default))
                names[pair.Key] = pair.Value;
        return names;
    }

    private HashSet<string> ReservedImportNames => _moduleNamePlan.ReservedImportNames;

    private HashSet<string> ModuleDeclaredBindings
        => _moduleDeclaredBindings ??= new HashSet<string>(ModuleDeclaredNames.Values, System.StringComparer.Ordinal);

    /// <summary>
    /// Logical imports resolved from pure Jazor assemblies during this conversion. They are
    /// artifact-graph edges, not resource-library requirements.
    /// </summary>
    internal IReadOnlyCollection<string> ModuleCatalogImportPaths => _moduleCatalogImportPaths;

    /// <summary>本模块引用到的项目源码完整路径键，用于选择资源库清单。</summary>
    public IReadOnlyCollection<string> ProjectSourceImportKeys => _projectSourceImportKeys;

    /// <summary>
    /// 将C# 14 ClassDeclarationSyntax 转换为Acornima.Ast.Module(es6+ module)
    /// </summary>
    /// <returns></returns>
    public Task<Module?> Convert() => Convert(CancellationToken.None);

    public ClassDeclaration ConvertRuntimeClass(INamedTypeSymbol symbol)
        => ConvertRuntimeClass(symbol, CancellationToken.None);

    public ClassDeclaration ConvertRuntimeClass(INamedTypeSymbol symbol, CancellationToken cancellationToken)
    {
        if (symbol is null)
            throw new ArgumentNullException(nameof(symbol));

        if (symbol is { TypeKind: TypeKind.Struct, IsRecord: false } &&
            (!ReadonlySourceStruct.CanLower(symbol) || !ModuleDeclaredNames.ContainsKey(symbol.OriginalDefinition)))
            throw CreateUnsupportedStructDeclarationException(symbol);

        if (!IsRuntimeMemberClass(symbol))
            throw new NotSupportedException($"Jazor runtime class conversion does not support {symbol.Kind}:{symbol.Name}.");

        return ConvertMemberClass(symbol, GetSupportedRuntimeClassBaseType(symbol), cancellationToken);
    }

    public ImmutableArray<ImportDeclaration> FlushImportDeclarations(IReadOnlyList<Statement> members)
        => BuildImportDeclarations(members).ToImmutableArray();

    internal Module ConvertLibraryModule(IEnumerable<INamedTypeSymbol> types, CancellationToken cancellationToken)
    {
        var members = new List<Statement>();
        var emitted = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var type in types) Append(type);
        return new Module(NodeList.From<Statement>(BuildImportDeclarations(members).Cast<Statement>().Concat(members)));

        void Append(INamedTypeSymbol type)
        {
            if (!emitted.Add(type)) return;
            var baseType = GetSupportedRuntimeClassBaseType(type);
            if (baseType is not null && ModuleDeclaredNames.ContainsKey(baseType.OriginalDefinition)) Append(baseType.OriginalDefinition);
            var declaration = ConvertMemberClass(type, baseType, cancellationToken);
            members.Add(new ExportNamedDeclaration(declaration, NodeList.From<ExportSpecifier>([]), null, NodeList.From<ImportAttribute>([])));
        }
    }

    public async Task<Module?> Convert(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // 检查是否为 public 顶层类型
        if (!IsAllowedTopLevelAccessibility(_classSymbol.DeclaredAccessibility))
            throw new NotSupportedException($"Jazor module class '{_classSymbol.Name}' must be public to be converted.");

        if (_classSymbol.ContainingType != null)
            throw new NotSupportedException($"Nested class '{_classSymbol.Name}' must be flattened before conversion.");

        ValidateModuleExportPolicy();

        var members = new List<Statement>();
        var moduleEvents = new List<Statement>();
        var staticConstructor = GetExplicitStaticConstructor(_classSymbol);
        var staticInitializers = staticConstructor is null ? null : new List<Statement>();
        if (staticConstructor is not null &&
            (_classSymbol.IsGenericType || _options.Host is not null ||
             !ReferenceEquals(_modulePolicy, AstConverterModulePolicy.Default) ||
             _classSymbol.GetMembers().OfType<IFieldSymbol>().Any(field => !field.IsConst &&
                 !ShouldBePrivate(field.DeclaredAccessibility) && ShouldIncludeModuleMember(field) && ShouldExportModuleMember(field))))
            throw RejectStaticConstructor(staticConstructor, "module");

        // CLR storage is zeroed before any authored initializer can call back into the
        // module. Product hosts own their setup/state initialization phases themselves.
        var defaultStorage = staticConstructor is not null || _options.Host is null && EnumerateModuleMembersForConversion()
            .OfType<IFieldSymbol>().Where(ShouldIncludeModuleMember)
            .Any(field => StructuralRecordSupport.IsModuleLocalRecordStaticMember(field) ||
                (GetFieldInitializerSyntax(field) is { } initializer &&
                 initializer.Value is not DefaultExpressionSyntax && !initializer.Value.IsKind(SyntaxKind.DefaultLiteralExpression) &&
                 !GetSemanticModel(initializer).GetConstantValue(initializer.Value).HasValue))
                ? new List<Statement>() : null;
        var emittedMemberClasses = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        // The zero-storage phase can construct these immutable value carriers.
        foreach (var type in EnumerateModuleMembersForConversion().OfType<INamedTypeSymbol>())
            if (ReadonlySourceStruct.CanLower(type) && ShouldIncludeModuleMember(type))
                AppendModuleClass(members, type, emittedMemberClasses, cancellationToken);
        foreach (var helper in _moduleNamePlan.SourceTypes.Where(ReadonlySourceStruct.CanLower))
            AppendSourceClass(helper);
        var defaultStorageIndex = members.Count;

        // Source helpers are local implementations, not additional public module exports.
        // Emit their classes before module initializers can instantiate them.
        foreach (var helper in _moduleNamePlan.SourceTypes.Where(IsRuntimeMemberClass))
            AppendSourceClass(helper);

        void AppendSourceClass(INamedTypeSymbol type)
        {
            if (!emittedMemberClasses.Add(type))
                return;
            var baseType = GetSupportedRuntimeClassBaseType(type);
            if (baseType is not null && _moduleNamePlan.SourceTypes.Contains(baseType, SymbolEqualityComparer.Default))
                AppendSourceClass(baseType);
            else if (baseType is not null && ModuleDeclaredNames.ContainsKey(baseType.OriginalDefinition))
                AppendModuleClass(members, baseType.OriginalDefinition, emittedMemberClasses, cancellationToken);
            members.Add(ConvertMemberClass(type, baseType, cancellationToken));
        }
        // Nested classes are separate lexical bindings. Emit them before ordinary module
        // initializers, with base declarations ordered by their bound C# symbols.
        foreach (var type in _moduleNamePlan.FlattenedNestedTypes)
            AppendModuleClass(members, type, emittedMemberClasses, cancellationToken);
        foreach (var helper in EnumerateModuleMembersForConversion().OfType<INamedTypeSymbol>())
        {
            if (helper.IsStatic && IsRuntimeMemberClass(helper) && ShouldIncludeModuleMember(helper))
                AppendModuleClass(members, helper, emittedMemberClasses, cancellationToken);
        }
        foreach (var member in EnumerateModuleMembersForConversion())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!ShouldIncludeModuleMember(member))
                continue;

            switch (member)
            {
                case IFieldSymbol field:
                    await ConvertModuleField(members, field, cancellationToken, defaultStorage, staticInitializers);
                    break;
                case IPropertySymbol:
                    break;                    
                // Property被Field和Method代替了
                case IEventSymbol eventSymbol:
                    ConvertModuleEvent(moduleEvents, eventSymbol, cancellationToken);
                    break;
                case IMethodSymbol { AssociatedSymbol: IEventSymbol }:
                    break;
                case IMethodSymbol func:
                    await ConvertModuleMethod(members, func, cancellationToken);
                    break;
                case INamedTypeSymbol handler when handler.TypeKind == TypeKind.Struct &&
                    Util.HasAttribute(handler, StatelessSourceHandler.AttributeName) && !StatelessSourceHandler.CanLower(handler):
                    throw new SymbolTransformationException(handler.Kind,
                        $"Interpolated string handler '{handler.Name}' must be a source class or a stateless source struct captured by the Jazor module.",
                        handler.Locations.FirstOrDefault(static location => location.IsInSource) ?? Location.None);
                case INamedTypeSymbol @class when IsRuntimeMemberClass(@class):
                    AppendModuleClass(members, @class, emittedMemberClasses, cancellationToken);
                    break;
                case INamedTypeSymbol recordType when recordType.IsRecord:
                    // record 统一走 structural lowering，不发射模块级 runtime 声明。
                    break;
                case INamedTypeSymbol { TypeKind: TypeKind.Struct } structure:
                    throw CreateUnsupportedStructDeclarationException(structure);
                case INamedTypeSymbol @enum when @enum.TypeKind == TypeKind.Enum:
                    // enum 在模块层走“声明擦除 + 使用点常量化”路线：
                    // 定义只存在于编译期，运行时不生成独立声明对象。
                    break;
                case INamedTypeSymbol { TypeKind: TypeKind.Interface or TypeKind.Delegate }:
                    // 接口和委托只描述编译期契约。
                    // 模块层仅保留其编译期约束，不发射 JS 声明。
                    break;
                default:
                    throw new NotSupportedException($"Jazor module class does not support {member.Kind}:{member.Name}.");
            }
        }

        if (staticConstructor is not null)
            defaultStorage!.AddRange(ConvertModuleStaticInitialization(staticConstructor, staticInitializers!, cancellationToken));
        if (defaultStorage is not null)
            members.InsertRange(defaultStorageIndex, defaultStorage);
        // 先初始化事件存储，模块或类的初始化器才可以安全地订阅。
        members.InsertRange(0, moduleEvents);
        var statements = NodeList.From(BuildImportDeclarations(members).Concat(members));
        return statements.Count > 0
            ? new Module(statements)
            : null;
    }

    private void AppendModuleClass(
        List<Statement> members,
        INamedTypeSymbol symbol,
        HashSet<INamedTypeSymbol> emittedMemberClasses,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!emittedMemberClasses.Add(symbol))
            return;

        var baseType = GetSupportedMemberBaseType(symbol);
        if (baseType is not null && ModuleDeclaredNames.ContainsKey(baseType.OriginalDefinition))
            AppendModuleClass(members, baseType.OriginalDefinition, emittedMemberClasses, cancellationToken);

        members.AddRange(ConvertModuleClass(symbol, baseType, cancellationToken));
    }

    private IEnumerable<ImportDeclaration> BuildImportDeclarations(IReadOnlyList<Statement> members)
    {
        // Collection happens while each member is lowered, but import declarations belong at the
        // module header. Retain only bindings actually referenced by the final AST: some host
        // rewrites claim a mapping and later replace its original expression entirely.
        // 先收集、后提升能让 walker 保持表达式语义；这里依据最终 AST 再过滤死导入。
        var referencedIdentifiers = CollectReferencedIdentifiers(members);

        // [Style] 是纯副作用边：没有本地绑定可过滤，按声明顺序原样发射。
        // 顺序即导入顺序，也是 CSS 层叠顺序。
        foreach (var styleSpecifier in _styleSpecifiers)
            yield return ImportDeclarationFactory.CreateSideEffect(styleSpecifier);

        foreach (var pair in _imports.OrderBy(static pair => pair.Key, System.StringComparer.Ordinal))
        {
            var uniqueSpecifiers = pair.Value
                .Where(specifier => ShouldRetainImportSpecifier(specifier, referencedIdentifiers))
                .ToArray();

            if (uniqueSpecifiers.Length > 0 &&
                string.Equals(
                    pair.Key,
                    _currentModuleImportPath,
                    System.StringComparison.Ordinal))
            {
                var importedNames = string.Join(
                    ", ",
                    uniqueSpecifiers.Select(GetImportedSpecifierName));
                throw new NotSupportedException(
                    $"Import '{importedNames}' resolves to the current module '{_currentModuleImportPath}', " +
                    "but that module does not declare a matching local binding.");
            }

            foreach (var declaration in ImportDeclarationFactory.Create(
                         pair.Key,
                         uniqueSpecifiers))
            {
                yield return declaration;
            }
        }
    }

    private static HashSet<string> CollectReferencedIdentifiers(IReadOnlyList<Statement> members)
        => AstReferenceAnalysis.CollectIdentifiers(members);

    private static bool ShouldRetainImportSpecifier(
        ImportDeclarationSpecifier specifier,
        HashSet<string> referencedIdentifiers)
        => referencedIdentifiers.Contains(specifier.Local.Name);

    private static string GetImportedSpecifierName(ImportDeclarationSpecifier specifier)
        => specifier switch
        {
            ImportSpecifier named when named.Imported is Identifier identifier => identifier.Name,
            ImportSpecifier named when named.Imported is StringLiteral literal => literal.Value,
            ImportDefaultSpecifier => "default",
            ImportNamespaceSpecifier => "*",
            _ => specifier.Local.Name
        };

    private void MergeImports(in SenseArgument argument)
    {
        // Do not normalize per member. The module owns dedupe and ordering after every member has
        // contributed, which keeps one import alias stable across fields, methods, and classes.
        // 不在此处排序/去重，避免局部转换顺序影响模块级 import 的最终形状。
        foreach (var pair in argument.FlushImportSpecifiers())
        {
            if (_imports.TryGetValue(pair.Key, out var list))
            {
                foreach (var specifier in pair.Value)
                    list.Add(specifier);
            }
            else
                _imports.Add(pair.Key, [.. pair.Value]);
        }
    }

    private SemanticWalker CreateSemanticWalker(
        CancellationToken cancellationToken,
        SemanticWalkerHost? host = null,
        INamedTypeSymbol? runtimeType = null,
        bool rewritePrimaryConstructorParameters = true)
    {
        SemanticWalkerHost? primaryConstructorHost = null;
        if (rewritePrimaryConstructorParameters && runtimeType is not null)
        {
            var parameterStorage = GetPrimaryConstructorParameterStorage(runtimeType);
            if (parameterStorage.Length > 0)
            {
                primaryConstructorHost = new PrimaryConstructorParameterSemanticWalkerHost(
                    parameterStorage.ToDictionary(
                        static storage => storage.Parameter.OriginalDefinition.ToDisplayString(Format.NameFormat),
                        static storage => storage.FieldName,
                        StringComparer.Ordinal),
                    _options.RuntimeClassPrivateStorage);
            }
        }

        var effectiveHost = CombineSemanticWalkerHosts(primaryConstructorHost, host, _semanticWalkerHost);
        return new SemanticWalker(
            _classSymbol,
            ModuleDeclaredNames,
            cancellationToken,
            _options.RuntimeClassPrivateStorage,
            RegisterStyleSpecifier)
        {
            Host = effectiveHost,
            RuntimeWitnesses = _runtimeWitnesses,
            LibraryImports = _options.LibraryImports ?? LibraryImportContext.ForCompilation(_classModel.Compilation)
        };
    }

    private void RegisterStyleSpecifier(string specifier)
    {
        if (!_styleSpecifiers.Contains(specifier, StringComparer.Ordinal))
            _styleSpecifiers.Add(specifier);
    }

    private static SemanticWalkerHost? CombineSemanticWalkerHosts(params SemanticWalkerHost?[] hosts)
    {
        var effectiveHosts = hosts
            .Where(static host => host is not null)
            .Cast<SemanticWalkerHost>()
            .ToArray();
        return effectiveHosts.Length switch
        {
            0 => null,
            1 => effectiveHosts[0],
            _ => new CompositeSemanticWalkerHost(effectiveHosts)
        };
    }

    private ImmutableArray<PrimaryConstructorParameterStorage> GetPrimaryConstructorParameterStorage(INamedTypeSymbol runtimeType)
    {
        foreach (var reference in runtimeType.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is not ClassDeclarationSyntax { ParameterList: { } parameterList } declaration)
                continue;

            var semanticModel = GetSemanticModel(declaration);
            var storage = ImmutableArray.CreateBuilder<PrimaryConstructorParameterStorage>(parameterList.Parameters.Count);
            foreach (var parameter in parameterList.Parameters)
            {
                // A valid primary-constructor parameter syntax always binds to its parameter
                // symbol in the owning compilation; keep this path aligned with Roslyn's
                // declaration contract instead of silently dropping a captured parameter.
                var parameterSymbol = semanticModel.GetDeclaredSymbol(parameter)!;

                storage.Add(new PrimaryConstructorParameterStorage(
                    parameterSymbol.OriginalDefinition,
                    "$jazorPrimary_" + Format.HashName(
                        parameterSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat)).TrimStart('_')));
            }

            return storage.MoveToImmutable();
        }

        return ImmutableArray<PrimaryConstructorParameterStorage>.Empty;
    }

    /// <summary>
    /// 为模块输出阶段创建共享导入上下文。
    /// 这里刻意让整个模块共用同一份导入绑定状态，
    /// 这样同一个外部符号在不同方法、字段初始化器或成员转换过程中
    /// 都会得到同一个本地名字，不会因为访问顺序不同而抖动。
    /// </summary>
    private SenseArgument CreateImportAwareArgument(Sense sense)
        => new SenseArgument(sense, UseImportAliases: true)
            .WithImportContext(
                _importBindings,
                _importLocalBindings,
                ReservedImportNames,
                _currentModuleImportPath,
                ModuleDeclaredBindings,
                _moduleCatalogImportPaths,
                _options.CurrentModuleOutputPath,
                _projectSourceImportKeys);

    private SemanticModel GetSemanticModel(SyntaxNode syntax)
    {
        if (syntax.SyntaxTree == _classModel.SyntaxTree)
            return _classModel;
        if (!_semanticModels.TryGetValue(syntax.SyntaxTree, out var model))
        {
            model = _classModel.Compilation.GetSemanticModel(syntax.SyntaxTree);
            _semanticModels.Add(syntax.SyntaxTree, model);
        }
        return model;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="statements"></param>
    /// <param name="symbol"></param>
    /// <returns></returns>
    private async Task ConvertModuleField(List<Statement> statements, IFieldSymbol symbol, CancellationToken cancellationToken,
        List<Statement>? defaultStorage = null, List<Statement>? staticInitializers = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var (declaration, localName) = await ConvertVariableField(symbol, cancellationToken);
        var target = statements;
        if (defaultStorage is not null && !symbol.IsConst)
        {
            var initializer = declaration.Declarations[0].Init;
            declaration = new VariableDeclaration(VariableDeclarationKind.Let, NodeList.From(
                new VariableDeclarator(new Identifier(localName), GetMemberFieldDefaultValue(symbol))));
            target = defaultStorage;
            if (GetFieldInitializerSyntax(symbol) is not null)
                (staticInitializers ?? statements).Add(new NonSpecialExpressionStatement(new AssignmentExpression(Operator.Assignment,
                    new Identifier(localName), initializer!)));
        }
        if (ShouldBePrivate(symbol.DeclaredAccessibility) ||
            !ShouldExportModuleMember(symbol))
            target.Add(declaration);
        else if (string.Equals(localName, GetModuleNamedExportName(symbol), System.StringComparison.Ordinal))
        {
            target.Add(new ExportNamedDeclaration(
                declaration,
                NodeList.From<ExportSpecifier>([]),
                null,
                NodeList.From<ImportAttribute>([])));
        }
        else
        {
            target.Add(declaration);
            target.Add(CreateNamedExport(localName, GetModuleNamedExportName(symbol)));
        }
    }

    private static EqualsValueClauseSyntax? GetFieldInitializerSyntax(IFieldSymbol field)
    {
        var owner = field.AssociatedSymbol ?? field;
        return owner.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax()).Select(syntax => syntax switch
        {
            VariableDeclaratorSyntax variable => variable.Initializer,
            PropertyDeclarationSyntax property => property.Initializer,
            _ => null
        }).FirstOrDefault(initializer => initializer is not null);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="statements"></param>
    /// <param name="symbol"></param>
    /// <returns></returns>
    /// <exception cref="NotSupportedException"></exception>
    private async Task ConvertModuleMethod(List<Statement> statements, IMethodSymbol symbol, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // A product module may explicitly bind interface lifecycle methods to named
        // host functions. Ordinary class interface dispatch still has no runtime slot.
        ValidateSourceCallable(symbol, _options.Host is not null &&
            _options.DeclaredNames?.ContainsKey(symbol.OriginalDefinition) == true);

        if (symbol.MethodKind == MethodKind.SharedConstructor)
            return;

        if (Util.IsBodylessInitAccessor(symbol))
            return;

        var parameters = new List<Node>();
        AddExtensionReceiverParameter(symbol, parameters);
		var refParas = new List<Expression>();
		var hasReturn = !symbol.ReturnsVoid;
        var implementation = symbol.PartialImplementationPart ?? symbol;
        foreach (var item in symbol.Parameters)
        {
            var implementationParameter = implementation.Parameters[item.Ordinal];
            // C# supplies a bound argument for omissions. Generic null metadata
            // represents a type-dependent default and cannot initialize a JS parameter.
            var parameterIdentifier = new Identifier(implementationParameter.Name);
            var expr = item is { HasExplicitDefaultValue: true, ExplicitDefaultValue: null, Type: ITypeParameterSymbol { IsReferenceType: false } }
                && _runtimeWitnesses.IsEligible(symbol)
                ? parameterIdentifier
                : ConvertParameter(item, parameterIdentifier);
            parameters.Add(expr);
            if (item.RefKind is RefKind.Out or RefKind.Ref)
                refParas.Add(expr);
        }

        foreach (var witness in _runtimeWitnesses.GetSlots(symbol))
            parameters.Add(new Identifier(witness.Name));

        // 获取方法体
        BlockSyntax? blockSyntax = null;
        ExpressionSyntax? expressionSyntax = null;
        foreach (var reference in implementation.DeclaringSyntaxReferences)
        {
            var syntax = await reference.GetSyntaxAsync(cancellationToken);
            if (syntax is MethodDeclarationSyntax methodDecl)
            {
                if (methodDecl.Body is not null)
                {
                    blockSyntax = methodDecl.Body;
                    break;
                }
                else if (methodDecl.ExpressionBody is not null)
                {
                    expressionSyntax = methodDecl.ExpressionBody.Expression;
                    break;
                }
            }
            else if (syntax is AccessorDeclarationSyntax accessorDecl)
            {
                if (accessorDecl.Body is not null)
                {
                    blockSyntax = accessorDecl.Body;
                    break;
                }
                else if (accessorDecl.ExpressionBody is not null)
                {
                    expressionSyntax = accessorDecl.ExpressionBody.Expression;
                    break;
                }
            }
            else if (syntax is ArrowExpressionClauseSyntax arrowExpr)
            {
                expressionSyntax = arrowExpr.Expression;
                break;
            }
        }

        FunctionBody? body = null;
        IOperation? functionOperation = null;
        if (blockSyntax is null && expressionSyntax is null &&
            (symbol.MethodKind == MethodKind.PropertyGet || symbol.MethodKind == MethodKind.PropertySet))
        {
            // 自动属性
            var displayString = symbol.AssociatedSymbol!.OriginalDefinition.ToDisplayString(Format.NameFormat);
            var fieldId = new Identifier(Format.HashName(displayString));
            if (symbol.MethodKind == MethodKind.PropertyGet)
            {
                var returnStmt = new ReturnStatement(fieldId);
                body = new FunctionBody(strict: true, body: NodeList.From<Statement>(returnStmt));
            }
            else
            {
                var value = new Identifier("value");
                var assignExpr = new AssignmentExpression(Operator.Assignment, fieldId, value);
                var assignStmt = new NonSpecialExpressionStatement(assignExpr);
                body = new FunctionBody(strict: true, body: NodeList.From<Statement>(assignStmt));
            }
        }
        else if (blockSyntax is not null)
        {
            // The source compilation has succeeded, and Roslyn always binds a method/accessor
            // block to IBlockOperation. This is an SDK semantic contract, not a best-effort probe.
            var operation = GetSemanticModel(blockSyntax).GetOperation(blockSyntax)!;
            functionOperation = operation;
            var walker = CreateSemanticWalker(cancellationToken);
            var argument = CreateImportAwareArgument(Sense.FunctionBody);
            body = MaterializeFunctionBody(walker.Visit(operation, argument)!, argument, symbol.ReturnsVoid);
            MergeImports(argument);
        }
        else if (expressionSyntax is not null)
        {
            // Expression-bodied members are equally guaranteed to have a semantic operation once
            // the owning source tree passed C# compilation.
            var model = GetSemanticModel(expressionSyntax);
            var operation = model.GetOperation(expressionSyntax);
            // The arrow owns the implicit conversion on its bound return. Keep the
            // direct expression scope for other methods to preserve their emitted names.
            var arrow = model.GetOperation(expressionSyntax.Parent!);
            var hasBoundOperatorConversion = arrow is IBlockOperation { Operations.Length: 1 } block &&
                block.Operations[0] is IReturnOperation { ReturnedValue: IConversionOperation { OperatorMethod: not null } };
            if (operation is null || hasBoundOperatorConversion ||
                SymbolEqualityComparer.Default.Equals(symbol.ReturnType.OriginalDefinition,
                    model.Compilation.GetTypeByMetadataName("System.Linq.Expressions.Expression`1")))
                operation = arrow!;
            functionOperation = operation;
            var walker = CreateSemanticWalker(cancellationToken);
            // Keep the historic expression-root scope key stable. The marker only distinguishes
            // a root `=> throw ...` from a nested throw expression during materialization.
            var argument = CreateImportAwareArgument(Sense.ExpressionBody);
            // Direct expression lowering bypasses VisitReturn, so carry the declared
            // tuple shape across this boundary just as a block return does.
            var visited = operation.Type is INamedTypeSymbol { IsTupleType: true } &&
                symbol.ReturnType is INamedTypeSymbol { IsTupleType: true }
                ? walker.TranslateTupleForTarget(operation, symbol.ReturnType, argument)
                : walker.Visit(operation, argument)!;
            MergeImports(argument);
            body = MaterializeFunctionBody(visited, argument, symbol.ReturnsVoid);
        }
        if (body is null)
            throw new NotSupportedException($"Jazor cannot convert method {symbol.Name}: no function body could be generated from its operation.");

        if (StructuralRecordSupport.IsModuleLocalRecordInstanceHelper(symbol))
        {
            // .call evaluates all C# arguments before the receiver is dereferenced.
            // Even an instance body that does not touch this must throw on a null receiver.
            var guard = new IfStatement(
                new NonLogicalBinaryExpression(Operator.Equality, new ThisExpression(), new NullLiteral("null")),
                new ThrowStatement(new NewExpression(new Identifier("TypeError"),
                    NodeList.From<Expression>(JavaScriptAstFactory.CreateStringLiteral("Record receiver is null.")))),
                null);
            body = new FunctionBody(NodeList.From<Statement>(new[] { guard }.Cast<Statement>().Concat(body.Body)), strict: true);
        }

        if (refParas.Count > 0)
            body = RefOutReturnProtocol.Apply(body, refParas, hasReturn);

        if (GetExplicitStaticConstructor(symbol.ContainingType) is { } moduleStaticConstructor)
        {
            if (symbol.IsAsync || functionOperation is not null && OperationTree.ContainsYieldOperation(functionOperation))
                throw RejectStaticConstructor(moduleStaticConstructor, "module");
            body = PrependStaticInitialization(body, symbol.ContainingType);
        }

        var localName = GetModuleDeclaredName(symbol);
        var identifier = new Identifier(localName);
        // todo:分析使用ArrowFunctionExpression的可能性
        var declaration = new FunctionDeclaration(
            id: identifier,
            parameters: NodeList.From(parameters),
            body: body,
            generator: functionOperation is not null && OperationTree.ContainsYieldOperation(functionOperation),
            async: symbol.IsAsync);

        if (symbol.ContainingType.IsExtension || ShouldBePrivate(symbol.DeclaredAccessibility) ||
            !ShouldExportModuleMember(symbol))
            AddModuleMethodDeclaration(statements, declaration, symbol);
        else if (string.Equals(localName, GetModuleNamedExportName(symbol), System.StringComparison.Ordinal))
        {
            AddModuleMethodDeclaration(statements, new ExportNamedDeclaration(
                declaration,
                NodeList.From<ExportSpecifier>([]),
                null,
                NodeList.From<ImportAttribute>([])), symbol);
        }
        else
        {
            AddModuleMethodDeclaration(statements, declaration, symbol);
            statements.Add(CreateNamedExport(localName, GetModuleNamedExportName(symbol)));
        }
    }

    private void AddModuleMethodDeclaration(
        List<Statement> statements,
        Statement declaration,
        IMethodSymbol symbol)
    {
        if (TryGetClrImportMemberName(symbol, out var memberName))
            statements.Add(new BlockComment($"jazor:clr-member {memberName}"));

        statements.Add(declaration);
    }

    private bool TryGetClrImportMemberName(IMethodSymbol symbol, out string memberName)
    {
        if (_options.Profile != AstConverterProfile.ClrRuntime)
        {
            memberName = string.Empty;
            return false;
        }

        return Util.TryGetJazorImportMapping(symbol, out memberName, out _);
    }

    private static bool TryGetClrImportRuntimeName(ISymbol symbol, out string runtimeName)
        => Util.TryGetJazorImportRuntimeName(symbol, out runtimeName);

    private async Task<(VariableDeclaration Declaration, string LocalName)> ConvertVariableField(IFieldSymbol symbol, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Expression? init = null;
        if (symbol.HasConstantValue)
            init = CreateEqualsValueClauseSyntaxLiteral(symbol.Type.SpecialType, symbol.ConstantValue);
        else
            foreach (var item in symbol.DeclaringSyntaxReferences)
            {
                // Source fields bind directly to VariableDeclaratorSyntax. Implicit property
                // backing fields have no declaration here and continue to the property route.
                var syntax = (VariableDeclaratorSyntax)await item.GetSyntaxAsync(cancellationToken);
                if (syntax.Initializer is not null)
                {
                    init = CreateEqualsValueClauseSyntaxLiteral(syntax.Initializer, cancellationToken);
                    break;
                }
            }

        string name;
        bool isPropertyInitOnly = false;
        if (symbol.AssociatedSymbol is IPropertySymbol property)
        {
            isPropertyInitOnly = property.DeclaringSyntaxReferences
                .Select(r => r.GetSyntax())
                .OfType<PropertyDeclarationSyntax>()
                .Any(static p => p.AccessorList?.Accessors.Any(a => a.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.InitAccessorDeclaration)) == true);
            if (symbol.IsImplicitlyDeclared)
                name = Format.HashName(symbol.AssociatedSymbol!.OriginalDefinition.ToDisplayString(Format.NameFormat));
            else
                name = Util.GetConfigOrSymbolName(symbol);

            // C#只有自动实现的属性或使用 ‘field’ 关键字的属性才能具有初始值设定项。
            // 要查找对应的属性，是否有初始化赋值
            if (init is null)
            {
                foreach (var item in property.DeclaringSyntaxReferences)
                {
                    var syntax = (PropertyDeclarationSyntax)await item.GetSyntaxAsync(cancellationToken);
                    if (syntax.Initializer is not null)
                    {
                        init = CreateEqualsValueClauseSyntaxLiteral(syntax.Initializer, cancellationToken);
                        break;
                    }
                }
            }
        }
        else
            name = Util.GetConfigOrSymbolName(symbol);

        name = GetModuleDeclaredName(symbol);

        init ??= GetMemberFieldDefaultValue(symbol);

        var identifier = new Identifier(name);
        var kind = symbol.IsConst || isPropertyInitOnly
            ? VariableDeclarationKind.Const
            : VariableDeclarationKind.Let;
        var declarator = new VariableDeclarator(identifier, init);
        var declaration = new VariableDeclaration(kind, NodeList.From([declarator]));

        return (declaration, name);
    }

    private static ExportNamedDeclaration CreateNamedExport(string localName, string exportName)
        => new ExportNamedDeclaration(
            null!,
            NodeList.From([
                new ExportSpecifier(
                    new Identifier(localName),
                    JavaScriptAstFactory.CreateModuleExportName(exportName))
            ]),
            null,
            NodeList.From<ImportAttribute>([]));

    private PropertyDefinition ConvertMemberField(
        IFieldSymbol symbol,
        bool suppressInitializer = false)
    {
        var name = GetMemberFieldDeclaredName(symbol);
        var init = suppressInitializer
            ? GetMemberFieldDefaultValue(symbol)
            : GetMemberFieldInitializer(symbol);

        Expression identifier = ShouldBePrivate(symbol.DeclaredAccessibility) && !Util.RequiresProtectedFieldStorage(symbol)
            ? CreatePrivateStorageKey(symbol, name)
            : new Identifier(name);
        return new PropertyDefinition(
            key: identifier,
            value: init,
            computed: false,
            isStatic: symbol.IsStatic,
            decorators: NodeList.Empty<Decorator>()
        );
    }

    private Expression? GetMemberFieldDefaultValue(IFieldSymbol symbol)
    {
        if (symbol.HasConstantValue)
            return CreateEqualsValueClauseSyntaxLiteral(symbol.Type.SpecialType, symbol.ConstantValue);

        // Field declarations and auto-property backing fields share the compiler-owned default
        // lowering. Do not synthesize a scalar fallback here: CLR carriers such as DateTime,
        // long, and tuple values need SemanticWalker to preserve imports and representation.
        var walker = CreateSemanticWalker(CancellationToken.None);
        var argument = CreateImportAwareArgument(Sense.Any);
        var defaultValue = walker.BuildImplicitMemberFieldDefaultValue(symbol, argument);
        MergeImports(argument);
        return defaultValue;
    }

    private Expression? GetMemberFieldInitializer(IFieldSymbol symbol)
    {
        if (symbol.HasConstantValue)
            return CreateEqualsValueClauseSyntaxLiteral(symbol.Type.SpecialType, symbol.ConstantValue);

        foreach (var item in symbol.DeclaringSyntaxReferences)
        {
            // Explicit source fields bind directly to VariableDeclaratorSyntax. Implicit backing
            // fields have no declaration here and are handled through their associated property.
            var syntax = (VariableDeclaratorSyntax)item.GetSyntax();
            if (syntax.Initializer is not null)
                return CreateEqualsValueClauseSyntaxLiteral(syntax.Initializer);
        }

        // Auto-properties materialize their private storage through the property conversion path.
        // Their implicit backing field has no declaration syntax of its own, so its initializer
        // remains owned by the associated source property.
        if (symbol.AssociatedSymbol is IPropertySymbol property)
        {
            foreach (var item in property.DeclaringSyntaxReferences)
            {
                var syntax = (PropertyDeclarationSyntax)item.GetSyntax();
                if (syntax.Initializer is not null)
                    return CreateEqualsValueClauseSyntaxLiteral(syntax.Initializer);
            }
        }

        return GetMemberFieldDefaultValue(symbol);
    }

    private Expression GetImplicitMemberFieldDefaultValue(IParameterSymbol parameter)
    {
        // Captured primary-constructor parameters become private JS class fields. Their initial
        // value is usually overwritten immediately, but it must still use CLR default semantics
        // because class-field initialization is observable in the generated runtime shape.
        var walker = CreateSemanticWalker(CancellationToken.None);
        var argument = CreateImportAwareArgument(Sense.Any);
        var defaultValue = walker.BuildImplicitPrimaryConstructorParameterDefaultValue(parameter, argument);
        MergeImports(argument);
        return defaultValue;
    }

    private FunctionBody ConvertMemberOperationToFunctionBody(
        IOperation operation,
        bool returnsVoid,
        CancellationToken cancellationToken,
        SemanticWalkerHost? host = null,
        INamedTypeSymbol? runtimeType = null,
        bool rewritePrimaryConstructorParameters = true,
        bool isExpressionBody = false)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var walker = CreateSemanticWalker(
            cancellationToken,
            host,
            runtimeType,
            rewritePrimaryConstructorParameters);
        var argument = CreateImportAwareArgument(isExpressionBody ? Sense.ExpressionBody : Sense.Any);
        var visited = walker.Visit(operation, argument)!;
        MergeImports(argument);

        return MaterializeFunctionBody(visited, argument, returnsVoid);
    }

    private MethodDefinition ConvertMemberMethod(IMethodSymbol symbol, CancellationToken cancellationToken, string? eventAccessorName = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ValidateSourceCallable(symbol, hasHostImplementation: eventAccessorName is not null);

        IOperation operation = null!;
        var isExpressionBody = false;
        foreach (var reference in symbol.DeclaringSyntaxReferences)
        {
            var syntax = reference.GetSyntax();
            if (syntax is BaseMethodDeclarationSyntax methodDecl)
            {
                if (methodDecl.Body is not null)
                {
                    operation = GetSemanticModel(methodDecl.Body).GetOperation(methodDecl.Body)!;
                    break;
                }
                else if (methodDecl.ExpressionBody is not null)
                {
                    operation = GetSemanticModel(methodDecl.ExpressionBody).GetOperation(methodDecl.ExpressionBody)!;
                    isExpressionBody = true;
                    break;
                }
            }
            else if (syntax is AccessorDeclarationSyntax accessorDecl)
            {
                if (accessorDecl.Body is not null)
                {
                    operation = GetSemanticModel(accessorDecl.Body).GetOperation(accessorDecl.Body)!;
                    break;
                }
                else if (accessorDecl.ExpressionBody is not null)
                {
                    operation = GetSemanticModel(accessorDecl.ExpressionBody).GetOperation(accessorDecl.ExpressionBody)!;
                    isExpressionBody = true;
                    break;
                }
            }
            else if (syntax is ArrowExpressionClauseSyntax arrowExpr)
            {
                operation = GetSemanticModel(arrowExpr.Expression).GetOperation(arrowExpr.Expression)!;
                isExpressionBody = true;
                break;
            }
        }

        var isExtension = symbol.ContainingType.IsExtension;
        var isProperty = symbol.AssociatedSymbol?.Kind == SymbolKind.Property;
        var isGenerator = operation is not null && OperationTree.ContainsYieldOperation(operation);
        FunctionBody body;
        if (operation is not null)
        {
            body = ConvertMemberOperationToFunctionBody(
                operation,
                symbol.ReturnsVoid,
                cancellationToken,
                runtimeType: symbol.ContainingType,
                isExpressionBody: isExpressionBody);
        }
        // Body-less property accessors only map to auto-properties.
        else if (isProperty)
        {
            var property = (IPropertySymbol)symbol.AssociatedSymbol!;
            var backingField = GetMemberBackingFieldSymbol(property);
            var backName = backingField is null
                ? Format.HashName(property.OriginalDefinition.ToDisplayString(Format.NameFormat))
                : GetMemberFieldDeclaredName(backingField);
            var backField = CreatePrivateStorageKey(backingField, backName);
            Expression receiver = symbol.IsStatic && GetExplicitStaticConstructor(symbol.ContainingType) is not null
                ? new Identifier(GetModuleDeclaredName(symbol.ContainingType))
                : new ThisExpression();
            if (backingField is not null)
                receiver = _options.Host?.RewriteAutoPropertyBackingFieldReceiver(backingField, receiver) ?? receiver;

            if (symbol.MethodKind == MethodKind.PropertyGet)
                body = new FunctionBody(
                    strict: true,
                    body: NodeList.From<Statement>(
                        new ReturnStatement(
                            new MemberExpression(
                                obj: receiver,
                                property: backField,
                                computed: false,
                                optional: false))));
            else
            {
                var value = new Identifier("value");
                body = new FunctionBody(
                        strict: true,
                        body: NodeList.From<Statement>(
                            new NonSpecialExpressionStatement(
                                new AssignmentExpression("=",
                                    new MemberExpression(
                                        obj: receiver,
                                        property: backField,
                                        computed: false,
                                        optional: false),
                                    value))));
            }
        }
        else
            throw new NotSupportedException($"Jazor member class method {symbol.Name} requires a body.");

        var parameters = new List<Node>();
        AddExtensionReceiverParameter(symbol, parameters);
        if (symbol.Parameters.Length > 0)
        {
            foreach (var p in symbol.Parameters)
                parameters.Add(ConvertParameter(p));
        }

        var isIndexerAccessor = symbol.AssociatedSymbol is IPropertySymbol { IsIndexer: true };
        var writableParameters = symbol.Parameters.Where(static parameter => parameter.RefKind is RefKind.Ref or RefKind.Out)
            .Select(parameter => (Expression)new Identifier(parameter.Name)).ToArray();
        if (writableParameters.Length > 0)
            // Runtime class methods use the same caller protocol as module functions. Library
            // recovery must not accept ref/out calls whose callee silently returns undefined.
            body = RefOutReturnProtocol.Apply(body, writableParameters, !symbol.ReturnsVoid);
        if (symbol.IsStatic && GetExplicitStaticConstructor(symbol.ContainingType) is { } staticConstructor)
        {
            if (symbol.IsAsync || isGenerator)
                throw RejectStaticConstructor(staticConstructor, "member");
            body = PrependStaticInitialization(body, symbol.ContainingType);
        }

        if (eventAccessorName is not null)
        {
            // Custom accessors receive a callable delegate value, including the original method
            // receiver. Attach the pair so forwarding value to another event keeps identity.
            var receiver = new Identifier("$eventReceiver");
            var value = (Identifier)parameters[0];
            parameters.Add(receiver);
            var restoreDelegate = new AssignmentExpression(Operator.Assignment, value,
                EventDelegateProtocol.RestoreHandler(value, receiver));
            body = new FunctionBody(NodeList.From(new[] { (Statement)new NonSpecialExpressionStatement(restoreDelegate) }.Concat(body.Body)), strict: true);
        }
        var name = eventAccessorName ?? (isExtension ? SourceExtensionMember.GetHelperName(symbol) : isIndexerAccessor
            ? Util.GetMemberIndexerAccessorHelperName(symbol)
            : GetSymbolName(symbol));
        var key = new Identifier(name);

        var propertyKind = isProperty && !isIndexerAccessor && !isExtension
            ? (symbol.MethodKind == MethodKind.PropertyGet ? PropertyKind.Get : PropertyKind.Set)
            : PropertyKind.Method;

        return new MethodDefinition(
            propertyKind,
            key: key,
            value: new FunctionExpression(
                id: null,
                parameters: NodeList.From(parameters),
                body: body,
                generator: isGenerator,
                async: symbol.IsAsync),
            computed: false,
            isStatic: isExtension || symbol.IsStatic,
            decorators: NodeList.Empty<Decorator>()
        );
    }

    private void AddExtensionReceiverParameter(IMethodSymbol symbol, List<Node> parameters)
    {
        if (symbol.ContainingType is not { IsExtension: true } block || symbol.IsStatic)
            return;

        // Roslyn binds the authored receiver as a parameter in the block body. The
        // static helper uses that binding so lambdas capture the same lexical value.
        var receiver = block.ExtensionParameter!;
        if (receiver.RefKind != RefKind.None)
            throw new SymbolTransformationException(symbol.Kind,
                "Extension block receivers passed by reference require a storage-location protocol.",
                receiver.Locations[0]);
        parameters.Add(ConvertParameter(receiver));
    }

    private List<ClassProperty> ConvertMemberProperty(
        IPropertySymbol symbol,
        CancellationToken cancellationToken,
        bool suppressInitializer = false)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!symbol.ExplicitInterfaceImplementations.IsEmpty)
            throw new SyntaxNodeTransformationException(Microsoft.CodeAnalysis.CSharp.SyntaxKind.PropertyDeclaration,
                "Explicit interface properties require a bound runtime implementation slot; a qualified C# name is not a JavaScript accessor.", symbol.Locations[0]);

        var properties = new List<ClassProperty>();
        if (symbol.IsAbstract)
        {
            // Abstract accessors reserve the dispatch name without creating a JS
            // descriptor or storage. Keep signature diagnostics on the declaration.
            if (symbol.GetMethod is { } getter)
                ValidateSourceCallable(getter);
            return properties;
        }

        // 找出BackingField
        var backName = $"<{symbol.Name}>k__BackingField";
        var backingFieldSymbol = symbol.ContainingType
                .GetMembers(backName)
                .OfType<IFieldSymbol>()
                .FirstOrDefault();
        if (backingFieldSymbol is not null)
        {
            var backingFieldDecl = ConvertMemberField(backingFieldSymbol, suppressInitializer);
            properties.Add(backingFieldDecl);
        }

        // 处理 getter
        if (symbol.GetMethod is not null && (_options.RuntimeMemberFilter?.Invoke(symbol.GetMethod) ?? true))
        {
            var getFuncDecl = ConvertMemberMethod(symbol.GetMethod, cancellationToken);
            properties.Add(getFuncDecl);
        }

        // 处理 setter
        if (symbol.SetMethod is not null && (_options.RuntimeMemberFilter?.Invoke(symbol.SetMethod) ?? true))
        {
            if (!Util.IsBodylessInitAccessor(symbol.SetMethod))
            {
                var setFuncDecl = ConvertMemberMethod(symbol.SetMethod, cancellationToken);
                properties.Add(setFuncDecl);
            }
        }

        if (properties.OfType<MethodDefinition>().Any() && !symbol.IsIndexer && symbol.IsOverride &&
            (symbol.GetMethod is null || symbol.SetMethod is null))
        {
            // A JS property descriptor hides both inherited accessors. When C#
            // overrides only one, forward its implemented counterpart through super.
            var needsGetter = symbol.GetMethod is null;
            for (var parent = symbol.OverriddenProperty; parent is not null; parent = parent.OverriddenProperty)
            {
                var inherited = needsGetter ? parent.GetMethod : parent.SetMethod;
                if (inherited is null)
                    continue;
                if (!inherited.IsAbstract && !Util.IsBodylessInitAccessor(inherited) &&
                    (_options.RuntimeMemberFilter?.Invoke(inherited) ?? true))
                    properties.Add(CreateInheritedPropertyAccessor(symbol, needsGetter));
                break;
            }
        }
        return properties;
    }

    private static MethodDefinition CreateInheritedPropertyAccessor(IPropertySymbol property, bool getter)
    {
        var key = new Identifier(Util.GetConfigOrSymbolName(property));
        var target = new MemberExpression(new Super(), key, computed: false, optional: false);
        var value = new Identifier("value");
        Statement forward = getter
            ? new ReturnStatement(target)
            : new NonSpecialExpressionStatement(new AssignmentExpression(Operator.Assignment, target, value));
        return new MethodDefinition(getter ? PropertyKind.Get : PropertyKind.Set, key,
            new FunctionExpression(null, getter ? NodeList.Empty<Node>() : NodeList.From<Node>(value),
                new FunctionBody(NodeList.From(forward), strict: true), generator: false, async: false),
            computed: false, isStatic: false, decorators: NodeList.Empty<Decorator>());
    }

    private void ConvertModuleEvent(List<Statement> statements, IEventSymbol symbol, CancellationToken cancellationToken)
    {
        if (!symbol.IsStatic)
            throw new SymbolTransformationException(symbol.Kind,
                $"Jazor module event '{symbol.Name}' must be static.",
                symbol.Locations.FirstOrDefault(static location => location.IsInSource) ?? Location.None);

        var exportAccessors = !ShouldBePrivate(symbol.DeclaredAccessibility) && ShouldExportModuleMember(symbol);
        foreach (var node in ConvertMemberEvent(symbol, cancellationToken))
        {
            if (node is PropertyDefinition storage)
            {
                statements.Add(new VariableDeclaration(VariableDeclarationKind.Const, NodeList.From(
                    new VariableDeclarator(new Identifier(EventLowering.GetStorageName(symbol)), storage.Value))));
                continue;
            }

            var method = (MethodDefinition)node;
            var name = (Identifier)method.Key;
            var body = (FunctionBody)method.Value.Body;
            // Custom accessors already go through ConvertMemberMethod. Synthesized
            // accessors need the same guard before touching the module's event storage.
            if (EventLowering.HasFieldLikeStorage(symbol) && GetExplicitStaticConstructor(symbol.ContainingType) is not null)
                body = PrependStaticInitialization(body, symbol.ContainingType);
            statements.Add(new FunctionDeclaration(name, method.Value.Params, body,
                generator: false, async: false) { UserData = method.UserData });
            if (exportAccessors && name.Name != EventLowering.GetSnapshotMethodName(symbol))
                statements.Add(CreateNamedExport(name.Name, name.Name));
        }
    }

    private IEnumerable<Node> ConvertMemberEvent(IEventSymbol symbol, CancellationToken cancellationToken)
    {
        _ = EventLowering.GetInvokeMethod(symbol);
        if (symbol.IsAbstract)
            yield break;

        if (!EventLowering.HasFieldLikeStorage(symbol))
        {
            yield return WithEventOrigin(ConvertMemberMethod(symbol.AddMethod!, cancellationToken, EventLowering.GetAddMethodName(symbol)),
                symbol.AddMethod!, synthetic: false);
            yield return WithEventOrigin(ConvertMemberMethod(symbol.RemoveMethod!, cancellationToken, EventLowering.GetRemoveMethodName(symbol)),
                symbol.RemoveMethod!, synthetic: false);
            yield break;
        }

        yield return WithEventOrigin(new PropertyDefinition(
            key: CreateSyntheticPrivateStorageKey(EventLowering.GetStorageName(symbol)),
            value: new ArrayExpression(NodeList.Empty<Expression?>()),
            computed: false,
            isStatic: symbol.IsStatic,
            decorators: NodeList.Empty<Decorator>()), symbol, synthetic: true);
        yield return WithEventOrigin(CreateEventAddMethod(symbol), symbol, synthetic: true);
        yield return WithEventOrigin(CreateEventRemoveMethod(symbol), symbol, synthetic: true);
        yield return WithEventOrigin(CreateEventSnapshotMethod(symbol), symbol, synthetic: true);
    }

    private static T WithEventOrigin<T>(T node, ISymbol symbol, bool synthetic) where T : Node
    {
        if (symbol.Locations.FirstOrDefault(static location => location.IsInSource) is { } location)
            node.UserData = SemanticWalker.CreateOrigin(location, synthetic, symbol.Name);
        return node;
    }

    private MethodDefinition CreateEventAddMethod(IEventSymbol symbol)
        => CreateEventMutationMethod(symbol, adds: true);

    private MethodDefinition CreateEventRemoveMethod(IEventSymbol symbol)
        => CreateEventMutationMethod(symbol, adds: false);

    private MethodDefinition CreateEventMutationMethod(IEventSymbol symbol, bool adds)
    {
        var handler = new Identifier("$eventHandler");
        var receiver = new Identifier("$eventReceiver");
        var update = EventDelegateProtocol.UpdateEventStorage(adds, CreateEventStorageAccess(symbol), handler, receiver);
        var name = adds ? EventLowering.GetAddMethodName(symbol) : EventLowering.GetRemoveMethodName(symbol);
        return CreateEventProtocolMethod(symbol, name, [handler, receiver],
            new FunctionBody(NodeList.From<Statement>(new NonSpecialExpressionStatement(update)), strict: true));
    }

    private MethodDefinition CreateEventSnapshotMethod(IEventSymbol symbol)
        => CreateEventProtocolMethod(symbol, EventLowering.GetSnapshotMethodName(symbol), [],
            new FunctionBody(NodeList.From<Statement>(
                new ReturnStatement(EventDelegateProtocol.Snapshot(CreateEventStorageAccess(symbol)))), strict: true));

    private static MethodDefinition CreateEventProtocolMethod(
        IEventSymbol symbol,
        string name,
        IReadOnlyList<Identifier> parameters,
        FunctionBody body)
        => new(
            PropertyKind.Method,
            key: new Identifier(name),
            value: new FunctionExpression(
                id: null,
                parameters: NodeList.From<Node>(parameters),
                body: body,
                generator: false,
                async: false),
            computed: false,
            isStatic: symbol.IsStatic,
            decorators: NodeList.Empty<Decorator>());

    private Expression CreateEventStorageAccess(IEventSymbol symbol)
    {
        var name = EventLowering.GetStorageName(symbol);
        if (IsModuleEvent(symbol))
            return new Identifier(name);
        // Private static fields are owned by the declaring class, even if an accessor is
        // inherited and called with a derived constructor as its JavaScript receiver.
        Expression owner = symbol.IsStatic
            ? new Identifier(GetModuleDeclaredName(symbol.ContainingType))
            : new ThisExpression();
        return new MemberExpression(owner, CreateSyntheticPrivateStorageKey(name), false, false);
    }

    private bool IsModuleEvent(IEventSymbol symbol)
        => _modulePolicy.EnumerateModuleTypes(_classSymbol)
            .Any(type => SymbolEqualityComparer.Default.Equals(type, symbol.ContainingType));

    private MethodDefinition ConvertMemberConstructor(
        MemberConstructorLowering lowering,
        INamedTypeSymbol? baseType,
        ImmutableArray<InstanceConstructorInitializer> initializers,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (lowering.Initializer?.Syntax is ConstructorInitializerSyntax initializer &&
            initializer.IsKind(SyntaxKind.ThisConstructorInitializer))
            throw new OperationTransformationException(lowering.Initializer, "The chained constructor is excluded from the runtime class.");

        var parameters = lowering.Symbol.Parameters.Select(parameter => ConvertParameter(parameter)).ToList<Node>();

        var body = lowering.Body;
        var writableParameters = lowering.Symbol.Parameters
            .Where(static parameter => parameter.RefKind is RefKind.Ref or RefKind.Out)
            .Select(static parameter => new Identifier(parameter.Name))
            .ToArray();

        var statements = new List<Statement>();
        var containingType = lowering.Symbol.ContainingType;
        if (baseType is not null && GetExplicitStaticConstructor(containingType) is not null)
            statements.Add(CreateStaticInitializationCall(containingType));

        if (ReadonlySourceStruct.CanLower(containingType))
        {
            // default(T) bypasses the authored constructor after fields acquire CLR zeros.
            var defaultSelector = new Identifier("$jazor$zero");
            parameters.Insert(0, defaultSelector);
            statements.Add(new IfStatement(defaultSelector, new ReturnStatement(null), null));
        }
        if (writableParameters.Length > 0)
        {
            var sink = CreateConstructorRefOutSinkIdentifier(lowering.Symbol);
            parameters.Add(sink);
            // Legacy new calls append a sink and supply values. Chained super calls
            // supply live cells directly without a sink, preserving base-call aliasing.
            var wrapLegacyArguments = writableParameters.Select(static parameter =>
                (Statement)new NonSpecialExpressionStatement(new AssignmentExpression(
                    Operator.Assignment, parameter, SemanticWalker.CreateConstructorTemporary(parameter))));
            statements.Add(new IfStatement(
                new NonLogicalBinaryExpression(Operator.StrictInequality, sink, new Identifier("undefined")),
                new NestedBlockStatement(NodeList.From(wrapLegacyArguments)),
                null));

            body = ConstructorRefOutSinkProtocol.Apply(
                body,
                writableParameters.Select(static parameter => (Expression)Util.CreateConstructorReferenceAccess(parameter)).ToArray(),
                sink);
        }

        if (baseType is not null)
        {
            AppendDerivedConstructorInitialization(statements, containingType, initializers,
                CreateSuperConstructorStatements(lowering.Initializer, containingType, cancellationToken,
                    new ConstructorReferenceHost(lowering.Symbol, includesReadonlyReferences: false)), cancellationToken);
        }

        statements.AddRange(body.Body);
        body = new FunctionBody(NodeList.From(statements), body.Strict);

        return new MethodDefinition(
            PropertyKind.Method,
            key: new Identifier("constructor"),
            value: new FunctionExpression(
                id: null,
                parameters: NodeList.From(parameters),
                body: body,
                generator: false,
                async: false),
            computed: false,
            isStatic: false,
            decorators: NodeList.Empty<Decorator>());
    }

    private static Identifier CreateConstructorRefOutSinkIdentifier(IMethodSymbol constructor)
    {
        // `$jazorRefOut` is outside the C# identifier grammar, so a source parameter cannot
        // collide with this compiler-owned constructor protocol slot.
        return new Identifier("$jazorRefOut");
    }

    private MethodDefinition ConvertMemberConstructorDispatcher(
        INamedTypeSymbol containingType,
        IReadOnlyList<MemberConstructorLowering> lowerings,
        INamedTypeSymbol? baseType,
        ImmutableArray<InstanceConstructorInitializer> instanceInitializers,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var argsIdentifier = new Identifier("$args");
        var ctorIdentifier = new Identifier("$ctor");
        var statements = new List<Statement>
        {
            new VariableDeclaration(
                VariableDeclarationKind.Let,
                NodeList.From(new VariableDeclarator(argsIdentifier, new Identifier("arguments")))),
            new VariableDeclaration(
                VariableDeclarationKind.Let,
                NodeList.From(new VariableDeclarator(
                    ctorIdentifier,
                    new MemberExpression(
                        argsIdentifier,
                        new NumericLiteral(0, "0"),
                        computed: true,
                        optional: false))))
        };

        var bySymbol = lowerings.ToDictionary<MemberConstructorLowering, IMethodSymbol>(
            static lowering => lowering.Symbol.OriginalDefinition,
            SymbolEqualityComparer.Default);
        var fieldAssignments = (baseType is null ? instanceInitializers : [])
            .Select(initializer => (Statement)new NonSpecialExpressionStatement(
                new AssignmentExpression(Operator.Assignment, BuildFieldAccess(initializer.Field),
                    ConvertInstanceConstructorInitializerExpression(initializer.Syntax, null, containingType, cancellationToken))))
            .ToImmutableArray();
        foreach (var lowering in lowerings)
        {
            var branchStatements = new List<Statement>(
                BuildConstructorDispatcherParameterBindings(lowering, argsIdentifier, firstIndex: 1));
            AppendConstructorChain(branchStatements, lowering, bySymbol, baseType, fieldAssignments, instanceInitializers, new HashSet<ISymbol>(SymbolEqualityComparer.Default), cancellationToken);
            branchStatements.Add(new ReturnStatement(null));

            statements.Add(new IfStatement(
                new NonLogicalBinaryExpression(
                    Operator.StrictEquality,
                    ctorIdentifier,
                    JavaScriptAstFactory.CreateStringLiteral(lowering.HelperName)),
                new NestedBlockStatement(NodeList.From(branchStatements)),
                null));
        }

        statements.Add(new ThrowStatement(
            new NewExpression(
                new Identifier("Error"),
                NodeList.From<Expression>(
                    JavaScriptAstFactory.CreateStringLiteral(
                        $"No matching constructor overload for {containingType.Name}.")))));

        var body = new FunctionBody(NodeList.From(statements), strict: true);
        if (baseType is not null && GetExplicitStaticConstructor(containingType) is not null)
            body = PrependStaticInitialization(body, containingType);
        return new MethodDefinition(
            PropertyKind.Method,
            key: new Identifier("constructor"),
            value: new FunctionExpression(
                id: null,
                parameters: NodeList.Empty<Node>(),
                body: body,
                generator: false,
                async: false),
            computed: false,
            isStatic: false,
            decorators: NodeList.Empty<Decorator>());
    }

    private void AppendConstructorChain(
        List<Statement> statements,
        MemberConstructorLowering lowering,
        IReadOnlyDictionary<IMethodSymbol, MemberConstructorLowering> bySymbol,
        INamedTypeSymbol? baseType,
        ImmutableArray<Statement> fieldAssignments,
        ImmutableArray<InstanceConstructorInitializer> instanceInitializers,
        HashSet<ISymbol> chain,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        chain.Add(lowering.Symbol.OriginalDefinition);
        var initializer = lowering.Initializer;
        if (initializer?.Syntax is ConstructorInitializerSyntax syntax &&
            syntax.IsKind(SyntaxKind.ThisConstructorInitializer))
        {
            var targetSymbol = initializer.TargetMethod.OriginalDefinition;
            if (chain.Contains(targetSymbol))
                throw new OperationTransformationException(initializer, "The constructor initializer forms a circular this(...) chain.");
            if (!bySymbol.TryGetValue(targetSymbol, out var target))
                throw new OperationTransformationException(initializer, "The chained constructor is excluded from the runtime class.");

            var context = CreateImportAwareArgument(Sense.Any);
            var arguments = CreateSemanticWalker(cancellationToken,
                    new ConstructorReferenceHost(lowering.Symbol))
                .LowerConstructorInitializerArguments(initializer, context);
            MergeImports(context);
            statements.AddRange(MaterializeTemporaryDeclarationPrefix(context));

            // Evaluate with the caller's parameter bindings before introducing callee bindings.
            // 入参先求值，内层块允许构造函数重复使用相同的参数名。
            var argsIdentifier = new Identifier("$args" + target.HelperName);
            var argumentArray = SemanticWalker.WithOriginIfMissing(
                new ArrayExpression(NodeList.From<Expression?>(arguments)), initializer);
            statements.Add(new VariableDeclaration(
                VariableDeclarationKind.Const,
                NodeList.From(new VariableDeclarator(argsIdentifier, argumentArray))));
            var nested = new List<Statement>(
                BuildConstructorDispatcherParameterBindings(target, argsIdentifier, firstIndex: 0));
            AppendConstructorChain(nested, target, bySymbol, baseType, fieldAssignments, instanceInitializers, chain, cancellationToken);
            statements.Add(new NestedBlockStatement(NodeList.From(nested)));
        }
        else if (baseType is not null)
        {
            var type = lowering.Symbol.ContainingType;
            AppendDerivedConstructorInitialization(statements, type, instanceInitializers,
                CreateSuperConstructorStatements(initializer, type, cancellationToken,
                    new ConstructorReferenceHost(lowering.Symbol)), cancellationToken);
        }
        else
        {
            statements.AddRange(fieldAssignments);
        }

        statements.Add(new NonSpecialExpressionStatement(
            new CallExpression(
                new MemberExpression(new ThisExpression(), new Identifier(lowering.HelperName), computed: false, optional: false),
                NodeList.From<Expression>(lowering.Symbol.Parameters.Select(static parameter => new Identifier(parameter.Name))),
                optional: false)));
    }

    private MethodDefinition ConvertMemberConstructorHelper(MemberConstructorLowering lowering)
    {
        var parameters = new List<Node>();
        if (lowering.Symbol.Parameters.Length > 0)
        {
            foreach (var parameterSymbol in lowering.Symbol.Parameters)
                parameters.Add(new Identifier(parameterSymbol.Name));
        }

        return new MethodDefinition(
            PropertyKind.Method,
            key: new Identifier(lowering.HelperName),
            value: new FunctionExpression(
                id: null,
                parameters: NodeList.From(parameters),
                body: lowering.Body,
                generator: false,
                async: false),
            computed: false,
            isStatic: false,
            decorators: NodeList.Empty<Decorator>());
    }

    private ClassDeclaration ConvertMemberClass(
        INamedTypeSymbol symbol,
        INamedTypeSymbol? baseType,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // 终结器属于实例生命周期，即使宿主筛掉该成员，这个类型的 CLR 语义仍无法保留。
        var finalizer = symbol.GetMembers().OfType<IMethodSymbol>()
            .FirstOrDefault(static method => method.MethodKind == MethodKind.Destructor);
        if (finalizer is not null)
            ValidateSourceCallable(finalizer);

        ValidateRuntimeClassJavaScriptNameScope(symbol);

        var staticConstructor = GetExplicitStaticConstructor(symbol);
        if (staticConstructor is not null &&
            (symbol.IsGenericType || _options.Host is not null || _options.RuntimeMemberFilter is not null))
            throw RejectStaticConstructor(staticConstructor, "member");

        var nodes = new List<Node>();
        if (staticConstructor is not null && baseType is null && !symbol.IsStatic)
        {
            // Base-less JS classes evaluate instance fields before entering their
            // constructor body, so the guard must precede the first instance field.
            nodes.Add(new PropertyDefinition(new PrivateIdentifier("$initializeBeforeFields"),
                BuildStaticInitializationCall(symbol), false, false, NodeList.Empty<Decorator>()));
        }
        var staticInitializers = symbol.GetMembers().OfType<IFieldSymbol>()
            .Where(field => field.IsStatic && ShouldIncludeMemberClassMember(field.AssociatedSymbol ?? field))
            .Where(field => GetFieldInitializerSyntax(field) is not null).ToArray();
        var needsStaticInitializationBlock = staticConstructor is not null || staticInitializers.Any(field =>
            !GetSemanticModel(GetFieldInitializerSyntax(field)!).GetConstantValue(GetFieldInitializerSyntax(field)!.Value).HasValue);
        var constructorLowerings = GetMemberConstructorLowerings(symbol, baseType, cancellationToken);
        var hasExplicitConstructor = constructorLowerings.Count > 0;
        var hasPrimaryConstructor = constructorLowerings.Any(static lowering =>
            lowering.Symbol.DeclaringSyntaxReferences[0].GetSyntax() is ClassDeclarationSyntax);
        var chainedInitializer = constructorLowerings.Select(static lowering => lowering.Initializer)
            .FirstOrDefault(static initializer => initializer?.Syntax is ConstructorInitializerSyntax syntax &&
                syntax.IsKind(SyntaxKind.ThisConstructorInitializer));
        var instanceInitializers = baseType is not null || hasPrimaryConstructor || chainedInitializer is not null
            ? GetInstanceConstructorInitializers(symbol)
            : ImmutableArray<InstanceConstructorInitializer>.Empty;
        // Derived JS fields are installed after super() while CLR field initializers run
        // before it. A chain cannot reproduce a base body observing those initialized fields.
        if (chainedInitializer is not null && baseType is not null && !instanceInitializers.IsEmpty)
            throw new OperationTransformationException(chainedInitializer,
                "A derived this(...) constructor chain with instance field or property initializers requires pre-base instance initialization.");

        if (baseType is not null && chainedInitializer is null)
            ValidateBaseConstructorDispatch(symbol, baseType, constructorLowerings, instanceInitializers, cancellationToken);

        var deferredInitializers = new HashSet<IFieldSymbol>(
            instanceInitializers.Select(static initializer => initializer.Field.OriginalDefinition),
            SymbolEqualityComparer.Default);
        var constructorsEmitted = false;

        foreach (var member in EnumerateExtensionAwareMembers(symbol))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!ShouldIncludeMemberClassMember(member))
                continue;

            switch (member)
            {
                case IFieldSymbol field when field.IsImplicitlyDeclared:
                    break;
                case IFieldSymbol field when field.IsStatic && !field.IsConst && staticConstructor is not null:
                    nodes.AddRange(ConvertLazyStaticField(field));
                    break;
                case IFieldSymbol field:
                    nodes.Add(ConvertMemberField(
                        field,
                        suppressInitializer: deferredInitializers.Contains(field.OriginalDefinition) ||
                            needsStaticInitializationBlock && field.IsStatic));
                    break;
                case IPropertySymbol prop:
                    nodes.AddRange(ConvertMemberProperty(
                        prop,
                        cancellationToken,
                        suppressInitializer: needsStaticInitializationBlock && prop.IsStatic || HasDeferredConstructorInitializer(
                            prop,
                            deferredInitializers)));
                    break;
                case IMethodSymbol extensionMethod when extensionMethod.ContainingType.IsExtension:
                    nodes.Add(ConvertMemberMethod(extensionMethod, cancellationToken));
                    break;
                case IMethodSymbol accessor when accessor.AssociatedSymbol is IPropertySymbol:
                    break;
                case IMethodSymbol ctor when ctor.MethodKind == MethodKind.Constructor:
                    if (!ctor.IsImplicitlyDeclared && !constructorsEmitted && hasExplicitConstructor)
                    {
                        foreach (var parameterStorage in constructorLowerings
                                     .SelectMany(static lowering => lowering.PrimaryParameterStorage)
                                     .GroupBy(static storage => storage.FieldName, StringComparer.Ordinal)
                                     .Select(static group => group.First()))
                        {
                            nodes.Add(new PropertyDefinition(
                                key: CreateSyntheticPrivateStorageKey(parameterStorage.FieldName),
                                value: GetImplicitMemberFieldDefaultValue(parameterStorage.Parameter),
                                computed: false,
                                isStatic: false,
                                decorators: NodeList.Empty<Decorator>()));
                        }

                        if (constructorLowerings.Count == 1)
                        {
                            nodes.Add(ConvertMemberConstructor(constructorLowerings[0], baseType,
                                hasPrimaryConstructor ? [] : instanceInitializers, cancellationToken));
                        }
                        else
                        {
                            nodes.Add(ConvertMemberConstructorDispatcher(symbol, constructorLowerings, baseType,
                                hasPrimaryConstructor ? ImmutableArray<InstanceConstructorInitializer>.Empty : instanceInitializers,
                                cancellationToken));
                            foreach (var lowering in constructorLowerings)
                                nodes.Add(ConvertMemberConstructorHelper(lowering));
                        }

                        constructorsEmitted = true;
                    }
                    break;
                case IMethodSymbol { MethodKind: MethodKind.SharedConstructor }:
                    break;
                case IMethodSymbol accessor when accessor.AssociatedSymbol is IEventSymbol:
                    break;
                case IMethodSymbol explicitMethod when !explicitMethod.ExplicitInterfaceImplementations.IsEmpty:
                    nodes.Add(ConvertMemberMethod(explicitMethod, cancellationToken));
                    break;
                case IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator, IsStatic: false } instanceOperator:
                    throw new SymbolTransformationException(instanceOperator.Kind,
                        "Instance update and compound-assignment operators require a separate mutation protocol.", instanceOperator.Locations[0]);
                case IMethodSymbol func when func.MethodKind == MethodKind.Ordinary || Util.IsSourceRuntimeOperator(func):
                    if (func.IsAbstract)
                        ValidateSourceCallable(func);
                    else
                        nodes.Add(ConvertMemberMethod(func, cancellationToken));
                    break;
                case INamedTypeSymbol nestedEnum when nestedEnum.TypeKind == TypeKind.Enum:
                    // enum 在成员类内同样仅保留编译期值域角色，运行时声明擦除。
                    break;
                case INamedTypeSymbol nestedRecord when nestedRecord.IsRecord:
                    // record 在成员类内同样只保留编译期/结构化值语义，不发射 runtime class。
                    break;
                case INamedTypeSymbol { TypeKind: TypeKind.Struct } structure:
                    throw CreateUnsupportedStructDeclarationException(structure);
                case INamedTypeSymbol { TypeKind: TypeKind.Interface or TypeKind.Delegate }:
                    // 成员类里的编译期契约不占用运行时成员名。
                    break;
                case INamedTypeSymbol nestedClass when
                    ModuleDeclaredNames.ContainsKey(nestedClass.OriginalDefinition) &&
                    (_moduleNamePlan.FlattenedNestedTypes.Contains(nestedClass.OriginalDefinition, SymbolEqualityComparer.Default) ||
                     _modulePolicy.ShouldFlattenNestedRuntimeClass(_classSymbol, symbol, nestedClass)):
                    // A host may emit a nested runtime class separately at module scope. The
                    // shared declared-name plan keeps references stable across both declarations.
                    break;
                case IEventSymbol eventSymbol:
                    var loweredEvent = ConvertMemberEvent(eventSymbol, cancellationToken).ToArray();
                    // Static event storage must exist before any authored static initializer can subscribe.
                    if (eventSymbol.IsStatic && EventLowering.HasFieldLikeStorage(eventSymbol))
                    {
                        nodes.Insert(0, loweredEvent[0]);
                        nodes.AddRange(loweredEvent.Skip(1));
                    }
                    else
                    {
                        nodes.AddRange(loweredEvent);
                    }
                    break;
                default:
                    throw new SymbolTransformationException(member.Kind,
                        $"Jazor member class does not support {member.Kind}:{member.Name}.", member.Locations.FirstOrDefault() ?? Location.None);
            }
        }

        if (!hasExplicitConstructor && baseType is not null)
            nodes.Insert(0, CreateImplicitBaseConstructor(symbol, instanceInitializers, cancellationToken));

        // Interface-typed calls use the same slot for explicit and public implementations.
        // A derived class that reimplements the interface can change its binding even
        // when the selected public method is inherited.
        foreach (var (contract, implementation) in GetImplicitDisposeBindings(symbol))
        {
            var methodName = new Identifier(GetSymbolName(implementation));
            // A nonvirtual implementation stays bound to its declaring prototype
            // even if a derived class hides Dispose without reimplementing IDisposable.
            Expression target = new MemberExpression(new ThisExpression(), methodName, false, false);
            var arguments = NodeList.Empty<Expression>();
            if (!implementation.IsAbstract && !implementation.IsVirtual && !implementation.IsOverride)
            {
                var owner = new Identifier(GetModuleDeclaredName(implementation.ContainingType));
                var prototype = new MemberExpression(owner, new Identifier("prototype"), false, false);
                var method = new MemberExpression(prototype, methodName, false, false);
                target = new MemberExpression(method, new Identifier("call"), false, false);
                arguments = NodeList.From<Expression>(new ThisExpression());
            }
            var call = new CallExpression(target, arguments, optional: false);
            var body = new FunctionBody(NodeList.From<Statement>(new ReturnStatement(call)), strict: true);
            nodes.Add(new MethodDefinition(PropertyKind.Method, new Identifier(Util.GetDisposeInterfaceSlot(contract)!),
                new FunctionExpression(null, NodeList.Empty<Node>(), body, generator: false, async: false),
                computed: false, isStatic: false, decorators: NodeList.Empty<Decorator>()));
        }

        foreach (var (contract, implementation) in GetEventInterfaceBindings(symbol))
        {
            if (SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, EventLowering.GetAccessorSlot(implementation).OriginalDefinition))
                continue;
            nodes.Add(CreateEventInterfaceForwarder(contract, EventLowering.GetAddMethodName(contract), EventLowering.GetAddMethodName(implementation)));
            nodes.Add(CreateEventInterfaceForwarder(contract, EventLowering.GetRemoveMethodName(contract), EventLowering.GetRemoveMethodName(implementation)));
        }

        if (needsStaticInitializationBlock)
        {
            // CLR storage is zeroed as a group before initializer callbacks can observe later
            // fields. JS inline class fields initialize sequentially and would expose undefined.
            var initializers = new List<Statement>();
            foreach (var field in staticInitializers)
            {
                var authored = ConvertMemberField(field);
                var target = new MemberExpression(new ThisExpression(), authored.Key, authored.Computed, false);
                initializers.Add(new NonSpecialExpressionStatement(new AssignmentExpression(Operator.Assignment, target, authored.Value!)));
            }
            if (staticConstructor is null)
                nodes.Add(new StaticBlock(NodeList.From(initializers)));
            else
                nodes.AddRange(ConvertStaticInitialization(symbol, staticConstructor, initializers, cancellationToken));
        }

        var className = ModuleDeclaredNames.ContainsKey(symbol.OriginalDefinition)
            ? GetModuleDeclaredName(symbol)
            : Util.GetConfigOrSymbolName(symbol);
        Expression? superClass = null;
        if (baseType is not null)
        {
            if (ModuleDeclaredNames.ContainsKey(baseType.OriginalDefinition))
                superClass = new Identifier(GetModuleDeclaredName(baseType));
            else
            {
                var context = CreateImportAwareArgument(Sense.Any);
                var walker = CreateSemanticWalker(cancellationToken);
                superClass = walker.HasHostBaseBinding(baseType)
                    ? walker.BuildHostBaseReference(baseType, context)
                    : walker.BuildGeneratedBaseReference(baseType, context);
                MergeImports(context);
                if (FindAuthoredBaseType(symbol, baseType) is { } authoredBase)
                    superClass.UserData = SemanticWalker.CreateOrigin(authoredBase.Type.GetLocation());
            }
        }
        var declaration = new ClassDeclaration(
            id: new Identifier(className),
            superClass: superClass,
            body: new ClassBody(NodeList.From(nodes)),
            decorators: NodeList.Empty<Decorator>()
        );

        return declaration;
    }

    private static IMethodSymbol? GetExplicitStaticConstructor(INamedTypeSymbol type)
        => type.StaticConstructors.FirstOrDefault(static constructor => !constructor.IsImplicitlyDeclared);

    private FunctionBody PrependStaticInitialization(FunctionBody body, INamedTypeSymbol type)
        => new(NodeList.From(new[] { CreateStaticInitializationCall(type) }.Concat(body.Body)), body.Strict);

    private Statement CreateStaticInitializationCall(INamedTypeSymbol type)
        => new NonSpecialExpressionStatement(BuildStaticInitializationCall(type));

    private CallExpression BuildStaticInitializationCall(INamedTypeSymbol type)
        => new(SymbolEqualityComparer.Default.Equals(type, _classSymbol)
                ? new Identifier("$initializeType")
                : new MemberExpression(new Identifier(GetModuleDeclaredName(type)), new Identifier("$initializeType"), false, false),
            NodeList.Empty<Expression>(), false);

    private IEnumerable<Node> ConvertLazyStaticField(IFieldSymbol field)
    {
        var property = ConvertMemberField(field, suppressInitializer: true);
        var storage = new PrivateIdentifier("$static" + Format.HashName(field.OriginalDefinition.ToDisplayString(Format.NameFormat)));
        yield return new PropertyDefinition(storage, property.Value, false, true, NodeList.Empty<Decorator>());
        var receiver = new Identifier(GetModuleDeclaredName(field.ContainingType));
        var access = new MemberExpression(receiver, storage, false, false);
        var value = new Identifier("value");
        yield return CreateLazyStaticAccessor(PropertyKind.Get, new ReturnStatement(access), NodeList.Empty<Node>());
        yield return CreateLazyStaticAccessor(PropertyKind.Set, new NonSpecialExpressionStatement(
            new AssignmentExpression(Operator.Assignment, access, value)), NodeList.From<Node>(value));

        MethodDefinition CreateLazyStaticAccessor(PropertyKind kind, Statement statement, in NodeList<Node> parameters)
            => new(kind, property.Key,
                new FunctionExpression(null, parameters,
                    new FunctionBody(NodeList.From<Statement>(CreateStaticInitializationCall(field.ContainingType), statement), true),
                    generator: false, async: false), false, true, NodeList.Empty<Decorator>());
    }

    private IEnumerable<Node> ConvertStaticInitialization(INamedTypeSymbol type, IMethodSymbol constructor,
        List<Statement> initializers, CancellationToken cancellationToken)
    {
        var receiver = new Identifier(GetModuleDeclaredName(type));
        var stateKey = new PrivateIdentifier("$initializationState");
        var failureKey = new PrivateIdentifier("$initializationFailure");
        var state = new MemberExpression(receiver, stateKey, false, false);
        var failure = new MemberExpression(receiver, failureKey, false, false);
        yield return new PropertyDefinition(stateKey, StaticInitializationNumber(0), false, true, NodeList.Empty<Decorator>());
        yield return new PropertyDefinition(failureKey, null, false, true, NodeList.Empty<Decorator>());
        yield return new MethodDefinition(PropertyKind.Method, new Identifier("$initializeType"),
            new FunctionExpression(null, NodeList.Empty<Node>(),
                CreateStaticInitializationBody(type, constructor, initializers, state, failure, cancellationToken), false, false),
            false, true, NodeList.Empty<Decorator>());
    }

    private IEnumerable<Statement> ConvertModuleStaticInitialization(IMethodSymbol constructor,
        List<Statement> initializers, CancellationToken cancellationToken)
    {
        var state = new Identifier("$initializationState");
        var failure = new Identifier("$initializationFailure");
        yield return new VariableDeclaration(VariableDeclarationKind.Let, NodeList.From(
            new VariableDeclarator(state, StaticInitializationNumber(0)), new VariableDeclarator(failure, null)));
        yield return new FunctionDeclaration(new Identifier("$initializeType"), NodeList.Empty<Node>(),
            CreateStaticInitializationBody(constructor.ContainingType, constructor, initializers, state, failure, cancellationToken),
            generator: false, async: false);
    }

    private FunctionBody CreateStaticInitializationBody(INamedTypeSymbol type, IMethodSymbol constructor,
        List<Statement> initializers, Expression state, Expression failure, CancellationToken cancellationToken)
    {
        var error = new Identifier("$error");
        var syntax = (ConstructorDeclarationSyntax)constructor.DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
        var root = (SyntaxNode?)syntax.Body ?? syntax.ExpressionBody!.Expression;
        var operation = GetSemanticModel(root).GetOperation(root)!;
        var body = ConvertMemberOperationToFunctionBody(operation, returnsVoid: true, cancellationToken,
            runtimeType: type, isExpressionBody: syntax.ExpressionBody is not null);
        // Run authored statements in their own function. A bare return must complete
        // the initialization instead of leaving the type permanently marked running.
        var runBody = new ArrowFunctionExpression(NodeList.Empty<Node>(), body, expression: false, async: false);
        initializers.Add(new NonSpecialExpressionStatement(new CallExpression(runBody, NodeList.Empty<Expression>(), false)));
        initializers.Add(Assign(state, Number(2)));

        // 0 = untouched, 1 = running (same-thread reentry sees partial state), 2 = done,
        // 3 = failed. Cache the failing value independently because JS can throw null.
        Statement[] initialize =
        [
            new IfStatement(new NonLogicalBinaryExpression(Operator.StrictEquality, state, Number(3)), new ThrowStatement(failure), null),
            new IfStatement(new NonLogicalBinaryExpression(Operator.StrictInequality, state, Number(0)), new ReturnStatement(null), null),
            Assign(state, Number(1)),
            new TryStatement(new NestedBlockStatement(NodeList.From(initializers)),
                new CatchClause(error, new NestedBlockStatement(NodeList.From<Statement>(
                    Assign(failure, error), Assign(state, Number(3)), new ThrowStatement(error)))), null)
        ];

        return new FunctionBody(NodeList.From(initialize), true);

        static NumericLiteral Number(int value) => StaticInitializationNumber(value);
        static Statement Assign(Expression target, Expression value)
            => new NonSpecialExpressionStatement(new AssignmentExpression(Operator.Assignment, target, value));
    }

    private static NumericLiteral StaticInitializationNumber(int value)
        => new(value, value.ToString(CultureInfo.InvariantCulture));

    private static bool HasDeferredConstructorInitializer(
        IPropertySymbol property,
        ISet<IFieldSymbol> deferredInitializers)
    {
        if (property.IsStatic || deferredInitializers.Count == 0)
            return false;

        var backingField = property.ContainingType
            .GetMembers($"<{property.Name}>k__BackingField")
            .OfType<IFieldSymbol>()
            .FirstOrDefault();
        return backingField is not null &&
               deferredInitializers.Contains(backingField.OriginalDefinition);
    }

    private void ValidateRuntimeClassJavaScriptNameScope(INamedTypeSymbol runtimeType)
    {
        var instanceNames = new Dictionary<string, ISymbol>(System.StringComparer.Ordinal);
        var staticNames = new Dictionary<string, ISymbol>(System.StringComparer.Ordinal);

        // `constructor` remains an ES class structural slot even when C# has no explicit
        // constructor. An ECMAScriptName alias must never redefine instance construction.
        instanceNames.Add("constructor", runtimeType);
        // Inherited abstract contracts reserve prototype names even when their
        // declarations have no JavaScript body in the base.
        for (var parent = runtimeType.BaseType; parent is not null && parent.SpecialType != SpecialType.System_Object; parent = parent.BaseType)
        {
            foreach (var member in parent.GetMembers())
            {
                if (member.IsAbstract && member is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol { IsIndexer: false })
                    AddRuntimeClassJavaScriptName(instanceNames, member, Util.GetConfigOrSymbolName(member), runtimeType);
            }
        }
        // An inherited own field shadows a derived prototype member in JavaScript.
        // Preserve public field keys and diagnose an unrepresentable prototype collision.
        var inheritedFields = new Dictionary<string, IFieldSymbol>(StringComparer.Ordinal);
        for (var parent = runtimeType.BaseType; parent is not null &&
            ModuleDeclaredNames.ContainsKey(parent.OriginalDefinition); parent = parent.BaseType)
        {
            foreach (var field in parent.GetMembers().OfType<IFieldSymbol>())
            {
                if (!field.IsImplicitlyDeclared && !field.IsStatic &&
                    (field.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal ||
                        Util.RequiresProtectedFieldStorage(field)) && ShouldIncludeMemberClassMember(field))
                    inheritedFields[Util.GetRuntimeClassFieldName(field)] = field;
            }
        }
        foreach (var member in runtimeType.GetMembers())
        {
            if (member.IsStatic || !ShouldIncludeMemberClassMember(member) ||
                member is not (IPropertySymbol { IsIndexer: false } or IMethodSymbol { MethodKind: MethodKind.Ordinary }))
                continue;

            var name = Util.GetConfigOrSymbolName(member);
            if (inheritedFields.TryGetValue(name, out var field))
                throw new SymbolTransformationException(member.Kind,
                    $"JavaScript member name '{name}' would be shadowed by inherited field '{field.ToDisplayString()}'. Rename the member or give it a distinct ECMAScriptName.", member.Locations[0]);
        }

        foreach (var (contract, _) in GetImplicitDisposeBindings(runtimeType))
            AddRuntimeClassJavaScriptName(instanceNames, contract, Util.GetDisposeInterfaceSlot(contract)!, runtimeType);

        foreach (var (contract, _) in GetEventInterfaceBindings(runtimeType))
        {
            AddRuntimeClassJavaScriptName(instanceNames, contract, EventLowering.GetAddMethodName(contract), runtimeType);
            AddRuntimeClassJavaScriptName(instanceNames, contract, EventLowering.GetRemoveMethodName(contract), runtimeType);
        }

        foreach (var member in EnumerateExtensionAwareMembers(runtimeType))
        {
            // Auto-property backing fields are emitted from the property branch instead of the
            // normal field branch. They still become ordinary `$jazor$private$...` properties
            // in the Proxy-safe profile and therefore participate in the class name scope.
            // auto-property backing field 虽是隐式 symbol，但实际会发射，不能跳过冲突检查。
            if (member is IFieldSymbol
                {
                    IsImplicitlyDeclared: true,
                    AssociatedSymbol: IPropertySymbol associatedProperty
                } implicitBackingField)
            {
                if (ShouldIncludeMemberClassMember(associatedProperty))
                {
                    AddRuntimeClassJavaScriptName(
                        implicitBackingField.IsStatic ? staticNames : instanceNames,
                        implicitBackingField,
                        GetRuntimeClassPrivateStorageName(
                            implicitBackingField,
                            GetMemberFieldDeclaredName(implicitBackingField)),
                        runtimeType);
                }

                continue;
            }

            if (!ShouldIncludeMemberClassMember(member))
                continue;

            if (member is IMethodSymbol extensionMethod && extensionMethod.ContainingType.IsExtension)
            {
                AddRuntimeClassJavaScriptName(staticNames, member, SourceExtensionMember.GetHelperName(extensionMethod), runtimeType);
                continue;
            }

            Util.ValidateRuntimeClassOverrideName(member);

            if (member is IFieldSymbol field)
            {
                if (field.IsImplicitlyDeclared || field.AssociatedSymbol is IEventSymbol)
                    continue;

                var name = GetMemberFieldDeclaredName(field);
                if (ShouldBePrivate(field.DeclaredAccessibility) && !Util.RequiresProtectedFieldStorage(field))
                    name = GetRuntimeClassPrivateStorageName(field, name);

                AddRuntimeClassJavaScriptName(
                    field.IsStatic ? staticNames : instanceNames,
                    field,
                    name,
                    runtimeType);
                continue;
            }

            if (member is IPropertySymbol property)
            {
                if (!property.IsIndexer)
                {
                    AddRuntimeClassJavaScriptName(
                        property.IsStatic ? staticNames : instanceNames,
                        property,
                        Util.GetConfigOrSymbolName(property),
                        runtimeType);
                }

                continue;
            }

            if (member is IEventSymbol eventSymbol)
            {
                if (EventLowering.IsSupportedEvent(eventSymbol, out _))
                {
                    var eventNames = eventSymbol.IsStatic ? staticNames : instanceNames;
                    var slot = EventLowering.GetAccessorSlot(eventSymbol);
                    AddRuntimeClassJavaScriptName(eventNames, slot, EventLowering.GetAddMethodName(eventSymbol), runtimeType);
                    AddRuntimeClassJavaScriptName(eventNames, slot, EventLowering.GetRemoveMethodName(eventSymbol), runtimeType);
                    if (EventLowering.HasFieldLikeStorage(eventSymbol))
                    {
                        AddRuntimeClassJavaScriptName(eventNames, eventSymbol, GetRuntimeClassPrivateStorageName(
                            field: null, EventLowering.GetStorageName(eventSymbol)), runtimeType);
                        AddRuntimeClassJavaScriptName(eventNames, eventSymbol, EventLowering.GetSnapshotMethodName(eventSymbol), runtimeType);
                    }
                }
                continue;
            }

            if (member is IMethodSymbol method &&
                (method.MethodKind == MethodKind.Ordinary || Util.IsSourceRuntimeOperator(method) || Util.GetExplicitDisposeSlot(method) is not null) &&
                method.AssociatedSymbol is not IEventSymbol)
            {
                AddRuntimeClassJavaScriptName(
                    method.IsStatic ? staticNames : instanceNames,
                    method,
                    Util.GetConfigOrSymbolName(method),
                    runtimeType);
            }
        }

        var explicitConstructors = runtimeType.InstanceConstructors
            .Where(static constructor => !constructor.IsImplicitlyDeclared)
            .ToImmutableArray();
        if (explicitConstructors.Any(ShouldIncludeMemberClassMember))
        {
            foreach (var storage in GetPrimaryConstructorParameterStorage(runtimeType))
            {
                AddRuntimeClassJavaScriptName(
                    instanceNames,
                    storage.Parameter,
                    GetRuntimeClassPrivateStorageName(field: null, storage.FieldName),
                    runtimeType);
            }

            if (explicitConstructors.Length > 1)
            {
                foreach (var constructor in explicitConstructors)
                {
                    AddRuntimeClassJavaScriptName(
                        instanceNames,
                        constructor,
                        GetMemberConstructorHelperName(constructor),
                        runtimeType);
                }
            }
        }
    }

    private IEnumerable<(IMethodSymbol Contract, IMethodSymbol Implementation)> GetImplicitDisposeBindings(INamedTypeSymbol type)
    {
        foreach (var contractType in type.AllInterfaces)
        {
            if (contractType.Name is not ("IDisposable" or "IAsyncDisposable"))
                continue;
            foreach (var contract in contractType.GetMembers().OfType<IMethodSymbol>())
            {
                if (Util.GetDisposeInterfaceSlot(contract) is null ||
                    type.FindImplementationForInterfaceMember(contract) is not IMethodSymbol implementation ||
                    !implementation.ExplicitInterfaceImplementations.IsEmpty || !ShouldIncludeMemberClassMember(implementation))
                    continue;
                if (!SymbolEqualityComparer.Default.Equals(implementation, type.BaseType?.FindImplementationForInterfaceMember(contract)))
                    yield return (contract, implementation);
            }
        }
    }

    private IEnumerable<(IEventSymbol Contract, IEventSymbol Implementation)> GetEventInterfaceBindings(INamedTypeSymbol type)
    {
        var seen = new HashSet<IEventSymbol>(SymbolEqualityComparer.Default);
        foreach (var contractType in type.AllInterfaces)
        {
            if (!ModuleDeclaredNames.ContainsKey(contractType.OriginalDefinition) &&
                !SymbolEqualityComparer.Default.Equals(contractType.ContainingType?.OriginalDefinition, _classSymbol.OriginalDefinition))
                continue;
            foreach (var contract in contractType.GetMembers().OfType<IEventSymbol>())
            {
                if (!EventLowering.IsSupportedEvent(contract, out _) ||
                    type.FindImplementationForInterfaceMember(contract) is not IEventSymbol implementation ||
                    !ShouldIncludeMemberClassMember(implementation) ||
                    SymbolEqualityComparer.Default.Equals(implementation, type.BaseType?.FindImplementationForInterfaceMember(contract)))
                    continue;
                // An erased interface generic argument cannot select a different prototype slot.
                if (!seen.Add((IEventSymbol)contract.OriginalDefinition))
                    throw new SymbolTransformationException(contract.Kind,
                        $"Event '{contract.Name}' has multiple interface bindings with the same erased accessor slot.",
                        type.Locations.FirstOrDefault(static location => location.IsInSource) ?? Location.None);
                yield return (contract, implementation);
            }
        }
    }

    private static MethodDefinition CreateEventInterfaceForwarder(IEventSymbol contract, string name, string target)
    {
        var callback = new Identifier("$eventHandler");
        var receiver = new Identifier("$eventReceiver");
        var forward = new CallExpression(new MemberExpression(new ThisExpression(), new Identifier(target), false, false),
            NodeList.From<Expression>(callback, receiver), optional: false);
        return CreateEventProtocolMethod(contract, name, [callback, receiver],
            new FunctionBody(NodeList.From<Statement>(new NonSpecialExpressionStatement(forward)), strict: true));
    }

    private string GetRuntimeClassPrivateStorageName(IFieldSymbol? field, string fallbackName)
    {
        if (_options.RuntimeClassPrivateStorage != RuntimeClassPrivateStorage.ProxySafeMangledProperties)
            return "#" + fallbackName;

        return field is null
            ? RuntimeClassPrivateStorageNames.GetSyntheticStorageName(
                _options.RuntimeClassPrivateStorage,
                fallbackName)
            : RuntimeClassPrivateStorageNames.GetFieldStorageName(
                _options.RuntimeClassPrivateStorage,
                field,
                fallbackName);
    }

    private static void AddRuntimeClassJavaScriptName(
        Dictionary<string, ISymbol> names,
        ISymbol symbol,
        string name,
        INamedTypeSymbol runtimeType)
    {
        if (!names.TryGetValue(name, out var existingSymbol) ||
            SymbolEqualityComparer.Default.Equals(Util.GetRuntimeClassMemberSlot(existingSymbol).OriginalDefinition,
                Util.GetRuntimeClassMemberSlot(symbol).OriginalDefinition))
        {
            names[name] = symbol;
            return;
        }

        var message = $"Jazor runtime class '{runtimeType.ToDisplayString(Format.NameFormat)}' has duplicate JavaScript member name '{name}' for '" +
            $"{existingSymbol.ToDisplayString(Format.NameFormat)}' and '{symbol.ToDisplayString(Format.NameFormat)}'. " +
            "Use unique member names or explicit ECMAScriptName mappings.";
        // Primary-constructor storage is compiler-owned. Point the diagnostic at
        // the authored member whose chosen name overlaps that storage.
        if (symbol is IParameterSymbol)
            throw new SymbolTransformationException(existingSymbol.Kind, message, existingSymbol.Locations[0]);
        if (existingSymbol.IsAbstract && !SymbolEqualityComparer.Default.Equals(existingSymbol.ContainingType, runtimeType))
            throw new SymbolTransformationException(symbol.Kind, message, symbol.Locations[0]);
        throw new NotSupportedException(message);
    }

    private List<MemberConstructorLowering> GetMemberConstructorLowerings(
        INamedTypeSymbol symbol,
        INamedTypeSymbol? baseType,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var constructors = symbol.InstanceConstructors
            .Where(static ctor => !ctor.IsImplicitlyDeclared)
            .Where(constructor => _options.RuntimeMemberFilter?.Invoke(constructor) ?? true)
            .OrderBy(static ctor => ctor.DeclaringSyntaxReferences[0].Span.Start)
            .ToArray();

        if (constructors.Length > 1)
        {
            // Array params is already packed by Roslyn at bound call sites. Reference
            // arguments and custom params collections require a separate runtime contract.
            foreach (var parameter in constructors.SelectMany(static constructor => constructor.Parameters))
            {
                var modifier = parameter.IsParams && parameter.Type is not IArrayTypeSymbol
                    ? "non-array params" : parameter.RefKind switch
                {
                    RefKind.RefReadOnlyParameter => "ref readonly",
                    _ => null
                };
                if (modifier is null)
                    continue;

                var declaration = parameter.DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
                throw new SyntaxNodeTransformationException(
                    declaration.Kind(),
                    $"Constructor overload dispatch for '{symbol.Name}' does not support {modifier} parameter '{parameter.Name}'.",
                    declaration.GetLocation());
            }
        }

        return constructors
            .Select(constructor => PrepareMemberConstructorLowering(constructor, baseType, constructors.Length > 1, cancellationToken))
            .ToList();
    }

    private MemberConstructorLowering PrepareMemberConstructorLowering(
        IMethodSymbol symbol,
        INamedTypeSymbol? baseType,
        bool usesDispatcher,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ConstructorDeclarationSyntax? constructorSyntax = null;
        IInvocationOperation? initializerOperation = null;
        foreach (var reference in symbol.DeclaringSyntaxReferences)
        {
            switch (reference.GetSyntax())
            {
                case ConstructorDeclarationSyntax ctorDecl:
                    constructorSyntax = ctorDecl;
                    if (ctorDecl.Initializer is { } initializer &&
                        baseType is null && initializer.IsKind(SyntaxKind.BaseConstructorInitializer))
                    {
                        throw new SyntaxNodeTransformationException(
                            initializer.Kind(),
                            $"Jazor member class '{symbol.ContainingType.Name}' does not support an explicit initializer for the external base constructor.",
                            initializer.GetLocation());
                    }

                    if (baseType is not null || ctorDecl.Initializer is not null)
                    {
                        // Roslyn also binds an omitted base() to the accessible overload.
                        var bodyOperation = (IConstructorBodyOperation)GetSemanticModel(ctorDecl).GetOperation(ctorDecl, cancellationToken)!;
                        initializerOperation = (bodyOperation.Initializer as IExpressionStatementOperation)?.Operation as IInvocationOperation;
                        if (ctorDecl.Initializer is { } thisInitializer &&
                            thisInitializer.IsKind(SyntaxKind.ThisConstructorInitializer))
                        {
                            var error = GetSemanticModel(ctorDecl).GetDiagnostics(thisInitializer.Span, cancellationToken)
                                .FirstOrDefault(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
                            if (error is not null || initializerOperation is null)
                                throw new SyntaxNodeTransformationException(
                                    thisInitializer.Kind(),
                                    error?.GetMessage() ?? "Could not bind the chained constructor.",
                                    thisInitializer.GetLocation());
                        }
                    }

                    break;
                case ClassDeclarationSyntax { ParameterList: { } } primaryConstructorDeclaration:
                    return PreparePrimaryConstructorLowering(
                        symbol,
                        primaryConstructorDeclaration,
                        baseType,
                        cancellationToken);
            }

            if (constructorSyntax is not null)
                break;
        }

        if (constructorSyntax is null)
            throw new NotSupportedException($"Jazor member class constructor {symbol.Name} has no supported source declaration.");

        var declaredConstructor = constructorSyntax;
        var isExpressionBody = declaredConstructor.Body is null;
        var operation = declaredConstructor.Body is { } bodySyntax
            ? GetSemanticModel(bodySyntax).GetOperation(bodySyntax)!
            : GetSemanticModel(declaredConstructor.ExpressionBody!).GetOperation(declaredConstructor.ExpressionBody!)!;
        var body = ConvertMemberOperationToFunctionBody(
            operation,
            returnsVoid: true,
            cancellationToken,
            host: new ConstructorReferenceHost(symbol, includesReadonlyReferences: usesDispatcher),
            runtimeType: symbol.ContainingType,
            isExpressionBody: isExpressionBody);

        return new MemberConstructorLowering(
            Symbol: symbol,
            Initializer: initializerOperation,
            Body: body,
            HelperName: GetMemberConstructorHelperName(symbol),
            PrimaryParameterStorage: ImmutableArray<PrimaryConstructorParameterStorage>.Empty);
    }

    private MemberConstructorLowering PreparePrimaryConstructorLowering(
        IMethodSymbol symbol,
        ClassDeclarationSyntax declaration,
        INamedTypeSymbol? baseType,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var parameterStorage = GetPrimaryConstructorParameterStorage(symbol.ContainingType);
        var storageByParameter = parameterStorage.ToDictionary(
            static storage => storage.Parameter.OriginalDefinition.ToDisplayString(Format.NameFormat),
            static storage => storage.FieldName,
            StringComparer.Ordinal);
        var parameterHost = new PrimaryConstructorParameterSemanticWalkerHost(
            storageByParameter,
            _options.RuntimeClassPrivateStorage);
        var statements = new List<Statement>();

        // Primary constructor syntax has no IConstructorBodyOperation. Rebuild only the source
        // initialization phase here, in declaration order, and let SemanticWalker own every RHS.
        // The private slots are assigned first so later initializer expressions observe the same
        // captured parameter values as C# instance members.
        foreach (var storage in parameterStorage)
        {
            statements.Add(new NonSpecialExpressionStatement(
                new AssignmentExpression(
                    Operator.Assignment,
                    new MemberExpression(
                        new ThisExpression(),
                        CreateSyntheticPrivateStorageKey(storage.FieldName),
                        computed: false,
                        optional: false),
                    new Identifier(storage.Parameter.Name))));
        }

        foreach (var initializer in GetInstanceConstructorInitializers(symbol.ContainingType))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var expression = ConvertInstanceConstructorInitializerExpression(
                initializer.Syntax,
                parameterHost,
                symbol.ContainingType,
                cancellationToken);
            statements.Add(new NonSpecialExpressionStatement(
                new AssignmentExpression(
                    Operator.Assignment,
                    BuildFieldAccess(initializer.Field),
                    expression)));
        }

        return new MemberConstructorLowering(
            Symbol: symbol,
            Initializer: GetPrimaryConstructorBaseInvocation(declaration, baseType),
            Body: new FunctionBody(NodeList.From(statements), strict: true),
            HelperName: GetMemberConstructorHelperName(symbol),
            PrimaryParameterStorage: parameterStorage);
    }

    private void ValidateBaseConstructorDispatch(INamedTypeSymbol type, INamedTypeSymbol baseType,
        IReadOnlyList<MemberConstructorLowering> lowerings, ImmutableArray<InstanceConstructorInitializer> initializers,
        CancellationToken cancellationToken)
    {
        if (initializers.IsEmpty)
            return;

        var overriddenMethods = type.GetMembers().SelectMany(static member => member switch
        {
            IMethodSymbol method => new[] { method },
            IPropertySymbol property => new[] { property.GetMethod, property.SetMethod },
            _ => []
        }).Where(static method => method?.IsOverride == true).ToArray();
        if (overriddenMethods.Length == 0)
            return;

        // JS installs derived storage after super returns. A bound virtual call on
        // the base receiver can enter the override before that storage even exists.
        var constructors = new Queue<IMethodSymbol>();
        if (lowerings.Count == 0)
        {
            if (baseType.DeclaringSyntaxReferences.IsEmpty)
                return;
            constructors.Enqueue(ResolveImplicitBaseConstructor(type));
        }
        foreach (var lowering in lowerings)
            if (lowering.Initializer is { } initializer)
                constructors.Enqueue(initializer.TargetMethod);

        var examined = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        while (constructors.Count > 0)
        {
            var constructor = constructors.Dequeue().OriginalDefinition;
            if (!examined.Add(constructor) || constructor.ContainingType.SpecialType == SpecialType.System_Object)
                continue;
            if (constructor.IsImplicitlyDeclared && constructor.ContainingType.BaseType is { SpecialType: not SpecialType.System_Object } &&
                !constructor.ContainingType.DeclaringSyntaxReferences.IsEmpty)
            {
                constructors.Enqueue(ResolveImplicitBaseConstructor(constructor.ContainingType));
                continue;
            }

            foreach (var reference in constructor.DeclaringSyntaxReferences)
            {
                var syntax = reference.GetSyntax(cancellationToken);
                if (!_classModel.Compilation.SyntaxTrees.Contains(syntax.SyntaxTree))
                    continue;
                if (GetSemanticModel(syntax).GetOperation(syntax, cancellationToken) is not IConstructorBodyOperation body)
                    continue;
                if (body.Initializer is IExpressionStatementOperation { Operation: IInvocationOperation initializer })
                    constructors.Enqueue(initializer.TargetMethod);

                foreach (var operation in EnumerateConstructionOperations(body))
                {
                    var dispatched = operation switch
                    {
                        IInvocationOperation { IsVirtual: true } call when IsConstructionReceiver(call.Instance) =>
                            new[] { call.TargetMethod },
                        IPropertyReferenceOperation property when IsConstructionReceiver(property.Instance) &&
                            property.Instance!.Syntax is not BaseExpressionSyntax =>
                            GetDispatchedAccessors(property),
                        _ => []
                    };
                    if (dispatched.Length == 0)
                        continue;

                    var location = overriddenMethods.Where(method =>
                            dispatched.Any(accessor => accessor is not null && Overrides(method!, accessor)))
                        .SelectMany(method => method!.DeclaringSyntaxReferences)
                        .Select(reference => reference.GetSyntax(cancellationToken))
                        .Select(syntax => GetSemanticModel(syntax).GetOperation(syntax, cancellationToken))
                        .Where(operation => operation is not null)
                        .SelectMany(operation => EnumerateConstructionOperations(operation!))
                        .Select(operation => operation switch
                        {
                            IFieldReferenceOperation field when IsConstructionReceiver(field.Instance) => field.Field,
                            IPropertyReferenceOperation property when IsConstructionReceiver(property.Instance) => (ISymbol)property.Property,
                            _ => null
                        })
                        .OfType<ISymbol>()
                        .Select(referenced => initializers.FirstOrDefault(initializer => SymbolEqualityComparer.Default.Equals(
                            (initializer.Field.AssociatedSymbol ?? initializer.Field).OriginalDefinition, referenced.OriginalDefinition))?.Syntax)
                        .FirstOrDefault(syntax => syntax is not null);
                    if (location is null)
                        continue;
                    throw new SyntaxNodeTransformationException(location.Kind(),
                        $"'{type.Name}' requires pre-base instance initialization because '{constructor.ContainingType.Name}' calls an overridden member during construction. Move the call to the overridden member after construction.",
                        location.GetLocation());
                }
            }
        }

        IEnumerable<IOperation> EnumerateConstructionOperations(IOperation body)
            => EnumerateConstructionOperationsCore(body, new HashSet<ISymbol>(SymbolEqualityComparer.Default));

        IEnumerable<IOperation> EnumerateConstructionOperationsCore(IOperation body, HashSet<ISymbol> examinedHelpers)
        {
            foreach (var operation in EnumeratePotentiallyInvokedOperations(body))
            {
                yield return operation;

                // Roslyn exposes whether this call dispatches virtually. A fixed source
                // target on the construction receiver can be inspected regardless of visibility.
                if (operation is not IInvocationOperation
                    {
                        IsVirtual: false,
                        TargetMethod: { MethodKind: MethodKind.Ordinary } helper
                    } call || !IsConstructionReceiver(call.Instance) ||
                    !examinedHelpers.Add(helper.OriginalDefinition))
                    continue;

                foreach (var reference in helper.OriginalDefinition.DeclaringSyntaxReferences)
                {
                    var syntax = reference.GetSyntax(cancellationToken);
                    if (!_classModel.Compilation.SyntaxTrees.Contains(syntax.SyntaxTree) ||
                        GetSemanticModel(syntax).GetOperation(syntax, cancellationToken) is not IMethodBodyOperation helperBody)
                        continue;

                    foreach (var nested in EnumerateConstructionOperationsCore(helperBody, examinedHelpers))
                        yield return nested;
                }
            }
        }

        static bool IsConstructionReceiver(IOperation? receiver)
        {
            // Identity conversions and implicit reference upcasts keep this object.
            // An explicit downcast or user-defined conversion has its own runtime semantics.
            while (receiver is IConversionOperation conversion &&
                (conversion.Conversion.IsIdentity ||
                    conversion.Conversion is { IsImplicit: true, IsReference: true }))
                receiver = conversion.Operand;
            if (receiver is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance })
                return true;
            if (receiver is not ILocalReferenceOperation local || local.Local.RefKind != RefKind.None)
                return false;

            IOperation root = local;
            while (root.Parent is { } parent)
                root = parent;

            // Follow chains of local declarations whose uses only receive calls or
            // initialize another value alias. Reassignments, ref arguments and escapes
            // make the alias uncertain for the entire body.
            var initializer = root.Descendants().OfType<IVariableDeclaratorOperation>()
                .FirstOrDefault(declaration => SymbolEqualityComparer.Default.Equals(declaration.Symbol, local.Local))
                ?.Initializer?.Value;
            return root.Descendants().OfType<ILocalReferenceOperation>()
                    .Where(reference => SymbolEqualityComparer.Default.Equals(reference.Local, local.Local))
                    .All(reference => reference.Parent switch
                    {
                        IInvocationOperation invocation => invocation.Instance == reference,
                        IMemberReferenceOperation member => member.Instance == reference,
                        IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.RefKind: RefKind.None } } => true,
                        _ => false
                    }) && initializer is not null && initializer.Syntax.SpanStart < local.Syntax.SpanStart &&
                IsConstructionReceiver(initializer);
        }

        static IEnumerable<IOperation> EnumeratePotentiallyInvokedOperations(IOperation body)
        {
            return OperationTree.EnumerateInFunction(body, nested =>
            {
                // Only discard a declaration whose bound symbol has no references in the
                // enclosing body. Other delegate shapes may escape or be invoked immediately.
                return nested switch
                {
                    IAnonymousFunctionOperation
                    {
                        Parent: IDelegateCreationOperation
                        {
                            Parent: IVariableInitializerOperation { Parent: IVariableDeclaratorOperation variable }
                        }
                    } => body.Descendants().OfType<ILocalReferenceOperation>().Any(reference =>
                        SymbolEqualityComparer.Default.Equals(reference.Local, variable.Symbol)),
                    ILocalFunctionOperation local => body.Descendants().Any(operation => operation switch
                    {
                        IInvocationOperation call => SymbolEqualityComparer.Default.Equals(
                            call.TargetMethod.OriginalDefinition, local.Symbol.OriginalDefinition),
                        IMethodReferenceOperation reference => SymbolEqualityComparer.Default.Equals(
                            reference.Method.OriginalDefinition, local.Symbol.OriginalDefinition),
                        _ => false
                    }),
                    _ => true
                };
            });
        }

        static IMethodSymbol?[] GetDispatchedAccessors(IPropertyReferenceOperation property)
        {
            // Assignment calls the setter alone. Read-modify-write operations also
            // dispatch the getter, while properties used in the RHS are reads.
            return property.Parent switch
            {
                ISimpleAssignmentOperation assignment when ReferenceEquals(assignment.Target, property) =>
                    [property.Property.SetMethod],
                IAssignmentOperation assignment when ReferenceEquals(assignment.Target, property) =>
                    [property.Property.GetMethod, property.Property.SetMethod],
                IIncrementOrDecrementOperation update when ReferenceEquals(update.Target, property) =>
                    [property.Property.GetMethod, property.Property.SetMethod],
                _ => [property.Property.GetMethod]
            };
        }

        static bool Overrides(IMethodSymbol method, IMethodSymbol candidate)
        {
            for (var overridden = method.OverriddenMethod; overridden is not null; overridden = overridden.OverriddenMethod)
                if (SymbolEqualityComparer.Default.Equals(overridden.OriginalDefinition, candidate.OriginalDefinition))
                    return true;
            return false;
        }
    }

    private ImmutableArray<InstanceConstructorInitializer> GetInstanceConstructorInitializers(INamedTypeSymbol runtimeType)
    {
        var initializers = new List<InstanceConstructorInitializer>();
        foreach (var member in runtimeType.GetMembers())
        {
            if (!ShouldIncludeMemberClassMember(member))
                continue;

            switch (member)
            {
                case IFieldSymbol { IsStatic: false, IsImplicitlyDeclared: false } field:
                    foreach (var reference in field.DeclaringSyntaxReferences)
                    {
                        if (reference.GetSyntax() is VariableDeclaratorSyntax { Initializer: { } initializer })
                            initializers.Add(new InstanceConstructorInitializer(field, initializer));
                    }

                    break;
                case IPropertySymbol property when !property.IsStatic:
                    foreach (var reference in property.DeclaringSyntaxReferences)
                    {
                        if (reference.GetSyntax() is PropertyDeclarationSyntax { Initializer: { } initializer })
                        {
                            if (GetMemberBackingFieldSymbol(property) is { } backingField)
                                initializers.Add(new InstanceConstructorInitializer(backingField, initializer));
                        }
                    }

                    break;
            }
        }

        return initializers
            .OrderBy(static initializer => initializer.Syntax.SpanStart)
            .ToImmutableArray();
    }

    private Expression ConvertInstanceConstructorInitializerExpression(
        EqualsValueClauseSyntax syntax,
        SemanticWalkerHost? parameterHost,
        INamedTypeSymbol runtimeType,
        CancellationToken cancellationToken)
    {
        var operation = GetSemanticModel(syntax.Value).GetOperation(syntax.Value)!;
        var walker = CreateSemanticWalker(
            cancellationToken,
            parameterHost,
            runtimeType,
            rewritePrimaryConstructorParameters: false);
        var argument = CreateImportAwareArgument(Sense.Any);
        var expression = (Expression)walker.Visit(operation, argument)!;
        MergeImports(argument);
        return MaterializeExpression(expression, argument);
    }

    private Expression BuildFieldAccess(IFieldSymbol field)
    {
        var fieldName = GetMemberFieldDeclaredName(field);
        return new MemberExpression(
            new ThisExpression(),
            ShouldBePrivate(field.DeclaredAccessibility) && !Util.RequiresProtectedFieldStorage(field)
                ? CreatePrivateStorageKey(field, fieldName)
                : new Identifier(fieldName),
            computed: false,
            optional: false);
    }

    private IInvocationOperation? GetPrimaryConstructorBaseInvocation(
        ClassDeclarationSyntax declaration,
        INamedTypeSymbol? baseType)
    {
        var baseTypeSyntax = declaration.BaseList?.Types
            .OfType<PrimaryConstructorBaseTypeSyntax>()
            .SingleOrDefault();
        if (baseTypeSyntax is null)
            return null;

        if (baseType is null)
            throw new NotSupportedException($"Jazor member class does not support primary constructor base initializer on {declaration.Identifier.ValueText}.");

        return (IInvocationOperation)GetSemanticModel(baseTypeSyntax).GetOperation(baseTypeSyntax)!;
    }

    private IEnumerable<Statement> BuildConstructorDispatcherParameterBindings(
        MemberConstructorLowering lowering,
        Identifier argsIdentifier,
        int firstIndex)
    {
        if (lowering.Symbol.Parameters.Length == 0)
            yield break;

        var argsLength = new MemberExpression(argsIdentifier, new Identifier("length"), computed: false, optional: false);
        var declarators = new List<VariableDeclarator>(lowering.Symbol.Parameters.Length);
        for (var index = 0; index < lowering.Symbol.Parameters.Length; index++)
        {
            var parameter = lowering.Symbol.Parameters[index];
            var argumentIndex = index + firstIndex;
            Expression suppliedValue = new MemberExpression(
                argsIdentifier,
                new NumericLiteral(argumentIndex, argumentIndex.ToString(CultureInfo.InvariantCulture)),
                computed: true,
                optional: false);
            Expression value = parameter.HasExplicitDefaultValue
                ? new ConditionalExpression(
                    new NonLogicalBinaryExpression(
                        Operator.GreaterThan,
                        argsLength,
                        new NumericLiteral(argumentIndex, argumentIndex.ToString(CultureInfo.InvariantCulture))),
                    suppliedValue,
                    CreateParameterDefaultValue(parameter))
                : suppliedValue;
            declarators.Add(new VariableDeclarator(new Identifier(parameter.Name), value));
        }

        yield return new VariableDeclaration(VariableDeclarationKind.Let, NodeList.From(declarators));
    }

    private static string GetMemberConstructorHelperName(IMethodSymbol symbol)
        => Util.GetMemberConstructorHelperName(symbol);

    private static string GetMemberFieldDeclaredName(IFieldSymbol symbol)
    {
        if (symbol.AssociatedSymbol is IPropertySymbol property && symbol.IsImplicitlyDeclared)
            return Format.HashName(property.OriginalDefinition.ToDisplayString(Format.NameFormat));

        return Util.GetRuntimeClassFieldName(symbol);
    }

    private static IFieldSymbol? GetMemberBackingFieldSymbol(IPropertySymbol property)
        => property.ContainingType
            .GetMembers($"<{property.Name}>k__BackingField")
            .OfType<IFieldSymbol>()
            .FirstOrDefault();

    private Expression CreatePrivateStorageKey(IFieldSymbol? field, string fieldName)
    {
        if (_options.RuntimeClassPrivateStorage != RuntimeClassPrivateStorage.ProxySafeMangledProperties)
            return new PrivateIdentifier(fieldName);

        var storageName = field is null
            ? RuntimeClassPrivateStorageNames.GetSyntheticStorageName(
                _options.RuntimeClassPrivateStorage,
                fieldName)
            : RuntimeClassPrivateStorageNames.GetFieldStorageName(
                _options.RuntimeClassPrivateStorage,
                field,
                fieldName);
        return new Identifier(storageName);
    }

    private Expression CreateSyntheticPrivateStorageKey(string fieldName)
        => _options.RuntimeClassPrivateStorage == RuntimeClassPrivateStorage.ProxySafeMangledProperties
            ? new Identifier(RuntimeClassPrivateStorageNames.GetSyntheticStorageName(
                _options.RuntimeClassPrivateStorage,
                fieldName))
            : new PrivateIdentifier(fieldName);

    private IEnumerable<Statement> ConvertModuleClass(
        INamedTypeSymbol symbol,
        INamedTypeSymbol? baseType,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var declaration = ConvertMemberClass(symbol, baseType, cancellationToken);

        if (symbol.IsStatic || _moduleNamePlan.FlattenedNestedTypes.Contains(symbol.OriginalDefinition, SymbolEqualityComparer.Default) ||
            _moduleNamePlan.SourceTypes.Contains(symbol.OriginalDefinition, SymbolEqualityComparer.Default) ||
            ReadonlySourceStruct.CanLower(symbol) ||
            ShouldBePrivate(symbol.DeclaredAccessibility) || !ShouldExportModuleMember(symbol))
        {
            yield return declaration;
            yield break;
        }

        var localName = GetModuleDeclaredName(symbol);
        var exportName = Util.GetConfigOrSymbolName(symbol);
        if (string.Equals(localName, exportName, System.StringComparison.Ordinal))
        {
            yield return new ExportNamedDeclaration(
                declaration,
                NodeList.From<ExportSpecifier>([]),
                null,
                NodeList.From<ImportAttribute>([]));
            yield break;
        }

        yield return declaration;
        yield return CreateNamedExport(localName, exportName);
    }

    private static SymbolTransformationException RejectStaticConstructor(IMethodSymbol constructor, string classKind)
        => new(constructor.Kind,
            $"Jazor {classKind} class does not support static constructor {constructor.Name} with this type or member shape.",
            constructor.Locations.FirstOrDefault() ?? Location.None);

    private INamedTypeSymbol? GetSupportedMemberBaseType(INamedTypeSymbol symbol)
        => GetSupportedBaseType(symbol, "member");

    private INamedTypeSymbol? GetSupportedRuntimeClassBaseType(INamedTypeSymbol symbol)
        => GetSupportedBaseType(symbol, "runtime");

    private INamedTypeSymbol? GetSupportedBaseType(INamedTypeSymbol symbol, string classKind)
    {
        if (ReadonlySourceStruct.CanLower(symbol) ||
            symbol.BaseType is not { SpecialType: not SpecialType.System_Object } baseType)
            return null;

        var walker = CreateSemanticWalker(CancellationToken.None);
        if (ModuleDeclaredNames.ContainsKey(baseType.OriginalDefinition) ||
            walker.HasGeneratedBaseBinding(baseType) || walker.HasHostBaseBinding(baseType))
            return baseType;

        throw new SymbolTransformationException(symbol.Kind,
            $"Jazor {classKind} class does not support inheritance {symbol.Name} : {baseType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}.",
            FindAuthoredBaseType(symbol, baseType)?.Type.GetLocation() ?? symbol.Locations.FirstOrDefault() ?? Location.None);
    }

    private BaseTypeSyntax? FindAuthoredBaseType(INamedTypeSymbol symbol, INamedTypeSymbol baseType)
        => symbol.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax())
            .OfType<TypeDeclarationSyntax>()
            .SelectMany(declaration => declaration.BaseList?.Types ?? default)
            .FirstOrDefault(declaration => SymbolEqualityComparer.Default.Equals(
                GetSemanticModel(declaration).GetTypeInfo(declaration.Type).Type, baseType));

    private void AppendDerivedConstructorInitialization(List<Statement> statements, INamedTypeSymbol type,
        ImmutableArray<InstanceConstructorInitializer> initializers, List<Statement> baseCall,
        CancellationToken cancellationToken)
    {
        var values = new List<(IFieldSymbol Field, Identifier Value)>(initializers.Length);
        for (var index = 0; index < initializers.Length; index++)
        {
            var initializer = initializers[index];
            var value = new Identifier("$fieldInitializer" + index.ToString(CultureInfo.InvariantCulture));
            var expression = ConvertInstanceConstructorInitializerExpression(initializer.Syntax, null, type, cancellationToken);
            statements.Add(new VariableDeclaration(VariableDeclarationKind.Const,
                NodeList.From(new VariableDeclarator(value, expression))));
            values.Add((initializer.Field, value));
        }

        // CLR evaluates these expressions before base arguments. JS permits that work
        // before super(), while its derived storage can only be assigned afterwards.
        statements.AddRange(baseCall);
        foreach (var (field, value) in values)
            statements.Add(new NonSpecialExpressionStatement(new AssignmentExpression(Operator.Assignment,
                BuildFieldAccess(field), value)));
    }

    private MethodDefinition CreateImplicitBaseConstructor(INamedTypeSymbol derivedType,
        ImmutableArray<InstanceConstructorInitializer> initializers, CancellationToken cancellationToken)
    {
        var statements = new List<Statement>();
        AppendDerivedConstructorInitialization(statements, derivedType, initializers,
            CreateSuperConstructorStatements(null, derivedType, cancellationToken), cancellationToken);
        var body = new FunctionBody(strict: true, body: NodeList.From(statements));
        if (GetExplicitStaticConstructor(derivedType) is not null)
            body = PrependStaticInitialization(body, derivedType);

        return new MethodDefinition(
            PropertyKind.Method,
            key: new Identifier("constructor"),
            value: new FunctionExpression(
                id: null,
                parameters: NodeList.Empty<Node>(),
                body: body,
                generator: false,
                async: false),
            computed: false,
            isStatic: false,
            decorators: NodeList.Empty<Decorator>());
    }

    private List<Statement> CreateSuperConstructorStatements(
        IInvocationOperation? baseInvocation,
        INamedTypeSymbol derivedType,
        CancellationToken cancellationToken,
        SemanticWalkerHost? host = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var context = CreateImportAwareArgument(Sense.Any);
        var walker = CreateSemanticWalker(cancellationToken, host);
        var baseType = derivedType.BaseType!;
        var isHostBase = !ModuleDeclaredNames.ContainsKey(baseType.OriginalDefinition) && walker.HasHostBaseBinding(baseType);
        var constructor = baseInvocation?.TargetMethod;
        if (isHostBase)
        {
            constructor ??= ResolveImplicitBaseConstructor(derivedType);
            if (constructor.Parameters.Any(static parameter => parameter.RefKind != RefKind.None) ||
                Util.GetECMAScriptModuleImportPath(constructor) is not null)
            {
                throw new SymbolTransformationException(constructor.Kind,
                    $"Host base constructor '{constructor}' requires a protocol other than direct super() arguments.",
                    baseInvocation is { IsImplicit: false } ? baseInvocation.Syntax.GetLocation() :
                        FindAuthoredBaseType(derivedType, baseType)?.Type.GetLocation() ?? derivedType.Locations[0]);
            }
        }

        // Primary constructor parameters still live in the parameter list here.
        // Reading a captured field would access 'this' before super().
        var arguments = baseInvocation is null
            ? new List<Expression>()
            : walker.LowerConstructorInitializerArguments(baseInvocation, context);
        MergeImports(context);
        // A native host constructor receives its own arguments directly. Selectors
        // belong only to Jazor-generated overload dispatchers.
        // Library projection can retain only one overload. Match the constructor
        // emitted for the selected members so super() uses the same protocol.
        var usesSelector = !isHostBase && baseType.InstanceConstructors.Count(candidate =>
            !candidate.IsImplicitlyDeclared && (_options.RuntimeMemberFilter?.Invoke(candidate) ?? true)) > 1;
        if (baseInvocation is null && (constructor is not null || usesSelector || baseType.InstanceConstructors.Any(
                static candidate => candidate.Parameters.Any(static parameter => parameter.IsParams))))
        {
            constructor ??= ResolveImplicitBaseConstructor(derivedType);
            if (constructor.Parameters.LastOrDefault() is { IsParams: true, Type: IArrayTypeSymbol } variadicParameter)
            {
                // Synthesized super() lacks the Roslyn argument nodes carrying an empty
                // expanded array and any optional arguments preceding the params slot.
                foreach (var optionalParameter in constructor.Parameters.Take(variadicParameter.Ordinal))
                    arguments.Add(CreateParameterDefaultValue(optionalParameter));
                arguments.Add(new ArrayExpression(NodeList.Empty<Expression?>()));
            }
        }

        if (usesSelector)
            arguments.Insert(0, JavaScriptAstFactory.CreateStringLiteral(GetMemberConstructorHelperName(constructor!)));

        var statements = MaterializeTemporaryDeclarationPrefix(context);
        var super = new CallExpression(new Super(), NodeList.From(arguments), optional: false);
        if (baseInvocation is { IsImplicit: false })
            SemanticWalker.WithOriginIfMissing(super, baseInvocation);
        statements.Add(new NonSpecialExpressionStatement(super));
        return statements;
    }

    private IMethodSymbol ResolveImplicitBaseConstructor(INamedTypeSymbol derivedType)
    {
        // A synthesized constructor has no source invocation. Its implicit base() can
        // select an optional overload even when the base has a private parameterless one.
        var accessible = derivedType.BaseType!.InstanceConstructors
            .Where(ctor => _classModel.Compilation.IsSymbolAccessibleWithin(ctor, derivedType))
            .ToArray();
        return accessible.FirstOrDefault(static ctor => ctor.Parameters.Length == 0) ??
            accessible.SingleOrDefault(static ctor => ctor.Parameters.All(static parameter => parameter.HasExplicitDefaultValue)) ??
            accessible.SingleOrDefault(static ctor => ctor.Parameters.LastOrDefault() is { IsParams: true, Type: IArrayTypeSymbol } &&
                ctor.Parameters.Take(ctor.Parameters.Length - 1).All(static parameter => parameter.HasExplicitDefaultValue)) ??
            throw new NotSupportedException($"No supported base constructor for the implicit base() call on {derivedType.Name}.");
    }

    private Expression ConvertParameter(IParameterSymbol parameter, Identifier? identifier = null)
    {
        identifier ??= new Identifier(parameter.Name);
        if (parameter.HasExplicitDefaultValue)
        {
            var right = CreateParameterDefaultValue(parameter);
            return new AssignmentExpression("=", identifier, right);
        }

        return identifier;
    }

    private Expression CreateParameterDefaultValue(IParameterSymbol parameter)
    {
        // AstConverter only emits source-declared member methods. A parameter with an explicit
        // default therefore owns exactly one ParameterSyntax carrying the authored expression.
        var syntax = (ParameterSyntax)parameter.DeclaringSyntaxReferences.Single().GetSyntax();
        return CreateEqualsValueClauseSyntaxLiteral(syntax.Default!);
    }

    private static Expression CreateEqualsValueClauseSyntaxLiteral(SpecialType type, object? value)
    {
        _ = type;
        if (value is null)
        {
            // Optional parameters and const reference fields can carry a null constant
            // without a useful SpecialType discriminator, so null must lower directly.
            return new NullLiteral("null");
        }

        return CreateLiteralExpression(value);
    }

    private Expression CreateEqualsValueClauseSyntaxLiteral(EqualsValueClauseSyntax syntax, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var value = syntax.Value;

        return ConvertExpressionSyntax(value, cancellationToken);
    }

    private Expression ConvertExpressionSyntax(ExpressionSyntax value, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (value is LiteralExpressionSyntax lit &&
            !lit.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.DefaultLiteralExpression))
            return CreateLiteralExpression(lit.Token.Value);

        // The null-forgiving postfix is an authoring-time nullable annotation. Roslyn may not
        // expose an IOperation for the wrapper syntax, so lower its operand directly instead.
        if (value is PostfixUnaryExpressionSyntax suppressNullableWarning &&
            suppressNullableWarning.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.SuppressNullableWarningExpression))
            return ConvertExpressionSyntax(suppressNullableWarning.Operand, cancellationToken);

        // This helper receives successful C# expression syntax only. Apart from the two syntax
        // forms handled above, Roslyn always supplies an expression operation for that input.
        var operation = GetSemanticModel(value).GetOperation(value)!;
        var walker = CreateSemanticWalker(cancellationToken);
        var argument = CreateImportAwareArgument(Sense.Any);
        var expr = (Expression)walker.Visit(operation, argument)!;
        MergeImports(argument);
        return MaterializeExpression(expr, argument);
    }

    private static FunctionBody MaterializeFunctionBody(Node visited, SenseArgument argument, bool returnsVoid)
    {
        if (visited is FunctionBody body)
            // VisitBlock(Sense.FunctionBody) materializes the scope-owned temp prefix before
            // constructing FunctionBody. Expression-bodied members take the branch below.
            return body;

        var bodyStatements = MaterializeTemporaryDeclarationPrefix(argument);
        switch (visited)
        {
            case NestedBlockStatement block:
                bodyStatements.AddRange(block.Body);
                break;

            case Statement statement:
                bodyStatements.Add(statement);
                break;

            case Expression expression:
                bodyStatements.Add(returnsVoid
                    ? new NonSpecialExpressionStatement(expression)
                    : new ReturnStatement(expression));
                break;

            default:
                throw new InvalidOperationException($"Unsupported member body node: {visited.Type}.");
        }

        return new FunctionBody(NodeList.From(bodyStatements), true);
    }

    private static Expression MaterializeExpression(Expression expression, SenseArgument argument)
    {
        var statements = MaterializeTemporaryDeclarationPrefix(argument);
        if (statements.Count == 0)
            return expression;

        statements.Add(new ReturnStatement(expression));
        var functionBody = new FunctionBody(NodeList.From(statements), strict: true);
        var arrowFunction = new ArrowFunctionExpression(
            NodeList.From<Node>(),
            functionBody,
            expression: false,
            async: false);
        return new CallExpression(arrowFunction, NodeList.From<Expression>(), optional: false);
    }

    private static List<Statement> MaterializeTemporaryDeclarationPrefix(SenseArgument argument)
    {
        var statements = new List<Statement>();
        if (!argument.HasVarDeclarator)
            return statements;

        var declarators = argument.FlushVarDeclarator();
        if (declarators.Count > 0)
            statements.Add(new VariableDeclaration(VariableDeclarationKind.Let, declarators));

        return statements;
    }

    private static Expression CreateLiteralExpression(object? value)
    {
        return value switch
        {
            null => new NullLiteral("null"),
            bool b => new BooleanLiteral(b, b.ToString().ToLowerInvariant()),
            char c => JavaScriptAstFactory.CreateStringLiteral(c.ToString()),
            string s => JavaScriptAstFactory.CreateStringLiteral(s),
            sbyte sb => JavaScriptAstFactory.CreateNumericExpression(sb, sb.ToString(CultureInfo.InvariantCulture)),
            byte b => JavaScriptAstFactory.CreateNumericExpression(b, b.ToString(CultureInfo.InvariantCulture)),
            short s => JavaScriptAstFactory.CreateNumericExpression(s, s.ToString(CultureInfo.InvariantCulture)),
            ushort us => JavaScriptAstFactory.CreateNumericExpression(us, us.ToString(CultureInfo.InvariantCulture)),
            int i => JavaScriptAstFactory.CreateNumericExpression(i, i.ToString(CultureInfo.InvariantCulture)),
            uint ui => JavaScriptAstFactory.CreateNumericExpression(ui, ui.ToString(CultureInfo.InvariantCulture)),
            long l => JavaScriptAstFactory.CreateBigIntExpression(new BigInteger(l), $"{l.ToString(CultureInfo.InvariantCulture)}n"),
            ulong ul => JavaScriptAstFactory.CreateBigIntExpression(new BigInteger(ul), $"{ul.ToString(CultureInfo.InvariantCulture)}n"),
            double d => JavaScriptAstFactory.CreateNumericExpression(d, d.ToString("R", CultureInfo.InvariantCulture)),
            float f => JavaScriptAstFactory.CreateNumericExpression(f, f.ToString("R", CultureInfo.InvariantCulture)),
            decimal dec => JavaScriptAstFactory.CreateNumericExpression(System.Convert.ToDouble(dec), dec.ToString(CultureInfo.InvariantCulture)),
            _ => throw new NotSupportedException($"Unsupported literal type: {value.GetType()}")
        };
    }

    private sealed record ModuleNamePlan(
        HashSet<string> LocalNames,
        Dictionary<ISymbol, string> DeclaredNames,
        HashSet<string> ReservedImportNames,
        ImmutableArray<INamedTypeSymbol> SourceTypes,
        ImmutableArray<INamedTypeSymbol> FlattenedNestedTypes);

    private IEnumerable<ISymbol> EnumerateModuleMembersForConversion()
        => EnumerateModuleMembers(_classSymbol, _modulePolicy);

    private static IEnumerable<ISymbol> EnumerateModuleMembers(
        INamedTypeSymbol classSymbol,
        AstConverterModulePolicy modulePolicy)
        => modulePolicy
            .EnumerateModuleTypes(classSymbol)
            .SelectMany(EnumerateExtensionAwareMembers)
            .SelectMany(static member => member is INamedTypeSymbol { IsRecord: true } record
                ? new[] { member }.Concat(record.GetMembers().Where(IsRecordModuleHelper))
                : new[] { member });

    private static IEnumerable<ISymbol> EnumerateExtensionAwareMembers(INamedTypeSymbol type)
    {
        // Roslyn exposes both authored members and synthesized static implementations.
        // Use the authored symbols for body/source ownership and make each helper once.
        var members = type.GetMembers();
        var implementations = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var block in members.OfType<INamedTypeSymbol>().Where(static member => member.IsExtension))
            foreach (var method in SourceExtensionMember.GetMethods(block))
                if (method.AssociatedExtensionImplementation is { } implementation)
                    implementations.Add(implementation);

        foreach (var member in members)
        {
            if (member is INamedTypeSymbol { IsExtension: true } block)
            {
                foreach (var method in SourceExtensionMember.GetMethods(block))
                    yield return method;
            }
            else if (!implementations.Contains(member))
                yield return member;
        }
    }

    private static ModuleNamePlan BuildModuleNamePlan(
        INamedTypeSymbol classSymbol,
        SemanticModel classModel,
        Func<ISymbol, bool>? includeMember,
        AstConverterModulePolicy modulePolicy,
        AstConverterProfile profile,
        Func<ISymbol, bool>? sourceDependencyFilter,
        IReadOnlyDictionary<ISymbol, string>? declaredNameOverrides)
    {
        var localNames = BuildModuleLocalNames(classSymbol, modulePolicy);
        var declaredNames = BuildModuleDeclaredNames(classSymbol, localNames, includeMember, modulePolicy, profile);
        var reservedImportNames = BuildReservedImportNames(classSymbol, declaredNames, localNames, includeMember, modulePolicy);
        var moduleTypes = modulePolicy.EnumerateModuleTypes(classSymbol).ToArray();
        var sourceTypes = SourceTypeClosure.Collect(classModel.Compilation, moduleTypes, sourceDependencyFilter ?? includeMember,
                includeDependency: modulePolicy.ShouldIncludeSourceDependency, rootModel: classModel)
            .Where(type => !moduleTypes.Any(root => IsWithin(type, root)))
            .ToImmutableArray();
        SourceTypeClosure.ValidateModuleOwnership(classModel.Compilation, classSymbol, sourceTypes);
        var usedNames = new HashSet<string>(declaredNames.Values, StringComparer.Ordinal);
        if (declaredNameOverrides is not null)
            usedNames.UnionWith(declaredNameOverrides.Values);
        var flattenedNestedTypes = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
        if (ReferenceEquals(modulePolicy, AstConverterModulePolicy.Default))
        {
            foreach (var type in EnumerateModuleMembers(classSymbol, modulePolicy).OfType<INamedTypeSymbol>())
            {
                if (IsRuntimeMemberClass(type) && (includeMember?.Invoke(type) ?? true))
                    AddNestedTypes(type);
            }
        }

        void AddNestedTypes(INamedTypeSymbol parent)
        {
            foreach (var nested in parent.GetTypeMembers())
            {
                if (!IsRuntimeMemberClass(nested) || !(includeMember?.Invoke(nested) ?? true))
                    continue;

                var name = ChooseModuleDeclaredName(nested, usedNames, localNames, modulePolicy, profile);
                declaredNames.Add(nested.OriginalDefinition, name);
                reservedImportNames.Add(name);
                AddNestedTypes(nested);
                flattenedNestedTypes.Add(nested.OriginalDefinition);
            }
        }

        foreach (var type in sourceTypes.Where(IsRuntimeMemberClass))
        {
            var name = ChooseModuleDeclaredName(type, usedNames, localNames, modulePolicy, profile);
            declaredNames[type] = name;
            reservedImportNames.Add(name);
        }
        // Erased source contracts own no JavaScript declaration, but member dispatch still
        // needs their source ownership instead of requiring an ambient host marker.
        foreach (var type in sourceTypes.Where(static type => type.TypeKind is TypeKind.Interface or TypeKind.Delegate or TypeKind.Enum))
            declaredNames[type] = Util.GetConfigOrSymbolName(type);
        return new ModuleNamePlan(localNames, declaredNames, reservedImportNames, sourceTypes, flattenedNestedTypes.ToImmutable());

        static bool IsWithin(INamedTypeSymbol type, INamedTypeSymbol root)
        {
            for (var current = type; current is not null; current = current.ContainingType)
                if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, root.OriginalDefinition))
                    return true;
            return false;
        }
    }

    private string GetModuleDeclaredName(ISymbol symbol)
        => ModuleDeclaredNames.TryGetValue(symbol.OriginalDefinition, out var name)
            ? name
            : GetPreferredModuleDeclaredName(symbol, _modulePolicy, _options.Profile);

    private string GetModuleNamedExportName(ISymbol symbol)
    {
        if (_options.Profile == AstConverterProfile.ClrRuntime &&
            TryGetClrImportRuntimeName(symbol, out var runtimeName))
        {
            return runtimeName;
        }

        return Util.GetConfigOrSymbolName(symbol);
    }

    private void ValidateModuleExportPolicy()
    {
        var exportedNames = new Dictionary<string, ISymbol>(System.StringComparer.Ordinal);
        foreach (var member in EnumerateModuleMembersForConversion())
        {
            if (!ShouldIncludeModuleMember(member))
                continue;

            switch (member)
            {
                case IFieldSymbol field:
                    ValidateModuleExportPolicy(field, exportedNames);
                    break;
                case IMethodSymbol method when ShouldReserveModuleMethodName(method):
                    ValidateModuleExportPolicy(method, exportedNames);
                    break;
                case INamedTypeSymbol { TypeKind: TypeKind.Class } type when IsRuntimeMemberClass(type) && !type.IsStatic:
                    ValidateModuleExportPolicy(type, exportedNames);
                    break;
            }
        }
    }

    private void ValidateModuleExportPolicy(
        ISymbol symbol,
        Dictionary<string, ISymbol> exportedNames)
    {
        if (symbol is IMethodSymbol { ContainingType.IsExtension: true } ||
            ShouldBePrivate(symbol.DeclaredAccessibility) || !ShouldExportModuleMember(symbol))
            return;

        var exportName = GetModuleNamedExportName(symbol);
        if (string.Equals(exportName, "default", System.StringComparison.Ordinal))
        {
            throw new NotSupportedException(
                $"Jazor module export does not support default export. Member '{symbol.ToDisplayString(Format.NameFormat)}' resolves to export name 'default'. Use a named export instead.");
        }

        if (exportedNames.TryGetValue(exportName, out var existingSymbol))
        {
            throw new NotSupportedException(
                $"Jazor module export does not support duplicate named export '{exportName}'. " +
                $"Members '{existingSymbol.ToDisplayString(Format.NameFormat)}' and " +
                $"'{symbol.ToDisplayString(Format.NameFormat)}' resolve to the same export name. " +
                "Use unique named exports instead.");
        }

        exportedNames.Add(exportName, symbol);
    }

    private static HashSet<string> BuildModuleLocalNames(
        INamedTypeSymbol classSymbol,
        AstConverterModulePolicy modulePolicy)
    {
        var names = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var type in modulePolicy.EnumerateModuleTypes(classSymbol))
        foreach (var syntaxRef in type.DeclaringSyntaxReferences)
        {
            if (syntaxRef.GetSyntax() is not TypeDeclarationSyntax classSyntax)
                continue;

            var collector = new DeclaredNameCollector();
            collector.Visit(classSyntax);
            names.UnionWith(collector.Names);
        }

        return names;
    }

    private static Dictionary<ISymbol, string> BuildModuleDeclaredNames(
        INamedTypeSymbol classSymbol,
        HashSet<string> localNames,
        Func<ISymbol, bool>? includeMember,
        AstConverterModulePolicy modulePolicy,
        AstConverterProfile profile)
    {
        var declaredNames = new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default);
        var usedDeclaredNames = new HashSet<string>(System.StringComparer.Ordinal);

        foreach (var eventSymbol in EnumerateModuleMembers(classSymbol, modulePolicy).OfType<IEventSymbol>())
        {
            if (includeMember?.Invoke(eventSymbol) == false)
                continue;
            usedDeclaredNames.Add(EventLowering.GetAddMethodName(eventSymbol));
            usedDeclaredNames.Add(EventLowering.GetRemoveMethodName(eventSymbol));
            if (EventLowering.HasFieldLikeStorage(eventSymbol))
            {
                usedDeclaredNames.Add(EventLowering.GetStorageName(eventSymbol));
                usedDeclaredNames.Add(EventLowering.GetSnapshotMethodName(eventSymbol));
            }
        }

        foreach (var member in EnumerateModuleMembers(classSymbol, modulePolicy))
        {
            if (includeMember is not null && !includeMember(member))
                continue;

            switch (member)
            {
                case IFieldSymbol field:
                    declaredNames[field.OriginalDefinition] = ChooseModuleDeclaredName(field, usedDeclaredNames, localNames, modulePolicy, profile);
                    break;
                case IMethodSymbol method when ShouldReserveModuleMethodName(method):
                    declaredNames[method.OriginalDefinition] = ChooseModuleDeclaredName(method, usedDeclaredNames, localNames, modulePolicy, profile);
                    break;
                case INamedTypeSymbol type when IsRuntimeMemberClass(type):
                    declaredNames[type.OriginalDefinition] = ChooseModuleDeclaredName(type, usedDeclaredNames, localNames, modulePolicy, profile);
                    break;
            }
        }

        return declaredNames;
    }

    private static string ChooseModuleDeclaredName(
        ISymbol symbol,
        HashSet<string> usedDeclaredNames,
        HashSet<string> localNames,
        AstConverterModulePolicy modulePolicy,
        AstConverterProfile profile)
    {
        var preferredName = GetPreferredModuleDeclaredName(symbol, modulePolicy, profile);
        if (JavaScriptAstFactory.IsJavaScriptBindingIdentifier(preferredName) &&
            !localNames.Contains(preferredName) &&
            usedDeclaredNames.Add(preferredName))
        {
            return preferredName;
        }

        var sourceName = GetSourceDeclaredNameCandidate(symbol);
        if (JavaScriptAstFactory.IsJavaScriptBindingIdentifier(sourceName) &&
            !localNames.Contains(sourceName!) &&
            usedDeclaredNames.Add(sourceName!))
        {
            return sourceName!;
        }

        var displayString = symbol.OriginalDefinition.ToDisplayString(Format.NameFormat);
        var alias = $"m${Format.HashName(displayString).TrimStart('_')}";
        var suffix = 0;
        while (localNames.Contains(alias) || !usedDeclaredNames.Add(alias))
        {
            suffix++;
            alias = $"m${Format.HashName(displayString).TrimStart('_')}${suffix}";
        }

        return alias;
    }

    private static string GetPreferredModuleDeclaredName(
        ISymbol symbol,
        AstConverterModulePolicy modulePolicy,
        AstConverterProfile profile)
    {
        if (profile == AstConverterProfile.ClrRuntime &&
            TryGetClrImportRuntimeName(symbol, out var runtimeName))
        {
            return runtimeName;
        }

        return modulePolicy.GetPreferredModuleDeclaredName(symbol) ?? symbol switch
        {
            IFieldSymbol field => GetPreferredModuleFieldDeclaredName(field),
            IMethodSymbol { ContainingType.IsExtension: true } extensionMethod => SourceExtensionMember.GetHelperName(extensionMethod),
            IMethodSymbol method => Util.GetConfigOrSymbolName(method),
            INamedTypeSymbol type => Util.GetConfigOrSymbolName(type),
            _ => Util.GetConfigOrSymbolName(symbol)
        };
    }

    private static string? GetSourceDeclaredNameCandidate(ISymbol symbol)
        => symbol switch
        {
            IFieldSymbol field when field.IsImplicitlyDeclared => null,
            IFieldSymbol field => field.Name,
            IMethodSymbol method when method.AssociatedSymbol is IPropertySymbol property => property.Name,
            IMethodSymbol method => method.Name,
            INamedTypeSymbol type => type.Name,
            _ => symbol.Name
        };

    /// <summary>
    /// 收集模块级保留名。
    /// 这不是逐词法作用域的精确遮蔽分析，而是为导入绑定提供一个稳定的保守上界：
    /// 只要名字在模块成员或任意局部声明里出现过，就视为该名字可能与导入冲突。
    /// 这样会放大一部分本可直接使用原名的场景，但能避免漏判导致的错误绑定。
    /// </summary>
    private static HashSet<string> BuildReservedImportNames(
        INamedTypeSymbol classSymbol,
        IReadOnlyDictionary<ISymbol, string> declaredNames,
        HashSet<string> localNames,
        Func<ISymbol, bool>? includeMember,
        AstConverterModulePolicy modulePolicy)
    {
        var names = new HashSet<string>(System.StringComparer.Ordinal);

        foreach (var member in EnumerateModuleMembers(classSymbol, modulePolicy))
        {
            if (includeMember is not null && !includeMember(member))
                continue;

            switch (member)
            {
                case IEventSymbol eventSymbol:
                    names.Add(EventLowering.GetAddMethodName(eventSymbol));
                    names.Add(EventLowering.GetRemoveMethodName(eventSymbol));
                    if (EventLowering.HasFieldLikeStorage(eventSymbol))
                    {
                        names.Add(EventLowering.GetStorageName(eventSymbol));
                        names.Add(EventLowering.GetSnapshotMethodName(eventSymbol));
                    }
                    break;
                case IFieldSymbol field when declaredNames.TryGetValue(field.OriginalDefinition, out var fieldName):
                    names.Add(fieldName);
                    break;
                case IMethodSymbol method when ShouldReserveModuleMethodName(method) &&
                                               declaredNames.TryGetValue(method.OriginalDefinition, out var methodName):
                    names.Add(methodName);
                    break;
                case INamedTypeSymbol type when IsRuntimeMemberClass(type) &&
                                               declaredNames.TryGetValue(type.OriginalDefinition, out var typeName):
                    names.Add(typeName);
                    break;
            }
        }

        foreach (var localName in localNames)
            names.Add(localName);

        return names;
    }

    private static bool ShouldReserveModuleMethodName(IMethodSymbol method)
    {
        if (method.MethodKind == MethodKind.SharedConstructor && method.IsImplicitlyDeclared)
            return false;

        if (Util.IsBodylessInitAccessor(method))
            return false;

        return method.MethodKind is MethodKind.Ordinary or MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.SharedConstructor;
    }

    private static SymbolTransformationException CreateUnsupportedStructDeclarationException(INamedTypeSymbol type)
    {
        // Source structs need independent copies. A ref struct additionally needs
        // addressable storage for by-reference fields and method boundaries.
        var name = type.ToDisplayString(Format.NameFormat);
        var message = type.IsRefLikeType
            ? $"Ref struct '{name}' requires value copies and a by-reference storage-location protocol."
            : $"Struct '{name}' requires value copies and zero initialization at storage boundaries.";

        return new SymbolTransformationException(type.Kind, message,
            type.Locations.FirstOrDefault(location => location.IsInSource) ?? Location.None);
    }

    private static bool IsRuntimeMemberClass(INamedTypeSymbol type)
        => type.TypeKind == TypeKind.Class && !type.IsRecord || ReadonlySourceStruct.CanLower(type);

    private bool IsAllowedTopLevelAccessibility(Accessibility accessibility)
        => accessibility == Accessibility.Public ||
           _options.Profile == AstConverterProfile.ClrRuntime && accessibility == Accessibility.Internal ||
           _modulePolicy.IsAdditionalTopLevelAccessibilityAllowed(accessibility);

    private bool ShouldIncludeModuleMember(ISymbol member)
    {
        // A policy can project ordinary source classes to collect their static API. Their
        // instance constructors belong to runtime-class lowering, never to a module artifact.
        if (member is IMethodSymbol { MethodKind: MethodKind.Constructor })
            return false;

        return _options.MemberFilter?.Invoke(member) ?? true;
    }

    private bool ShouldIncludeMemberClassMember(ISymbol member)
        => (_options.RuntimeMemberFilter?.Invoke(member) ?? true) && (member.ContainingType is { } containingType &&
           _moduleNamePlan.SourceTypes.Contains(containingType.OriginalDefinition, SymbolEqualityComparer.Default) ||
           (_options.MemberFilter?.Invoke(member) ?? true));

    private static void ValidateSourceCallable(IMethodSymbol symbol, bool hasHostImplementation = false)
    {
        if (symbol.MethodKind == MethodKind.Destructor)
        {
            var declaration = symbol.DeclaringSyntaxReferences.FirstOrDefault();
            throw new SymbolTransformationException(symbol.Kind,
                "CLR finalizers cannot be lowered to JavaScript. Use IDisposable with using or call an explicit lifecycle cleanup method.",
                declaration is null ? Location.None : Location.Create(declaration.SyntaxTree, declaration.Span));
        }

        if (symbol.ReturnsByRef || symbol.ReturnsByRefReadonly)
            throw new SyntaxNodeTransformationException(Microsoft.CodeAnalysis.CSharp.SyntaxKind.RefExpression,
                "Source ref returns require a storage-location protocol; a JavaScript value return cannot preserve the writable reference.", symbol.Locations[0]);
        if (!hasHostImplementation && !symbol.ExplicitInterfaceImplementations.IsEmpty && Util.GetExplicitDisposeSlot(symbol) is null)
            throw new SyntaxNodeTransformationException(Microsoft.CodeAnalysis.CSharp.SyntaxKind.MethodDeclaration,
                "Explicit interface methods require a bound runtime implementation slot. Provide a public implementation until this dispatch protocol is supported.", symbol.Locations[0]);
    }

    private static string GetPreferredModuleFieldDeclaredName(IFieldSymbol symbol)
    {
        if (symbol.AssociatedSymbol is IPropertySymbol && symbol.IsImplicitlyDeclared)
            return Format.HashName(symbol.AssociatedSymbol!.OriginalDefinition.ToDisplayString(Format.NameFormat));

        return Util.GetConfigOrSymbolName(symbol);
    }

    /// <summary>
    /// 仅用于构建模块级保留名集合。
    /// 这里收集的是“声明过哪些名字”，而不是“这些名字在何处可见”，
    /// 因此服务的是保守冲突判定，不承担精确词法作用域解析职责。
    /// </summary>
    private sealed class DeclaredNameCollector : CSharpSyntaxWalker
    {
        public HashSet<string> Names { get; } = new(System.StringComparer.Ordinal);

        public override void VisitParameter(ParameterSyntax node)
        {
            Add(node.Identifier);
            base.VisitParameter(node);
        }

        public override void VisitVariableDeclarator(VariableDeclaratorSyntax node)
        {
            if (node.Parent?.Parent is FieldDeclarationSyntax &&
                node.Parent.Parent.Parent is ClassDeclarationSyntax)
            {
                return;
            }

            Add(node.Identifier);
            base.VisitVariableDeclarator(node);
        }

        public override void VisitSingleVariableDesignation(SingleVariableDesignationSyntax node)
        {
            Add(node.Identifier);
            base.VisitSingleVariableDesignation(node);
        }

        public override void VisitForEachStatement(ForEachStatementSyntax node)
        {
            Add(node.Identifier);
            base.VisitForEachStatement(node);
        }

        public override void VisitCatchDeclaration(CatchDeclarationSyntax node)
        {
            Add(node.Identifier);
            base.VisitCatchDeclaration(node);
        }

        public override void VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
        {
            Add(node.Identifier);
            base.VisitLocalFunctionStatement(node);
        }

        public override void VisitFromClause(FromClauseSyntax node)
        {
            Add(node.Identifier);
            base.VisitFromClause(node);
        }

        public override void VisitJoinClause(JoinClauseSyntax node)
        {
            Add(node.Identifier);
            base.VisitJoinClause(node);
        }

        public override void VisitJoinIntoClause(JoinIntoClauseSyntax node)
        {
            Add(node.Identifier);
            base.VisitJoinIntoClause(node);
        }

        public override void VisitLetClause(LetClauseSyntax node)
        {
            Add(node.Identifier);
            base.VisitLetClause(node);
        }

        public override void VisitQueryContinuation(QueryContinuationSyntax node)
        {
            Add(node.Identifier);
            base.VisitQueryContinuation(node);
        }

        private void Add(SyntaxToken identifier)
        {
            if (!identifier.IsKind(SyntaxKind.None) && !string.IsNullOrWhiteSpace(identifier.ValueText))
                Names.Add(identifier.ValueText);
        }
    }

    private string GetSymbolName(ISymbol symbol)
    {
        if (symbol is IMethodSymbol { AssociatedSymbol: IPropertySymbol propertySymbol })
            return Util.GetConfigOrSymbolName(propertySymbol);

        return Util.GetConfigOrSymbolName(symbol);
    }

    /// <summary>
    /// 约定，C# 的Public 和 Internal 都是Public，其余都是private
    /// </summary>
    /// <param name="accessibility"></param>
    /// <returns></returns>
    private bool ShouldBePrivate(Accessibility accessibility)
        => accessibility != Accessibility.Public && accessibility != Accessibility.Internal;

    private static bool IsRecordModuleHelper(ISymbol symbol) =>
        StructuralRecordSupport.IsModuleLocalRecordStaticMember(symbol) ||
        StructuralRecordSupport.IsModuleLocalRecordInstanceHelper(symbol);

    private bool ShouldExportModuleMember(ISymbol symbol)
        => !IsRecordModuleHelper(symbol) &&
            _modulePolicy.ShouldExportModuleMember(_classSymbol, symbol);
}
