using Jazor.Npm;
using Jazor.Analyzer;
using Jazor.Compiler;
using Jolt.Syntax;
using Jolt.Npm;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using System.Collections.Immutable;

namespace Jolt.Compiler;

public static partial class JoltProjectCompiler
{
    public static IReadOnlyDictionary<string, string> ProjectAuthorDeclarations(IEnumerable<JoltSource> sources,
        JoltCompileOptions options, CancellationToken cancellationToken = default)
    {
        var declarations = new Dictionary<string, string>(StringComparer.Ordinal);
        Build(sources, options, cancellationToken, declarations);
        return declarations;
    }
    internal static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);
    internal static CSharpParseOptions ProjectParseOptions(JoltCompileOptions options) =>
        options.ProjectDefines.Count == 0 ? ParseOptions : ParseOptions.WithPreprocessorSymbols(options.ProjectDefines);
    private static readonly SyntaxTree Authoring = CSharpSyntaxTree.ParseText("""
        namespace JoltAuthoring;
        [System.AttributeUsage(System.AttributeTargets.Property)]
        internal sealed class ParameterAttribute : System.Attribute { }
        [System.AttributeUsage(System.AttributeTargets.Property)]
        internal sealed class EditorRequiredAttribute : System.Attribute { }
        [System.AttributeUsage(System.AttributeTargets.Method)]
        internal sealed class ExposeAttribute : System.Attribute { }
        [System.AttributeUsage(System.AttributeTargets.Method)]
        internal sealed class SetupAttribute : System.Attribute { }
        internal sealed class RenderedFragment { }
        internal delegate RenderedFragment RenderFragment();
        internal delegate RenderedFragment RenderFragment<in T>(T value);
        """, ParseOptions);

    internal static readonly Lazy<ImmutableArray<MetadataReference>> PlatformReferences = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        // These assemblies already belong to the running host. Map their metadata once
        // instead of copying entire PE images (including ReadyToRun code) into memory.
        .Select(path => (MetadataReference)AssemblyMetadata.CreateFromFile(path).GetReference(filePath: path)).ToImmutableArray());

    public static JoltAnalysis Analyze(IEnumerable<JoltSource> sources, JoltCompileOptions? options = null, CancellationToken cancellationToken = default)
        => Analyze(sources, options ?? new(), cancellationToken, diagnosticPaths: null);

    internal static JoltAnalysis Analyze(IEnumerable<JoltSource> sources, JoltCompileOptions options, CancellationToken cancellationToken,
        IReadOnlySet<string>? diagnosticPaths)
        => CreateAnalysis(Build(sources, options, cancellationToken, diagnosticPaths: diagnosticPaths), options);

    internal static IEnumerable<(JoltDocument Document, SemanticModel SemanticModel, IReadOnlyList<JoltProjectionSpan> Spans)>
        ProjectDocumentsForNpm(JoltProjectImports imports, JoltCompileOptions options,
            IReadOnlySet<string> aliasPaths, CancellationToken cancellationToken) =>
        Build(imports, options, cancellationToken, aliasPaths: aliasPaths).Documents.Select(document =>
            (document.Projection.Document, document.Model, (IReadOnlyList<JoltProjectionSpan>)document.Projection.Spans));

    private static JoltAnalysis CreateAnalysis(BuildResult analysis, JoltCompileOptions options,
        IReadOnlyList<JoltLocalComponent>? previousLocals = null, int changedIndex = -1)
    {
        // Incremental body edits preserve all other component declarations and their XML docs.
        var locals = analysis.Documents.Select((document, index) => previousLocals is not null && index != changedIndex
            ? previousLocals[index] : document.ToLocalComponent()).ToArray();
        return new JoltAnalysis(analysis.Documents.Select(document => document.ToProjectedDocument(locals, options)).ToArray(), analysis.Diagnostics)
        {
            LocalComponents = locals,
            NpmValueDefinitions = analysis.NpmValues?.Definitions ?? new Dictionary<ISymbol, NpmDefinition>(SymbolEqualityComparer.Default),
        };
    }

    public static JoltCompileResult Compile(IEnumerable<JoltSource> sources, JoltCompileOptions? options = null, CancellationToken cancellationToken = default)
        => CompileAsync(sources, options, cancellationToken).GetAwaiter().GetResult();

    public static Task<JoltCompileResult> CompileAsync(IEnumerable<JoltSource> sources, JoltCompileOptions? options = null, CancellationToken cancellationToken = default)
        => CompileAsync(sources, options ?? new(), cancellationToken, null);

    internal static async Task<JoltCompileResult> CompileAsync(IEnumerable<JoltSource> sources, JoltCompileOptions options,
        CancellationToken cancellationToken, Action<DevSnapshot>? remember)
    {
        var analysis = Build(sources, options, cancellationToken, capture: remember is not null);
        if (analysis.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            return new([], analysis.Diagnostics);

        var documents = analysis.Documents;
        var emitted = new (JoltModule? Module, Diagnostic? Error)[documents.Count];
        if (documents.Count < 16)
        {
            for (int i = 0; i < documents.Count; i++)
                emitted[i] = await LowerDocumentAsync(documents[i], options, analysis.NpmValues, cancellationToken, documents).ConfigureAwait(false);
        }
        else
        {
            // 大项目可以独立生成组件。限制同时存活的 AST 数量，并按输入顺序发布模块和诊断。
            var workers = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) };
            await Parallel.ForEachAsync(Enumerable.Range(0, documents.Count), workers, async (i, token) =>
                emitted[i] = await LowerDocumentAsync(documents[i], options, analysis.NpmValues, token, documents).ConfigureAwait(false)).ConfigureAwait(false);
        }

        analysis.Diagnostics.AddRange(emitted.Select(result => result.Error).OfType<Diagnostic>());
        if (analysis.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            return new([], analysis.Diagnostics);
        if (analysis.Snapshot is { } snapshot)
            remember?.Invoke(snapshot);
        return new(emitted.Select(result => result.Module!).ToArray(), analysis.Diagnostics) { RouterModule = analysis.RouterModule };
    }

    private static async Task<(JoltModule? Module, Diagnostic? Error)> LowerDocumentAsync(BoundDocument document, JoltCompileOptions options,
        NpmValueLowering? npmValues, CancellationToken cancellationToken, IReadOnlyList<BoundDocument>? documents = null,
        HashSet<SyntaxTree>? editorDependencies = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var projection = document.Projection;
        var state = document.Module.GetTypeMembers(projection.StateName).Single();
        var host = new VueLowering(projection, document.Contract, document.ReferenceTargets) { StateType = state, VueSourceRootRelative = options.VueSourceRootRelative };
        var optionsForModule = new AstConverterOptions(AstConverterProfile.Standard,
            MemberFilter: symbol => !symbol.Name.StartsWith(Projection.IntrinsicPrefix, StringComparison.Ordinal) &&
                !symbol.Name.StartsWith("__JoltScope", StringComparison.Ordinal),
            Host: npmValues is null ? host : new CompositeSemanticWalkerHost(host, npmValues),
            RuntimeClassPrivateStorage: RuntimeClassPrivateStorage.ProxySafeMangledProperties);
        try
        {
            var converter = new AstConverter(document.Module, document.Model, optionsForModule);
            if (editorDependencies is not null)
            {
                // Collect the whole dependency set even if the first declaration fails to bind.
                // An edit to another inlined body can change which error is reached first.
                var externalDeclarations = converter.SourceDependencies.SelectMany(type => type.DeclaringSyntaxReferences)
                    .Where(reference => reference.SyntaxTree != document.Model.SyntaxTree).GroupBy(reference => reference.SyntaxTree).ToArray();
                editorDependencies.UnionWith(externalDeclarations.Select(group => group.Key));
                foreach (var group in externalDeclarations)
                {
                    var model = document.Model.Compilation.GetSemanticModel(group.Key);
                    foreach (var declaration in group)
                    {
                        var error = model.GetDiagnostics(declaration.Span, cancellationToken)
                            .FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
                        if (error is not null)
                            return (null, SourceError(error.Location, error.GetMessage(), error.Id));
                    }
                }
            }
            var module = await converter.Convert(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("Jazor did not produce a component state module.");
            if (editorDependencies is not null)
                return (null, null);
            return (host.Emit(module, document.Module, Util.GetConfigOrSymbolName(state.GetMembers(Projection.Render).Single()),
                projection.ExposedMethods(state), document.SetupMethod, document.Model.Compilation, cancellationToken), null);
        }
        catch (OperationTransformationException error)
        {
            return (null, SourceError(error.SourceLocation, error.Message));
        }
        catch (SyntaxNodeTransformationException error)
        {
            return (null, SourceError(error.SourceLocation, error.Message));
        }
        catch (NotSupportedException error)
        {
            return (null, SourceError(Location.None, error.Message));
        }
        catch (SymbolTransformationException error)
        {
            return (null, SourceError(error.SourceLocation, error.Message));
        }

        Diagnostic SourceError(Location location, string message, string id = "JOLT2001")
        {
            var tree = location.SourceTree;
            var source = projection.Location(default);
            if (tree is not null && tree.FilePath.Length != 0)
            {
                var owner = tree == document.Model.SyntaxTree ? document : documents?.FirstOrDefault(other => other.Model.SyntaxTree == tree);
                source = owner?.Projection.MapLocation(location.SourceSpan) ?? location;
                // A component's generated state is private to its own module. Identify
                // this cross-component failure using the bound symbol, not exception text.
                if (owner is not null && owner != document &&
                    owner.Module.GetTypeMembers(owner.Projection.StateName).Single().Locations.Contains(location))
                    message = $"A member from '{owner.Projection.Document.Path}' depends on component-local generated state. Move the shared method to a shared .cs file.";
            }
            // A shared source keeps its own coordinates. The component is also an owner
            // so editors can surface the failure while only that component is open.
            return CreateDiagnostic(id, DiagnosticSeverity.Error, source, message,
                source.GetMappedLineSpan().Path == projection.Document.Path ? null : [projection.Location(default)]);
        }
    }

    private sealed record BuildResult(IReadOnlyList<BoundDocument> Documents, List<Diagnostic> Diagnostics,
        NpmValueLowering? NpmValues, string? RouterModule, DevSnapshot? Snapshot = null);

    internal static DevSnapshot? RestoreDevSnapshot(JoltSource[] sources, JoltCompileOptions options, CancellationToken token)
        => Build(sources, options, token, restoreSnapshot: true).Snapshot;

    private static BuildResult Build(IEnumerable<JoltSource> sources, JoltCompileOptions options, CancellationToken cancellationToken,
        Dictionary<string, string>? declarations = null, bool capture = false, IReadOnlySet<string>? diagnosticPaths = null,
        Action<AnalysisState>? rememberAnalysis = null, Action<JoltAnalysis>? authorDeclarationsReady = null, bool restoreSnapshot = false) =>
        Build(JoltProjectImports.Parse(sources, cancellationToken, ProjectParseOptions(options)), options, cancellationToken, declarations, capture, diagnosticPaths,
            rememberAnalysis, authorDeclarationsReady: authorDeclarationsReady, restoreSnapshot: restoreSnapshot);

    private static BuildResult Build(JoltProjectImports projectImports, JoltCompileOptions options, CancellationToken cancellationToken,
        Dictionary<string, string>? declarations = null, bool capture = false, IReadOnlySet<string>? diagnosticPaths = null,
        Action<AnalysisState>? rememberAnalysis = null, IReadOnlySet<string>? aliasPaths = null,
        Action<JoltAnalysis>? authorDeclarationsReady = null, bool restoreSnapshot = false)
    {
        var diagnostics = new List<Diagnostic>();
        var projectParseOptions = ProjectParseOptions(options);
        var projections = new List<Projection>();
        var names = new HashSet<(string Namespace, string Name)>();
        if (SyntaxFactory.ParseName(options.RootNamespace).ContainsDiagnostics || string.IsNullOrWhiteSpace(options.RootNamespace))
        {
            diagnostics.Add(Error("JOLT1013", Location.None, $"Invalid component namespace '{options.RootNamespace}'."));
            return new([], diagnostics, null, null);
        }
        foreach (var document in projectImports.Documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (JoltProjectImports.IsImportsFile(document.Path))
            {
                var importText = SourceText.From(document.Source);
                Location ImportLocation(TextSpan span) => Location.Create(document.Path, span, importText.Lines.GetLinePositionSpan(span));
                foreach (var diagnostic in document.Diagnostics)
                    diagnostics.Add(CreateDiagnostic(diagnostic.Id, diagnostic.Severity, ImportLocation(diagnostic.Span), diagnostic.Message));
                foreach (var node in document.Nodes.Where(node => node switch
                {
                    JoltUsing => false,
                    JoltText text => !string.IsNullOrWhiteSpace(text.Text),
                    _ => true,
                }))
                    diagnostics.Add(Error("JOLT1027", ImportLocation(node.Span), "_Imports.jazor accepts only @using directives."));
                continue;
            }
            var parts = document.Path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            string name = Path.GetFileNameWithoutExtension(parts.LastOrDefault() ?? "");
            string componentNamespace = string.Join('.', parts.SkipLast(1).Prepend(options.RootNamespace));
            var imports = projectImports.ImportsFor(document).DistinctBy(import => import.Code).ToArray();
            var projection = new Projection(document, name, componentNamespace, imports, diagnostics);
            AddSourceDiagnostics(projection, options, diagnostics);
            if (!SyntaxFacts.IsValidIdentifier(name) || parts.SkipLast(1).Any(part => !SyntaxFacts.IsValidIdentifier(part)))
                diagnostics.Add(Error("JOLT1011", projection.Location(default), $"Component path '{document.Path}' must contain valid C# identifiers."));
            else if (!names.Add((componentNamespace, name)))
                diagnostics.Add(Error("JOLT1012", projection.Location(default), $"Component '{componentNamespace}.{name}' is declared in more than one file."));
            else
                projections.Add(projection);
        }

        var references = options.References is null ? PlatformReferences.Value : PlatformReferences.Value.AddRange(options.References);
        var namespacesByPath = projections.ToDictionary(projection => projection.Document.Path, projection => projection.Namespace, StringComparer.Ordinal);
        var valueNamespaces = projections.SelectMany(projection => projection.Imports)
            .Where(import => import.IsNpmValue).Select(import => import.NpmNamespace!).Distinct(StringComparer.Ordinal).ToArray();
        var valueProjection = valueNamespaces.Length != 0 || options.NpmValues.Count != 0
            ? options.NpmValues.Count != 0
                ? NpmProjectionCache.LoadComponent(NpmProjectionCache.ProjectionDirectory, valueNamespaces, options.NpmValues, ParseOptions, cancellationToken)
                : new NpmValueProjection(valueNamespaces, options.NpmValues, ParseOptions)
            : null;
        var sharedSourceTrees = ParseSharedSources(options.CSharpSources, projectParseOptions, cancellationToken);
        var sharedTrees = new List<SyntaxTree> { Authoring };
        sharedTrees.AddRange(sharedSourceTrees);
        var hostTrees = ParseProjectSources(options, cancellationToken, parallel: true);
        sharedTrees.AddRange(hostTrees);
        if (valueProjection is not null)
            sharedTrees.Add(valueProjection.Tree);
        if (options.VueComponents.Count != 0)
            sharedTrees.Add(CSharpSyntaxTree.ParseText(string.Join('\n', options.VueComponents.Select(component => component.LocalNamespace)
                .Distinct(StringComparer.Ordinal).Select(ns => $"namespace {ns} {{ }}")), ParseOptions));
        var authorTrees = projections.ToDictionary(projection => projection, projection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return projection.Build(null, projectParseOptions);
        });
        var compilation = CSharpCompilation.Create("JoltComponents", authorTrees.Values.Concat(sharedTrees),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        if (authorDeclarationsReady is not null)
        {
            // Render projection rewrites the span list in place. Keep the declaration
            // offsets paired with their original Roslyn trees for the editor.
            var authors = authorTrees.Select(pair => new JoltProjectedDocument(pair.Key.Document,
                compilation.GetSemanticModel(pair.Value), pair.Key.Spans.ToArray(), [])).ToArray();
            authorDeclarationsReady(new JoltAnalysis(authors, []));
        }
        var local = projections.Select(projection => ComponentContract.FromLocal(projection,
            compilation.Assembly.GetTypeByMetadataName($"{projection.Namespace}.{projection.ModuleName}+{projection.StateMetadataName}")!, compilation)).ToArray();
        // The declaration pass already types literal and boolean outlet fields.
        var slotProbePaths = local.Where(component => component.Slots.Any(slot =>
            slot.Scope?.Any(member => member.LocalType is null) == true))
            .Select(component => component.Path).ToHashSet(StringComparer.Ordinal);
        bool needsSlotProbe = slotProbePaths.Count != 0;
        // Vue imports need component declarations only. Without expression-valued
        // outlet fields, the author trees already contain the whole public contract.
        if (declarations is not null && !needsSlotProbe)
        {
            WriteAuthorDeclarations(projections, local, compilation, declarations);
            return new([], diagnostics, null, null);
        }

        var npm = (options.NpmComponents ?? []).Select(ComponentContract.FromNpm).ToArray();
        var npmNamespaces = npm.Select(component =>
            (Namespace: NpmNames.NamespaceFor(component.Npm!.ModuleSpecifier), Component: component)).ToArray();
        var vue = options.VueComponents.Select(ComponentContract.FromNpm).ToArray();
        Dictionary<Projection, IReadOnlyDictionary<(int Source, string Path), ComponentTypeBinding>>? typeArguments = null;
        // Bind authored outlet values before the final render projection so consumer slot
        // lambdas can share the compiler's actual C# types, including foreach locals.
        if (needsSlotProbe)
        {
            int diagnosticsBeforeProbe = diagnostics.Count;
            // Outlet types use their author's render body. Keep the other files'
            // declarations available for references during the probe.
            var probeTrees = ProjectTrees(renderPaths: slotProbePaths);
            var probe = compilation;
            foreach (var (tree, projection) in probeTrees)
                probe = probe.ReplaceSyntaxTree(authorTrees[projection], tree);
            if (declarations is null)
            {
                // Render consumers only use the authored type names. Contracts
                // without outlet expressions have already been bound in this pass.
                var rebound = probeTrees.ToDictionary(pair => pair.Value.Document.Path, pair =>
                    ComponentContract.FromLocal(pair.Value,
                        probe.Assembly.GetTypeByMetadataName($"{pair.Value.Namespace}.{pair.Value.ModuleName}+{pair.Value.StateMetadataName}")!,
                        probe, probe.GetSemanticModel(pair.Key)), StringComparer.Ordinal);
                local = local.Select(contract => rebound.GetValueOrDefault(contract.Path) ?? contract).ToArray();
            }
            else
            {
                // The TypeScript declaration writer compares symbols directly,
                // so bind its contracts in one compilation.
                var probeTreesByProjection = probeTrees.ToDictionary(pair => pair.Value, pair => pair.Key);
                local = projections.Select(projection => ComponentContract.FromLocal(projection,
                    probe.Assembly.GetTypeByMetadataName($"{projection.Namespace}.{projection.ModuleName}+{projection.StateMetadataName}")!,
                    probe, probeTreesByProjection.TryGetValue(projection, out var tree) ? probe.GetSemanticModel(tree) : null)).ToArray();
            }
            diagnostics.RemoveRange(diagnosticsBeforeProbe, diagnostics.Count - diagnosticsBeforeProbe);
        }
        if (local.Concat(npm).Any(component => component.TypeParameters.Count != 0))
        {
            if (restoreSnapshot)
                return new([], diagnostics, null, null);
            var before = diagnostics.Count;
            var typeTrees = ProjectTrees(probeTypeArguments: true);
            var probe = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(typeTrees.Keys.Concat(sharedTrees));
            typeArguments = typeTrees.ToDictionary(pair => pair.Value, pair => pair.Value.BindTypeArguments(probe.GetSemanticModel(pair.Key)));
            diagnostics.RemoveRange(before, diagnostics.Count - before);

            // A scoped child can supply a nested component's input or forward it
            // to an outlet. Rebind that dependency chain with the preceding pass's
            // specialized scope. Each link occupies a component tag or outlet.
            var genericNames = local.Concat(npm).Where(component => component.TypeParameters.Count != 0)
                .Select(component => component.Name).ToHashSet(StringComparer.Ordinal);
            var nestedSites = projections.Sum(projection => JoltTree.Elements(projection.Document)
                .Where(element => element.Name == "template"
                    ? element.Attributes.Any(attribute => attribute.Name == "context") &&
                        element.Attributes.Any(attribute => attribute.Name.StartsWith('#'))
                    : element.Name.Length > 0 && char.IsUpper(element.Name[0]) &&
                        element.Attributes.Any(attribute => attribute.Name == "Context"))
                .Sum(element => JoltTree.Elements(element.Children)
                    .Count(child => child.Name == "slot" || genericNames.Contains(child.Name))));
            for (int pass = 0; pass <= nestedSites && nestedSites > 0; pass++)
            {
                before = diagnostics.Count;
                typeTrees = ProjectTrees(probeTypeArguments: true);
                probe = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(typeTrees.Keys.Concat(sharedTrees));
                var rebound = typeTrees.ToDictionary(pair => pair.Value, pair => pair.Value.BindTypeArguments(probe.GetSemanticModel(pair.Key)));
                var contracts = typeTrees.Select(pair => ComponentContract.FromLocal(pair.Value,
                    probe.Assembly.GetTypeByMetadataName($"{pair.Value.Namespace}.{pair.Value.ModuleName}+{pair.Value.StateMetadataName}")!,
                    probe, probe.GetSemanticModel(pair.Key))).ToArray();
                diagnostics.RemoveRange(before, diagnostics.Count - before);
                if (SameTypeArguments(typeArguments, rebound) && SameSlotTypes(local, contracts))
                    break;
                typeArguments = rebound;
                local = contracts;
            }
        }
        var trees = ProjectTrees(renderPaths: aliasPaths);
        Dictionary<SyntaxTree, Projection> ProjectTrees(bool probeTypeArguments = false, IReadOnlySet<string>? renderPaths = null)
        {
            var result = new Dictionary<SyntaxTree, Projection>();
            foreach (var projection in projections)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (renderPaths is not null && !renderPaths.Contains(projection.Document.Path))
                    continue;
                var imports = projection.Imports.Select(import =>
                    import.NpmNamespace is { } npmNamespace && !import.IsNpmValue ? npmNamespace : import.Code).ToHashSet(StringComparer.Ordinal);
                var components = local.Where(component => IsVisible(projection, namespacesByPath[component.Path], imports))
                    .Concat(vue.Where(component => IsVisible(projection, component.Npm!.LocalNamespace!, imports)))
                    .Concat(npmNamespaces.Where(entry => imports.Contains(entry.Namespace)).Select(entry => entry.Component)).ToArray();
                result.Add(projection.Build(components, projectParseOptions, typeArguments?.GetValueOrDefault(projection), probeTypeArguments), projection);
            }
            return result;
        }

        // Replace the author trees in place so Roslyn retains its declaration
        // state for the shared C# sources and metadata from the contract pass.
        foreach (var (tree, projection) in trees)
            compilation = compilation.ReplaceSyntaxTree(authorTrees[projection], tree);
        if (aliasPaths is not null)
        {
            // npm alias discovery reads only importing files. Other files still
            // supply their C# declarations and the slot probe runs independently.
            var contractsByPath = local.ToDictionary(contract => contract.Path, StringComparer.Ordinal);
            var aliases = trees.Select(pair => BindDocument(compilation.GetSemanticModel(pair.Key), pair.Value,
                contractsByPath[pair.Value.Document.Path])).ToList();
            return new(aliases, diagnostics, null, null);
        }
        if (declarations is not null)
        {
            WriteAuthorDeclarations(trees.Values, local, compilation, declarations);
            return new([], diagnostics, null, null);
        }

        var localByPath = local.ToDictionary(contract => contract.Path, StringComparer.Ordinal);
        if (restoreSnapshot)
            return new([], diagnostics, null, null, DevSnapshot.Create(compilation, trees, localByPath, valueProjection));
        if (diagnosticPaths is not null)
        {
            var editorDocuments = trees.Select(pair => BindDocument(compilation.GetSemanticModel(pair.Key), pair.Value,
                localByPath[pair.Value.Document.Path])).ToList();
            var editorRouter = options.Router
                ? JoltRouter.Build(editorDocuments.Select(document => (document.Projection, document.Contract)).ToArray(), diagnostics)
                : null;
            var editorState = new AnalysisState(compilation, authorTrees, editorDocuments, valueProjection, valueProjection?.Bind(compilation),
                diagnostics.ToArray(), canUpdateSource: typeArguments is null);
            rememberAnalysis?.Invoke(editorState);
            return new(editorDocuments, editorState.CollectDiagnostics(options, diagnosticPaths, cancellationToken),
                editorState.NpmValues, editorRouter);
        }
        // 诊断和渲染共用同一 SemanticModel，避免 Roslyn 重新绑定组件的方法体。
        var documents = trees.Select(pair => BindDocument(compilation.GetSemanticModel(pair.Key), pair.Value,
            localByPath[pair.Value.Document.Path])).ToArray();
        var models = documents.Select(document => document.Model)
            .Concat(sharedSourceTrees.Select(tree => compilation.GetSemanticModel(tree))).ToArray();
        // Host declarations participate in binding. Their implementation diagnostics belong to the .NET build.
        var diagnosedTrees = trees.Keys.Concat(sharedSourceTrees).ToHashSet();
        var compilerDiagnostics = options.ProjectSources.Count == 0
            ? compilation.GetDiagnostics(cancellationToken)
            : ComponentDiagnostics()
                .Concat(compilation.GetDeclarationDiagnostics(cancellationToken).Where(diagnostic =>
                    diagnostic.Location.SourceTree is null || diagnosedTrees.Contains(diagnostic.Location.SourceTree)));
        AddCompilerDiagnostics(compilerDiagnostics, models, trees, diagnostics, cancellationToken);
        if (documents.Length < 16)
        {
            for (int i = 0; i < documents.Length; i++)
                documents[i] = ValidateBoundDocument(documents[i], options, valueProjection, diagnostics, cancellationToken);
        }
        else
        {
            // Each bound document owns its lowering state. Keep per-file diagnostics in source
            // order and bound the number of Roslyn operation trees being visited at once.
            var perDocument = new List<Diagnostic>[documents.Length];
            var workers = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) };
            Parallel.For(0, documents.Length, workers, index =>
            {
                var errors = perDocument[index] = [];
                documents[index] = ValidateBoundDocument(documents[index], options, valueProjection, errors, cancellationToken);
            });
            foreach (var errors in perDocument)
                diagnostics.AddRange(errors);
        }
        var routerModule = options.Router
            ? JoltRouter.Build(documents.Select(document => (document.Projection, document.Contract)).ToArray(), diagnostics)
            : null;
        return new(documents, diagnostics, valueProjection?.Bind(compilation), routerModule,
            capture && typeArguments is null && diagnostics.Count == 0 ? DevSnapshot.Create(compilation, trees, localByPath, valueProjection) : null);

        IEnumerable<Diagnostic> ComponentDiagnostics()
        {
            if (models.Length < 16)
                return models.SelectMany(model => model.GetDiagnostics(cancellationToken: cancellationToken));
            // 大项目分文档绑定方法体，保持原始顺序。宿主 C# 的实现诊断仍归 dotnet build。
            var results = new ImmutableArray<Diagnostic>[models.Length];
            Parallel.For(0, models.Length, new ParallelOptions { CancellationToken = cancellationToken },
                index => results[index] = models[index].GetDiagnostics(cancellationToken: cancellationToken));
            return results.SelectMany(result => result);
        }
    }

    private static void AddSourceDiagnostics(Projection projection, JoltCompileOptions options, List<Diagnostic> diagnostics)
    {
        var document = projection.Document;
        var parameters = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in document.Nodes.OfType<JoltTypeParameter>())
            if (!parameters.Add(parameter.Name))
                diagnostics.Add(Error("JOLT1020", projection.Location(parameter.NameSpan), $"Type parameter '{parameter.Name}' is declared more than once."));
        foreach (var diagnostic in document.Diagnostics)
        {
            if (HandledByRouter(options, document, diagnostic))
                continue;
            diagnostics.Add(CreateDiagnostic(diagnostic.Id, diagnostic.Severity, projection.Location(diagnostic.Span), diagnostic.Message));
        }
    }

    private static void AddCompilerDiagnostics(IEnumerable<Diagnostic> compilerDiagnostics, IEnumerable<SemanticModel> models,
        Dictionary<SyntaxTree, Projection> trees, List<Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        var reported = new HashSet<(string Id, Location Location, string Message)>();
        foreach (var diagnostic in compilerDiagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Concat(models.SelectMany(model => AnalyzeJavaScriptNames(model, cancellationToken))))
        {
            var location = diagnostic.Location;
            if (location.SourceTree is { } tree && trees.TryGetValue(tree, out var projection))
                location = projection.MapLocation(location.SourceSpan);
            var message = diagnostic.GetMessage();
            if (reported.Add((diagnostic.Id, location, message)))
                diagnostics.Add(CreateDiagnostic(diagnostic.Id, diagnostic.Severity, location, message));
        }
    }

    private static BoundDocument BindDocument(SemanticModel model, Projection projection, ComponentContract contract) =>
        new(projection, model, model.Compilation.Assembly.GetTypeByMetadataName($"{projection.Namespace}.{projection.ModuleName}")!, contract);

    private static BoundDocument ValidateBoundDocument(BoundDocument bound, JoltCompileOptions options,
        NpmValueProjection? valueProjection, List<Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        var (projection, model, module, _) = bound;
        var tree = model.SyntaxTree;
        if (valueProjection?.HasPropertyPaths == true || options.References is { Count: > 0 })
        {
            foreach (var syntax in tree.GetRoot(cancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                // 只跳过投影自己生成的调用。嵌套的作者表达式仍需检查属性路径。
                if (syntax.Expression is SimpleNameSyntax && projection.Intrinsics.ContainsKey(syntax.SpanStart))
                    continue;
                if (model.GetOperation(syntax, cancellationToken) is not IInvocationOperation invocation)
                    continue;
                foreach (var argument in invocation.Arguments)
                {
                    if (argument.Parameter is { } parameter && PropertyPathSelector.IsPathParameter(parameter) &&
                        PropertyPathSelector.GetError(argument) is { } error)
                        diagnostics.Add(Error("JOLT2001", projection.MapLocation(argument.Value.Syntax.Span), error));
                }
            }
        }
        projection.CheckLiterals(model, diagnostics);
        projection.CheckRecordArrays(model, diagnostics);
        projection.CheckBindings(model, diagnostics);
        projection.CheckSlotOutlets(model, diagnostics);
        var state = module.GetTypeMembers(projection.StateName).Single();
        return bound with
        {
            ReferenceTargets = projection.CheckReferences(model, state, diagnostics),
            SetupMethod = projection.CheckSetup(model, state, diagnostics),
        };
    }

    private static bool HandledByRouter(JoltCompileOptions options, JoltDocument document, JoltDiagnostic diagnostic) =>
        options.Router && diagnostic.Id == "JOLT1022" &&
        document.Nodes.OfType<JoltRouteDirective>().Any(directive => directive.NameSpan == diagnostic.Span);

    private static void WriteAuthorDeclarations(IEnumerable<Projection> projections, ComponentContract[] contracts,
        CSharpCompilation compilation, Dictionary<string, string> declarations)
    {
        var byPath = contracts.ToDictionary(contract => contract.Path, StringComparer.Ordinal);
        foreach (var projection in projections)
        {
            var module = compilation.Assembly.GetTypeByMetadataName($"{projection.Namespace}.{projection.ModuleName}")!;
            var state = module.GetTypeMembers(projection.StateName).Single();
            var path = projection.Document.Path;
            declarations.Add(path, JoltTypeScriptDeclaration.Emit(byPath[path], projection, module, state,
                projection.ExposedMethods(state)).Content);
        }
    }

    private static bool SameTypeArguments(Dictionary<Projection, IReadOnlyDictionary<(int Source, string Path), ComponentTypeBinding>> previous,
        Dictionary<Projection, IReadOnlyDictionary<(int Source, string Path), ComponentTypeBinding>> current) =>
        previous.All(document => document.Value.Count == current[document.Key].Count &&
            document.Value.All(binding => current[document.Key].TryGetValue(binding.Key, out var candidate) &&
                binding.Value.Error == candidate.Error && binding.Value.ErrorSource == candidate.ErrorSource &&
                (binding.Value.Arguments ?? []).SequenceEqual(candidate.Arguments ?? [])));

    private static bool SameSlotTypes(ComponentContract[] previous, ComponentContract[] current) =>
        previous.Zip(current).All(pair => pair.First.Slots.Zip(pair.Second.Slots).All(slot =>
            (slot.First.Scope ?? []).Select(member => member.Type).SequenceEqual((slot.Second.Scope ?? []).Select(member => member.Type))));

    internal static bool IsVisible(Projection projection, string componentNamespace, HashSet<string> imports)
        => componentNamespace == projection.Namespace ||
            projection.Namespace.StartsWith(componentNamespace + ".", StringComparison.Ordinal) ||
            imports.Contains(componentNamespace);

    internal static Diagnostic Error(string id, Location location, string message) => CreateDiagnostic(id, DiagnosticSeverity.Error, location, message);

    private static Diagnostic CreateDiagnostic(string id, DiagnosticSeverity severity, Location location, string message,
        IEnumerable<Location>? additionalLocations = null)
        => Diagnostic.Create(new DiagnosticDescriptor(id, "Jolt compilation", "{0}", "Jolt", severity, true),
            location, additionalLocations, properties: null, messageArgs: [message]);

    private static IEnumerable<Diagnostic> AnalyzeJavaScriptNames(SemanticModel model, CancellationToken cancellationToken)
    {
        foreach (var attribute in model.SyntaxTree.GetRoot(cancellationToken).DescendantNodes().OfType<AttributeSyntax>())
        {
            if (JavaScriptNameAnalyzer.AnalyzeAttribute(model, attribute, cancellationToken) is { } diagnostic)
                yield return diagnostic;
        }
    }

    internal sealed record BoundDocument(Projection Projection, SemanticModel Model, INamedTypeSymbol Module, ComponentContract Contract)
    {
        internal IReadOnlyDictionary<int, string> ReferenceTargets { get; init; } = ImmutableDictionary<int, string>.Empty;
        internal IMethodSymbol? SetupMethod { get; init; }

        internal JoltLocalComponent ToLocalComponent() => new(Contract.Name, Contract.Path,
            Contract.Properties.Select(property => new JoltLocalProperty(property.Name, property.Type, property.Required, property.Source)
            {
                DocumentationXml = Module.GetTypeMembers(Projection.StateName).Single().GetMembers(property.Name)
                    .OfType<IPropertySymbol>().FirstOrDefault()?.GetDocumentationCommentXml(),
            }).ToArray(),
            Contract.Slots.Select(slot => slot.Name).ToArray())
        {
            Namespace = Projection.Namespace,
            HasReferenceContract = Contract.ReferenceType is not null,
            Models = Contract.LocalModels.Select(model => new JoltLocalModel(model.Property, Contract.FindModel(model.Property)!.Type)).ToArray(),
        };

        internal JoltProjectedDocument ToProjectedDocument(JoltLocalComponent[] locals, JoltCompileOptions options)
        {
            var imports = Projection.Imports.Select(import => import.Code).ToArray();
            var namespaces = imports.ToHashSet(StringComparer.Ordinal);
            return new(Projection.Document, Model, Projection.Spans, locals.Where(local => IsVisible(Projection, local.Namespace, namespaces)).ToArray())
            {
                MarkupBindings = Projection.MarkupBindings,
                SlotMemberOrigins = Projection.SlotMemberOrigins,
                ExternalSlotMemberOrigins = Projection.ExternalSlotMemberOrigins,
                Imports = imports,
                VueComponents = options.VueComponents.Where(component => IsVisible(Projection, component.LocalNamespace!, namespaces)).ToArray(),
            };
        }
    }
}
