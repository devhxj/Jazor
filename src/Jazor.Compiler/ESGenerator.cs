// File: ESGenerator.cs
// Purpose: Writes Acornima ESTree nodes as JavaScript text and source-map-aware output.
// 文本序列化属于 emit 边界；此文件不应承担 C# 语义修复或 host fallback。
using Acornima.Ast;
using Jazor.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Jazor.Compiler;

[Generator]
/// <summary>
/// Roslyn 增量源生成器：将符合白名单约定的 C# 模块转换为 JavaScript 模块和源码映射载体。
/// </summary>
/// <remarks>
/// 生成器只负责接入编译输入、组织诊断和写出生成结果；具体 C# 语义由 AstConverter 与
/// SemanticWalker 处理，JavaScript 文本和 SourceMap 则由对应发射层处理。
/// </remarks>
public sealed class ESGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor ModuleGenerationFailed = new(
        id: "JAZORG001",
        title: "Jazor module generation failed",
        messageFormat: "Failed to generate JavaScript module for '{0}': {1}",
        category: "Jazor.Compiler",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor SourceMapGenerationFailed = new(
        id: "JAZORG002",
        title: "Jazor source map generation failed",
        messageFormat: "Failed to generate source map for '{0}': {1}. JavaScript module was emitted without source map.",
        category: "Jazor.Compiler",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor DuplicateModuleOutputPath = new(
        id: "JAZORG003",
        title: "Duplicate JavaScript module output path",
        messageFormat: "JavaScript module path '{0}' is produced by multiple module types: {1}",
        category: "Jazor.Compiler",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static Func<Node, string, bool, string?, Func<string, string?>?, GeneratedJavaScriptArtifact> SourceMapArtifactFactory = static (
        node,
        generatedFileName,
        includeSourcesContent,
        sourceRootPath,
        readSourceContent) => node.ToKnRECMAScriptWithSourceMap(
            generatedFileName: generatedFileName,
            includeSourcesContent: includeSourcesContent,
            sourceRootPath: sourceRootPath,
            readSourceContent: readSourceContent);

    private static readonly AsyncLocal<Func<Node, string, bool, string?, Func<string, string?>?, GeneratedJavaScriptArtifact>?> SourceMapArtifactFactoryOverride = new();

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // This generator owns static ECMAScript modules only. Product artifact generation
        // composes the compiler from its own integration project.
        var moduleCandidates = context.SyntaxProvider.ForAttributeWithMetadataName(
            fullyQualifiedMetadataName: "ECMAScript.ECMAScriptModuleAttribute",
            predicate: static (node, _) => node is ClassDeclarationSyntax,
            transform: static (syntaxContext, _) => CreateCandidate(syntaxContext));

        var inputs = context.AdditionalTextsProvider.Where(static file => file.Path.EndsWith(".jazorimports", StringComparison.OrdinalIgnoreCase)).Collect();
        // External reactive hosts can invoke ordinary catalog classes through a Proxy receiver.
        var settings = context.AnalyzerConfigOptionsProvider.Select(static (options, _) => (
            ProxySafe: options.GlobalOptions.TryGetValue("build_property._JazorRuntimeClassPrivateStorage", out var value) &&
                string.Equals(value, nameof(RuntimeClassPrivateStorage.ProxySafeMangledProperties), StringComparison.Ordinal),
            LiveNpm: options.GlobalOptions.TryGetValue("build_property._JazorNpmEditorTool", out var editor) &&
                !string.IsNullOrEmpty(editor)));
        var combined = context.CompilationProvider.Combine(moduleCandidates.Collect()).Combine(inputs).Combine(settings);
        context.RegisterSourceOutput(combined, static (outputContext, source) =>
        {
            var (((compilation, candidates), files), options) = source;
            try
            {
                var implementationInputs = LibraryImportContext.ReadInputs(files, outputContext.CancellationToken);
                var storage = options.ProxySafe
                    ? RuntimeClassPrivateStorage.ProxySafeMangledProperties
                    : RuntimeClassPrivateStorage.JavaScriptPrivateFields;
                LibraryImportContext.Configure(compilation, implementationInputs);
                if (options.ProxySafe)
                    LibraryImportContext.AddRoots(compilation, [], storage);
                EmitCatalogs(outputContext, compilation, candidates, storage, options.LiveNpm);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception exception)
            {
                outputContext.ReportDiagnostic(Diagnostic.Create(ModuleGenerationFailed, Location.None, compilation.AssemblyName, exception.Message));
            }
        });
    }

    private static ModuleCandidate CreateCandidate(GeneratorAttributeSyntaxContext context)
        => new(
            (INamedTypeSymbol)context.TargetSymbol,
            context.SemanticModel,
            context.TargetNode.GetLocation(),
            ResolveConfiguredImportPath(context));

    private static void EmitCatalogs(
        SourceProductionContext context,
        Compilation compilation,
        ImmutableArray<ModuleCandidate> candidates,
        RuntimeClassPrivateStorage storage, bool liveNpm)
    {
        if (candidates.IsDefaultOrEmpty)
            return;

        var assemblyName = compilation.AssemblyName ?? "Jazor.Assembly";
        var moduleCatalogCandidates = new List<ModuleCandidate>();
        foreach (var candidate in candidates)
        {
            if (!candidate.ClassSymbol.IsStatic)
                continue;

            moduleCatalogCandidates.Add(candidate);
        }

        EmitModuleCatalog(context, compilation, assemblyName, moduleCatalogCandidates, storage, liveNpm);
    }

    private static void EmitModuleCatalog(
        SourceProductionContext context,
        Compilation compilation,
        string assemblyName,
        IReadOnlyList<ModuleCandidate> candidates,
        RuntimeClassPrivateStorage storage, bool liveNpm)
    {
        if (candidates.Count == 0)
            return;

        var seenTypes = new HashSet<string>(StringComparer.Ordinal);
        var generationPlans = new List<ModuleGenerationPlan>();
        foreach (var candidate in candidates)
        {
            var typeName = candidate.ClassSymbol.ToDisplayString();
            if (!seenTypes.Add(typeName))
                continue;

            try
            {
                generationPlans.Add(new ModuleGenerationPlan(
                    candidate,
                    typeName,
                    GetRelativePath(candidate, assemblyName)));
            }
            catch (Exception ex)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    ModuleGenerationFailed,
                    candidate.Location,
                    typeName,
                    ex.Message));
            }
        }

        if (generationPlans.Count == 0)
            return;

        var duplicatePaths = ReportDuplicateModuleOutputPaths(context, generationPlans);
        var validPlans = generationPlans
            .Where(plan => !duplicatePaths.Contains(plan.RelativePath))
            .ToArray();
        if (validPlans.Length == 0)
            return;

        var generatedModules = new List<GeneratedModuleInfo>();
        var sourceContentLookup = BuildSourceContentLookup(compilation);
        var sourceRootPath = TryGetCompilationSourceRoot(compilation);
        var generatedModulePaths = new HashSet<string>(
            validPlans.Select(static plan => ECMAScriptModulePath.NormalizeRelativePath(plan.RelativePath)),
            StringComparer.OrdinalIgnoreCase);
        var imports = LibraryImportContext.ForCompilation(compilation);
        if (imports is not null)
        {
            foreach (var imported in imports.BuildModules(context.CancellationToken))
            {
                generatedModulePaths.Add(imported.RelativePath);
                var artifact = imported.Artifact;
                generatedModules.Add(new GeneratedModuleInfo(assemblyName, imported.RelativePath, imported.RelativePath,
                    imported.RelativePath, artifact.Content, ComputeSha256Hex(artifact.Content), imported.PackageImports,
                    imported.Dependencies, imported.RelativePath + ".map", artifact.SourceMapContent,
                    artifact.SourceMapContent is null ? null : ComputeSha256Hex(artifact.SourceMapContent)));
            }
        }

        var token = context.CancellationToken;
        var modules = new GeneratedModuleInfo?[validPlans.Length];
        var warnings = new Diagnostic?[validPlans.Length];
        var errors = new Diagnostic?[validPlans.Length];
        // Roslyn 的生成器上下文只在调用线程使用。每个模块写自己的槽位，诊断仍按源顺序发布。
        if (validPlans.Length >= 16 && compilation.Options.ConcurrentBuild)
            Parallel.For(0, validPlans.Length, new ParallelOptions
            {
                CancellationToken = token, MaxDegreeOfParallelism = 4
            }, Generate);
        else
            for (var i = 0; i < validPlans.Length; i++)
                Generate(i);

        for (var i = 0; i < validPlans.Length; i++)
        {
            if (warnings[i] is { } warning) context.ReportDiagnostic(warning);
            if (errors[i] is { } error) context.ReportDiagnostic(error);
            if (modules[i] is { } generated) generatedModules.Add(generated);
        }

        void Generate(int index)
        {
            token.ThrowIfCancellationRequested();
            var plan = validPlans[index];
            var candidate = plan.Candidate;

            try
            {
                // 本模块输出路径是所有项目源码引用计算相对 specifier 的统一起点。
                var converter = new AstConverter(
                    candidate.ClassSymbol,
                    candidate.SemanticModel,
                    new AstConverterOptions(
                        AstConverterProfile.ClrRuntime,
                        RuntimeClassPrivateStorage: storage,
                        CurrentModuleOutputPath: plan.RelativePath));
                var module = converter.Convert(token).GetAwaiter().GetResult();
                // Catalog/manifest records the declared project file path. A module body uses
                // the ordinary relative URL from its own directory to that same file.
                var moduleCatalogImportPaths = new HashSet<string>(
                    converter.ModuleCatalogImportPaths.Select(ECMAScriptModulePath.NormalizeImportSpecifier),
                    StringComparer.Ordinal);
                var projectSourceImportKeys = new HashSet<string>(
                    converter.ProjectSourceImportKeys.Select(ECMAScriptModulePath.NormalizeImportSpecifier),
                    StringComparer.Ordinal);
                // packageImports 只包含外部包与项目资源载体。相对路径若已存在于本次
                // ModuleCatalog，则是生成模块依赖，不能再被要求由 library manifest 提供。
                var emittedPackageImports = module?.Body
                    .OfType<Acornima.Ast.ImportDeclaration>()
                    // Side-effect imports (notably [Style]) are part of the emitted ESM
                    // source graph, but they are not binding/module roots for library closure.
                    // The standard JS resolver owns those edges.
                    .Where(static declaration => declaration.Specifiers.Count > 0)
                    .Select(static declaration => declaration.Source.Value)
                    .Where(source => !IsModuleCatalogImport(source, plan.RelativePath, moduleCatalogImportPaths))
                    // Project modules are emitted as relative URLs. Any remaining bare import
                    // came from an external [ECMAScript] declaration; directory names never
                    // participate in this classification.
                    .Where(static source => !source.StartsWith("./", StringComparison.Ordinal) &&
                                            !source.StartsWith("../", StringComparison.Ordinal) &&
                                            !source.StartsWith("/", StringComparison.Ordinal))
                    .ToArray() ?? [];
                var packageImports = emittedPackageImports
                    .Concat(projectSourceImportKeys.Where(projectPath => !generatedModulePaths.Contains(projectPath)))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(static specifier => specifier, StringComparer.Ordinal)
                    .ToArray();
                GeneratedJavaScriptArtifact? artifact = null;
                string content;

                if (module is null)
                {
                    content = string.Empty;
                }
                else
                {
                    try
                    {
                        var sourceMapArtifactFactory = SourceMapArtifactFactoryOverride.Value ?? SourceMapArtifactFactory;
                        artifact = sourceMapArtifactFactory(
                            module,
                            plan.RelativePath,
                            true,
                            sourceRootPath,
                            sourcePath => TryReadSourceContentFromCompilation(sourceContentLookup, sourcePath));
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception ex)
                    {
                        warnings[index] = Diagnostic.Create(
                            SourceMapGenerationFailed,
                            candidate.Location,
                            plan.TypeName,
                            ex.Message);
                    }

                    content = Util.NormalizeLineEndingsToLf(artifact?.Content ?? module.ToKnRECMAScript());
                }

                var sourceMapContent = artifact?.SourceMapContent is null
                    ? null
                    : Util.NormalizeLineEndingsToLf(artifact.SourceMapContent);

                modules[index] = new GeneratedModuleInfo(
                    assemblyName,
                    plan.TypeName,
                    plan.TypeName,
                    plan.RelativePath,
                    content,
                    ComputeSha256Hex(content),
                    packageImports,
                    CollectModuleDependencies(
                        module,
                        plan.RelativePath,
                        moduleCatalogImportPaths,
                        projectSourceImportKeys,
                        generatedModulePaths),
                    artifact is null ? null : BuildSourceMapRelativePath(plan.RelativePath),
                    sourceMapContent,
                    sourceMapContent is null ? null : ComputeSha256Hex(sourceMapContent));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                // A sibling generator supplies npm symbols to the editor's final compilation.
                // Its absence here can yield IInvalidOperation even when the final call binds.
                // Leave binding diagnostics to Roslyn; unsupported bound operations still report.
                if (liveNpm && ex is OperationTransformationException { Kind: OperationKind.Invalid })
                    return;
                errors[index] = Diagnostic.Create(
                    ModuleGenerationFailed,
                    GetFailureLocation(compilation, ex, candidate.Location),
                    plan.TypeName,
                    ex.Message);
            }
        }

        if (generatedModules.Count == 0)
            return;

        generatedModules.Sort(static (left, right) =>
        {
            var comparison = StringComparer.OrdinalIgnoreCase.Compare(left.RelativePath, right.RelativePath);
            return comparison != 0
                ? comparison
                : StringComparer.Ordinal.Compare(left.RelativePath, right.RelativePath);
        });

        context.AddSource("Jazor.Generated.ModuleCatalog.g.cs", BuildModuleCatalogSource(assemblyName, generatedModules));
    }

    private static HashSet<string> ReportDuplicateModuleOutputPaths(
        SourceProductionContext context,
        IReadOnlyList<ModuleGenerationPlan> generationPlans)
    {
        var duplicateGroups = generationPlans
            .GroupBy(static plan => plan.RelativePath, StringComparer.OrdinalIgnoreCase)
            .Where(static group => group.Count() > 1)
            .Select(static group => new DuplicateModulePathGroup(
                group.Select(static plan => plan.RelativePath)
                    .OrderBy(static path => path, StringComparer.Ordinal)
                    .First(),
                group.OrderBy(static plan => plan.TypeName, StringComparer.Ordinal)
                    .ThenBy(static plan => plan.RelativePath, StringComparer.Ordinal)
                    .ToArray()))
            .OrderBy(static group => group.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static group => group.Path, StringComparer.Ordinal)
            .ToArray();

        var duplicatePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in duplicateGroups)
        {
            duplicatePaths.Add(group.Path);
            var typeNames = string.Join(", ", group.Plans.Select(static plan => plan.TypeName));
            foreach (var plan in group.Plans)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DuplicateModuleOutputPath,
                    plan.Candidate.Location,
                    group.Path,
                    typeNames));
            }
        }

        return duplicatePaths;
    }

    private static string BuildModuleCatalogSource(string assemblyName, IReadOnlyList<GeneratedModuleInfo> modules)
    {
        var builder = new StringBuilder();
        builder.AppendLine("// <auto-generated/>");
        builder.AppendLine("#nullable enable");
        builder.AppendLine("namespace Jazor.Generated");
        builder.AppendLine("{");
        builder.AppendLine("    [global::System.Runtime.CompilerServices.CompilerGenerated]");
        builder.AppendLine("    internal static partial class ModuleCatalog");
        builder.AppendLine("    {");
        builder.AppendLine("        internal const int SchemaVersion = 2;");
        builder.Append("        internal static string AssemblyName { get; } = ");
        builder.Append(EscapeCSharpString(assemblyName));
        builder.AppendLine(";");
        builder.AppendLine();
        builder.AppendLine("        internal static global::System.Collections.IEnumerable GetModules()");
        builder.AppendLine("        {");
        builder.AppendLine("            var modules = new global::System.Collections.Generic.List<object>(_modules.Length);");
        builder.AppendLine("            modules.AddRange(_modules);");
        builder.AppendLine("            AppendModules(modules);");
        builder.AppendLine("            return modules;");
        builder.AppendLine("        }");
        builder.AppendLine();
        builder.AppendLine("        internal static global::System.Collections.IEnumerable GetAssets()");
        builder.AppendLine("        {");
        builder.AppendLine("            var assets = new global::System.Collections.Generic.List<object>();");
        builder.AppendLine("            AppendAssets(assets);");
        builder.AppendLine("            return assets;");
        builder.AppendLine("        }");
        builder.AppendLine();
        builder.AppendLine("        static partial void AppendModules(global::System.Collections.Generic.List<object> modules);");
        builder.AppendLine("        static partial void AppendAssets(global::System.Collections.Generic.List<object> assets);");
        builder.AppendLine();
        builder.AppendLine("        [global::System.Runtime.CompilerServices.CompilerGenerated]");
        builder.AppendLine("        private sealed class GeneratedModule");
        builder.AppendLine("        {");
        builder.AppendLine("            public GeneratedModule(string assemblyName, string typeName, string id, string relativePath, string content, string hash, string[] packageImports, string[] dependencies, string? sourceMapRelativePath, string? sourceMapContent, string? mapHash)");
        builder.AppendLine("            {");
        builder.AppendLine("                AssemblyName = assemblyName;");
        builder.AppendLine("                TypeName = typeName;");
        builder.AppendLine("                Id = id;");
        builder.AppendLine("                RelativePath = relativePath;");
        builder.AppendLine("                Content = content;");
        builder.AppendLine("                Hash = hash;");
        builder.AppendLine("                PackageImports = packageImports;");
        builder.AppendLine("                Dependencies = dependencies;");
        builder.AppendLine("                SourceMapRelativePath = sourceMapRelativePath;");
        builder.AppendLine("                SourceMapContent = sourceMapContent;");
        builder.AppendLine("                MapHash = mapHash;");
        builder.AppendLine("            }");
        builder.AppendLine();
        builder.AppendLine("            public string AssemblyName { get; }");
        builder.AppendLine("            public string TypeName { get; }");
        builder.AppendLine("            public string Id { get; }");
        builder.AppendLine("            public string RelativePath { get; }");
        builder.AppendLine("            public string Content { get; }");
        builder.AppendLine("            public string Hash { get; }");
        builder.AppendLine("            public string[] PackageImports { get; }");
        builder.AppendLine("            public string[] Dependencies { get; }");
        builder.AppendLine("            public string? SourceMapRelativePath { get; }");
        builder.AppendLine("            public string? SourceMapContent { get; }");
        builder.AppendLine("            public string? MapHash { get; }");
        builder.AppendLine("        }");
        builder.AppendLine();
        builder.AppendLine("        private static readonly GeneratedModule[] _modules = new GeneratedModule[]");
        builder.AppendLine("        {");

        foreach (var module in modules)
        {
            builder.AppendLine("            new GeneratedModule(");
            builder.Append("                assemblyName: ").Append(EscapeCSharpString(module.AssemblyName)).AppendLine(",");
            builder.Append("                typeName: ").Append(EscapeCSharpString(module.TypeName)).AppendLine(",");
            builder.Append("                id: ").Append(EscapeCSharpString(module.Id)).AppendLine(",");
            builder.Append("                relativePath: ").Append(EscapeCSharpString(module.RelativePath)).AppendLine(",");
            builder.Append("                content: ").Append(EscapeCSharpString(module.Content)).AppendLine(",");
            builder.Append("                hash: ").Append(EscapeCSharpString(module.Hash)).AppendLine(",");
            builder.Append("                packageImports: new string[] { ");
            builder.Append(string.Join(", ", module.PackageImports.Select(EscapeCSharpString))).AppendLine(" },");
            builder.Append("                dependencies: new string[] { ");
            builder.Append(string.Join(", ", module.Dependencies.Select(EscapeCSharpString))).AppendLine(" },");
            builder.Append("                sourceMapRelativePath: ").Append(EscapeNullableCSharpString(module.SourceMapRelativePath)).AppendLine(",");
            builder.Append("                sourceMapContent: ").Append(EscapeNullableCSharpString(module.SourceMapContent)).AppendLine(",");
            builder.Append("                mapHash: ").Append(EscapeNullableCSharpString(module.MapHash)).AppendLine("),");
        }

        builder.AppendLine("        };");
        builder.AppendLine("    }");
        builder.AppendLine("}");
        return Util.NormalizeLineEndingsToLf(builder.ToString());
    }

    private static string EscapeNullableCSharpString(string? value)
        => value is null ? "null" : EscapeCSharpString(value);

    private static string? ResolveConfiguredImportPath(GeneratorAttributeSyntaxContext context)
    {
        // ForAttributeWithMetadataName supplies the bound matching attribute.
        // Its Roslyn constructor value is the path contract; syntax reparsing would create a second interpretation.
        var constructorArguments = context.Attributes[0].ConstructorArguments;
        return constructorArguments.Length == 1
            ? constructorArguments[0].Value as string
            : null;
    }

    private static string GetRelativePath(ModuleCandidate candidate, string assemblyName)
    {
        if (!string.IsNullOrWhiteSpace(candidate.ConfiguredImportPath))
            return NormalizeRelativePath(candidate.ConfiguredImportPath!);

        var classSymbol = candidate.ClassSymbol;
        var namespaceName = classSymbol.ContainingNamespace.IsGlobalNamespace
            ? string.Empty
            : classSymbol.ContainingNamespace.ToDisplayString().Replace('.', '/');
        var fileName = $"{classSymbol.Name}{ECMAScriptModulePath.DefaultGeneratedExtension}";

        return string.IsNullOrEmpty(namespaceName)
            ? $"{assemblyName}/{fileName}"
            : $"{assemblyName}/{namespaceName}/{fileName}";
    }

    private static string NormalizeRelativePath(string path)
        => ECMAScriptModulePath.NormalizeRelativePath(path);

    /// <summary>
    /// 判定一个 import specifier 是否指向本图内的 ModuleCatalog 模块。
    ///
    /// 项目内引用写成相对 specifier，解析结果直接与完整 ModuleCatalog 路径比较。
    /// </summary>
    private static bool IsModuleCatalogImport(
        string source,
        string relativePath,
        ISet<string> moduleCatalogImportPaths)
    {
        // Older no-output-context conversions can still contain the declared project path.
        // Membership comes from the catalog, never from a directory-name convention.
        if (!source.StartsWith("./", StringComparison.Ordinal) &&
            !source.StartsWith("../", StringComparison.Ordinal))
        {
            return moduleCatalogImportPaths.Contains(
                ECMAScriptModulePath.NormalizeImportSpecifier(source));
        }

        // 相对 specifier 解析回声明的项目路径；ModuleCatalog identity 使用同一个路径。
        var projectPath = ECMAScriptModulePath.ResolveRelativePath(relativePath, source);
        return moduleCatalogImportPaths.Contains(projectPath);
    }

    private static IReadOnlyList<string> CollectModuleDependencies(
        Acornima.Ast.Module? module,
        string relativePath,
        ISet<string> moduleCatalogImportPaths,
        ISet<string> projectSourceImportKeys,
        ISet<string> generatedModulePaths)
    {
        if (module is null)
            return [];

        var dependencies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var declaration in module.Body.OfType<ImportDeclaration>())
        {
            var source = declaration.Source.Value;
            // 项目内模块写出的是相对 specifier（D3）；它不能走 NormalizeImportSpecifier，
            // 那条路径面向逻辑/根相对路径并且会拒绝 ".."。
            var isRelativeSpecifier = source.StartsWith("./", StringComparison.Ordinal) ||
                                      source.StartsWith("../", StringComparison.Ordinal);
            var isModuleCatalogImport = !isRelativeSpecifier &&
                                        moduleCatalogImportPaths.Contains(
                                            ECMAScriptModulePath.NormalizeImportSpecifier(source));
            if (!isRelativeSpecifier && !isModuleCatalogImport)
            {
                continue;
            }

            // 两种形态都归一成"项目相对路径"，它才是产物图的边标识。
            var dependency = isRelativeSpecifier
                ? ECMAScriptModulePath.ResolveRelativePath(relativePath, source)
                : NormalizeRelativePath(source);

            // 资源清单物化的项目源码不属于当前程序集的 ModuleCatalog 闭包。只有
            // ModuleCatalog 已声明的项目路径才是生成模块依赖；目录名不参与分类。
            if (projectSourceImportKeys.Contains(dependency) &&
                !generatedModulePaths.Contains(dependency))
                continue;

            dependencies.Add(dependency);
        }

        return dependencies.OrderBy(static value => value, StringComparer.Ordinal).ToArray();
    }

    private static string BuildSourceMapRelativePath(string relativePath)
        => $"{relativePath}.map";

    private static Dictionary<string, string> BuildSourceContentLookup(Compilation compilation)
    {
        var sourceContentByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var syntaxTree in compilation.SyntaxTrees)
        {
            var sourcePath = syntaxTree.FilePath;
            if (string.IsNullOrWhiteSpace(sourcePath))
                continue;

            var sourceText = syntaxTree.GetText().ToString();
            TryAddPath(sourceContentByPath, sourcePath, sourceText);
        }

        return sourceContentByPath;
    }

    private static string? TryGetCompilationSourceRoot(Compilation compilation)
    {
        var directories = new List<string>();
        foreach (var syntaxTree in compilation.SyntaxTrees)
        {
            var sourcePath = syntaxTree.FilePath;
            if (string.IsNullOrWhiteSpace(sourcePath) || !Path.IsPathRooted(sourcePath))
                continue;

            try
            {
                var fullPath = Path.GetFullPath(sourcePath);
                var directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrWhiteSpace(directory))
                    directories.Add(directory);
            }
            catch
            {
                // ignored: keep best-effort root discovery
            }
        }

        if (directories.Count == 0)
            return null;

        var current = Path.GetFullPath(directories[0]);
        while (!string.IsNullOrWhiteSpace(current))
        {
            var normalizedCurrent = EnsureDirectorySeparator(current);
            var containsAll = true;
            foreach (var directory in directories)
            {
                var normalizedDirectory = EnsureDirectorySeparator(Path.GetFullPath(directory));
                if (!normalizedDirectory.StartsWith(normalizedCurrent, StringComparison.OrdinalIgnoreCase))
                {
                    containsAll = false;
                    break;
                }
            }

            if (containsAll)
                return current;

            current = Path.GetDirectoryName(current);
        }

        return null;
    }

    private static string? TryReadSourceContentFromCompilation(
        IReadOnlyDictionary<string, string> sourceContentByPath,
        string sourcePath)
    {
        var normalizedPath = NormalizePathKey(sourcePath);
        return sourceContentByPath.TryGetValue(normalizedPath, out var content)
            ? content
            : null;
    }

    private static void TryAddPath(IDictionary<string, string> sourceContentByPath, string path, string content)
    {
        var normalizedPath = NormalizePathKey(path);
        sourceContentByPath[normalizedPath] = content;
    }

    private static string NormalizePathKey(string path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var sourceUri) && sourceUri.IsFile)
            path = sourceUri.LocalPath;

        return path.Replace('\\', '/').Trim();
    }

    private static string EnsureDirectorySeparator(string path)
        => path.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
            ? path
            : path + Path.DirectorySeparatorChar;

    private static string ComputeSha256Hex(string content)
        => ArtifactHash.ComputeSha256(content);

    private static string EscapeCSharpString(string value)
        => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(value, quote: true);

    private static Location GetFailureLocation(Compilation compilation, Exception exception, Location fallback)
    {
        var location = exception switch
        {
            OperationTransformationException operation => operation.SourceLocation,
            SyntaxNodeTransformationException syntax => syntax.SourceLocation,
            SymbolTransformationException symbol => symbol.SourceLocation,
            _ => Location.None
        };

        // Partial declarations can span several input trees. Recovered library source belongs
        // to a separate compilation and cannot be reported through this generator's context.
        return location.SourceTree is { } tree && compilation.ContainsSyntaxTree(tree)
            ? location
            : fallback;
    }

    private sealed record ModuleCandidate(
        INamedTypeSymbol ClassSymbol,
        SemanticModel SemanticModel,
        Location Location,
        string? ConfiguredImportPath);

    private sealed record ModuleGenerationPlan(
        ModuleCandidate Candidate,
        string TypeName,
        string RelativePath);

    private sealed record DuplicateModulePathGroup(
        string Path,
        IReadOnlyList<ModuleGenerationPlan> Plans);

    private sealed record GeneratedModuleInfo(
        string AssemblyName,
        string TypeName,
        string Id,
        string RelativePath,
        string Content,
        string Hash,
        IReadOnlyList<string> PackageImports,
        IReadOnlyList<string> Dependencies,
        string? SourceMapRelativePath,
        string? SourceMapContent,
        string? MapHash);
}
