using System.Runtime.InteropServices;
using Basic.Reference.Assemblies;
using Jazor.Common;
using Jazor.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.EmitTest;

[TestClass]
public sealed class EmitBrowserEntryTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Collect_ProjectedDependenciesFollowSelectedModuleAndManagedReferences(bool selectUnrelated)
    {
        using var workspace = new Workspace();
        var facade = CompileAssembly(workspace.Root, "Facade", """
            [assembly: System.Reflection.AssemblyMetadata("Jazor.Npm.PackageDependency:widget", "4.2.0")]
            public class Facade { }
            """);
        var root = CompileCatalog(workspace.Root, assemblyName: "Root", facade: facade);
        var unrelated = CompileCatalog(workspace.Root, assemblyName: "Unrelated", dependency: "4.2.1");
        var context = new EmitLoadContext(root);
        try
        {
            var collector = new ModuleCollector(context);
            collector.AddRootAssembly(root);
            collector.AddAssembly(facade);
            if (selectUnrelated)
                collector.AddRootAssembly(unrelated);
            else
                collector.AddAssembly(unrelated);
            var collection = collector.Collect(root);
            Assert.IsTrue(collection.IsSuccess, collection.Error);
            var imports = collection.Modules.SelectMany(module => module.PackageImports ?? []).Distinct(StringComparer.Ordinal).ToArray();
            CollectionAssert.AreEqual(new[] { "widget" }, imports);
            if (selectUnrelated)
            {
                var failure = Assert.Throws<LibraryException>(() => new LibraryMaterializer().Materialize(
                    [], workspace.Output, BuildMode.Development, imports, projectedPackages: collection.ProjectedPackages));
                Assert.AreEqual("JAZOR_LIBRARY_PACKAGE_CONFLICT", failure.Code);
            }
            else
            {
                var assets = new LibraryMaterializer().Materialize(
                    [], workspace.Output, BuildMode.Development, imports, projectedPackages: collection.ProjectedPackages);
                Assert.AreEqual("4.2.0", assets.PackageReferences["widget"].Version);
            }
        }
        finally
        {
            context.Unload();
        }
    }

    [TestMethod]
    public void ModuleWriter_ExplicitBrowserEntries_AreCanonicalAndLeaveAllModulesMaterialized()
    {
        using var workspace = new Workspace();
        var rootAssembly = Path.Combine(workspace.Root, "Host.dll");
        var modules = new[]
        {
            CreateModule(rootAssembly, "Host", "app.js", "export const app = true;"),
            CreateModule(rootAssembly, "Host", "pages/editor.js", "export const editor = true;"),
            CreateModule(rootAssembly, "Library", "library.js", "export const library = true;")
        };
        var manifestPath = Path.Combine(workspace.Root, "manifest.json");

        var first = ModuleWriter.Write(rootAssembly, workspace.Output, manifestPath, modules,
            ["./APP.js", "pages\\editor.js", "app.js"]);
        Assert.IsTrue(first.IsSuccess, first.Error);
        var manifest = ManifestModel.TryLoad(manifestPath)!;
        CollectionAssert.AreEqual(new[] { "app.js", "pages/editor.js" }, manifest.Entries.ToArray());
        Assert.HasCount(3, manifest.Modules);
        foreach (var module in modules)
            Assert.AreEqual(module.Content, File.ReadAllText(Path.Combine(workspace.Output, module.RelativePath)));

        var second = ModuleWriter.Write(rootAssembly, workspace.Output, manifestPath, modules,
            ["pages/editor.js", "app.js"]);
        Assert.IsTrue(second.IsSuccess, second.Error);
        Assert.AreEqual(0, second.Written);
        CollectionAssert.AreEqual(manifest.Entries.ToArray(), ManifestModel.TryLoad(manifestPath)!.Entries.ToArray());

        var defaultResult = ModuleWriter.Write(rootAssembly, workspace.Output, manifestPath, modules);
        Assert.IsTrue(defaultResult.IsSuccess, defaultResult.Error);
        CollectionAssert.AreEqual(new[] { "app.js", "pages/editor.js" }, ManifestModel.TryLoad(manifestPath)!.Entries.ToArray());
        var hostWithoutCatalog = new ManifestModel("Server.dll", manifest.Modules);
        CollectionAssert.AreEqual(new[] { "app.js", "library.js", "pages/editor.js" }, hostWithoutCatalog.Entries.ToArray());
    }

    [TestMethod]
    public void ModuleWriter_RepairsNonCanonicalBytesAndPreservesUnchangedFiles()
    {
        using var workspace = new Workspace();
        var host = Path.Combine(workspace.Root, "Host.dll");
        var manifest = Path.Combine(workspace.Output, "manifest.json");
        const string content = "export const text = '中文';";
        var module = CreateModule(host, "Host", "page.mjs", content);
        var companion = CreateModule(host, "Host", "other.mjs", content);
        var path = Path.Combine(workspace.Output, module.RelativePath);
        var other = Path.Combine(workspace.Output, companion.RelativePath);
        var first = ModuleWriter.Write(host, workspace.Output, manifest, [module, companion]);
        Assert.IsTrue(first.IsSuccess, first.Error);
        var manifestBytes = File.ReadAllBytes(manifest);
        var timestamp = File.GetLastWriteTimeUtc(other);
        File.WriteAllText(path, content, System.Text.Encoding.Unicode);
        File.WriteAllBytes(manifest, [0xef, 0xbb, 0xbf, .. manifestBytes]);

        var repaired = ModuleWriter.Write(host, workspace.Output, manifest, [module, companion]);

        Assert.IsTrue(repaired.IsSuccess, repaired.Error);
        Assert.AreEqual(1, repaired.Written);
        Assert.AreEqual(1, repaired.Skipped);
        CollectionAssert.AreEqual(System.Text.Encoding.UTF8.GetBytes(content), File.ReadAllBytes(path));
        CollectionAssert.AreEqual(manifestBytes, File.ReadAllBytes(manifest));
        Assert.AreEqual(timestamp, File.GetLastWriteTimeUtc(other));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void ModuleWriter_RetriesAChangedFileAfterItsHandleIsReleased()
    {
        using var workspace = new Workspace();
        var host = Path.Combine(workspace.Root, "Host.dll");
        var manifest = Path.Combine(workspace.Root, "manifest.json");
        var module = CreateModule(host, "Host", "page.mjs", "export const value = 1;");
        Directory.CreateDirectory(workspace.Output);
        var path = Path.Combine(workspace.Output, module.RelativePath);
        const string previous = "export const value = 0;";
        File.WriteAllText(path, previous);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var blocked = ModuleWriter.Write(host, workspace.Output, manifest, [module]);
            Assert.IsFalse(blocked.IsSuccess);
        }
        Assert.AreEqual(previous, File.ReadAllText(path));
        Assert.IsFalse(File.Exists(manifest));
        CollectionAssert.AreEqual(new[] { path }, Directory.GetFiles(workspace.Output));

        var built = ModuleWriter.Write(host, workspace.Output, manifest, [module]);

        Assert.IsTrue(built.IsSuccess, built.Error);
        Assert.AreEqual(1, built.Written);
        Assert.AreEqual(module.Content, File.ReadAllText(path));
    }

    [TestMethod]
    public void ModuleWriter_SharedRootRejectsJoltModuleAndPreservesItsFilesOnRetry()
    {
        using var workspace = new Workspace();
        var rootAssembly = Path.Combine(workspace.Root, "Host.dll");
        var manifestPath = Path.Combine(workspace.Root, "manifest.json");
        var module = CreateModule(rootAssembly, "Host", "Page.mjs", "export const emit = true;");
        Assert.IsTrue(ModuleWriter.Write(rootAssembly, workspace.Output, manifestPath, [module]).IsSuccess);

        var generatedModule = Path.Combine(workspace.Output, "Page.mjs");
        File.WriteAllText(generatedModule, "export const jolt = true;");
        File.WriteAllText(Path.Combine(workspace.Output, "jolt.modules.json"), """["Page.mjs"]""");
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var collision = ModuleWriter.Write(rootAssembly, workspace.Output, manifestPath, [module]);
            StringAssert.Contains(collision.Error, "Jolt and Jazor both generate 'Page.mjs'");
            Assert.AreEqual("export const jolt = true;", File.ReadAllText(generatedModule));
        }
        Assert.IsTrue(ModuleWriter.Write(rootAssembly, workspace.Output, manifestPath, []).IsSuccess);
        Assert.AreEqual("export const jolt = true;", File.ReadAllText(generatedModule));
    }

    [TestMethod]
    [DataRow("missing.js")]
    [DataRow("../app.js")]
    [DataRow("/app.js")]
    public async Task ExecuteAsync_InvalidBrowserEntry_FailsBeforeWriting(string entry)
    {
        using var workspace = new Workspace();
        var assembly = CompileCatalog(workspace.Root);
        var result = await new EmitPipeline().ExecuteAsync(CreateOptions(workspace, assembly, [entry]));

        Assert.IsFalse(result.IsSuccess);
        StringAssert.Contains(result.Error, "failed during 'collect modules'");
        Assert.IsFalse(Directory.Exists(workspace.Output));
    }

    [TestMethod]
    public async Task ExecuteAsync_ExplicitRoot_ReleaseKeepsEditorInLazyChunk()
    {
        using var workspace = new Workspace();
        var assembly = CompileCatalog(workspace.Root);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var result = await new EmitPipeline().ExecuteAsync(
            CreateOptions(workspace, assembly, ["app.js"]) with
            {
                Mode = BuildMode.Production,
            }, timeout.Token);

        Assert.IsTrue(result.IsSuccess, result.Error);
        Assert.AreEqual("export * from \"./app.js\";\n", File.ReadAllText(Path.Combine(workspace.Output, "entry.js")));
        var manifest = ManifestModel.TryLoad(Path.Combine(workspace.Root, "manifest.json"))!;
        CollectionAssert.AreEqual(new[] { "app.js" }, manifest.Entries.ToArray());
        Assert.HasCount(3, manifest.Modules);
        Assert.IsTrue(File.Exists(Path.Combine(workspace.Output, "pages", "editor.js")));
        var bundledEntry = File.ReadAllText(Path.Combine(workspace.Output, "dist", "bundle.js"));
        StringAssert.Contains(bundledEntry, "import(");
        Assert.IsFalse(bundledEntry.Contains("LAZY_EDITOR_SENTINEL", StringComparison.Ordinal));
        var chunks = Directory.GetFiles(Path.Combine(workspace.Output, "dist"), "*.js", SearchOption.AllDirectories);
        Assert.IsTrue(chunks.Any(path => File.ReadAllText(path).Contains("LAZY_EDITOR_SENTINEL", StringComparison.Ordinal)));
        Assert.IsFalse(chunks.Any(path => File.ReadAllText(path).Contains("UNUSED_MODULE_SENTINEL", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task ExecuteAsync_ExplicitRoot_StillChecksUnreferencedAuthoredModules()
    {
        using var workspace = new Workspace();
        var assembly = CompileCatalog(workspace.Root, unusedContent: "import './missing-authored.js';");
        Directory.CreateDirectory(workspace.Output);
        File.WriteAllText(Path.Combine(workspace.Output, "package.json"), """{"type":"module","scripts":{"build":"vite build"},"devDependencies":{"vite":"8.3.0"}}""");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var result = await new EmitPipeline().ExecuteAsync(
            CreateOptions(workspace, assembly, ["app.js"]), timeout.Token);

        Assert.IsFalse(result.IsSuccess);
        StringAssert.Contains(result.Error, "failed during 'restore/check packages'");
        StringAssert.Contains(result.Error, "missing-authored.js");
        Assert.AreEqual("export * from \"./app.js\";\n", File.ReadAllText(Path.Combine(workspace.Output, "entry.js")));
    }

    [TestMethod]
    public async Task ExecuteAsync_SsrRequiresRendererAndRetainsBrowserPackageImports()
    {
        using var workspace = new Workspace();
        var assembly = CompileCatalog(workspace.Root, browserImport: "widget");
        var packages = Path.Combine(workspace.Root, "package.json");
        File.WriteAllText(packages, """{"dependencies":{"vue":"3","widget":"1"}}""");
        var options = CreateOptions(workspace, assembly, ["app.js"]) with
        {
            SourceRoot = workspace.Root, EnableSsr = true, BundlerHandoff = true
        };

        var missingRenderer = await new EmitPipeline().ExecuteAsync(options);
        Assert.IsFalse(missingRenderer.IsSuccess);
        StringAssert.Contains(missingRenderer.Error, "No library manifest provides: @vue/server-renderer");
        File.WriteAllText(packages, """{"dependencies":{"vue":"3","@vue/server-renderer":"3"}}""");
        var missingBrowser = await new EmitPipeline().ExecuteAsync(options);
        Assert.IsFalse(missingBrowser.IsSuccess);
        StringAssert.Contains(missingBrowser.Error, "No library manifest provides: widget");
        File.WriteAllText(packages, """{"dependencies":{"vue":"3","@vue/server-renderer":"3","widget":"1"}}""");
        var built = await new EmitPipeline().ExecuteAsync(options);
        Assert.IsTrue(built.IsSuccess, built.Error);
        CollectionAssert.AreEqual(new[] { "app.js" }, ManifestModel.TryLoad(options.ManifestPath)!.Entries.ToArray());
    }

    [TestMethod]
    public void ProjectEntryWriter_ExplicitBrowserRoot_PreservesHydrationAndSsrRoots()
    {
        using var workspace = new Workspace();
        ProjectEntryWriter.Write(workspace.Output, ["app.js"], enableSsr: true,
            hydrationRoots: ["pages/editor.js", "pages/home.js"]);

        foreach (var name in new[] { ProjectEntryWriter.HydrationEntryFileName, ProjectEntryWriter.SsrBundleSourceFileName })
        {
            var content = File.ReadAllText(Path.Combine(workspace.Output, name));
            StringAssert.Contains(content, "\"pages/editor.js\": () => import(\"./pages/editor.js\")");
            StringAssert.Contains(content, "\"pages/home.js\": () => import(\"./pages/home.js\")");
            Assert.IsFalse(content.Contains("\"app.js\": () => import", StringComparison.Ordinal));
        }
    }

    private static EmitOptions CreateOptions(Workspace workspace, string assembly, IReadOnlyList<string> entries)
        => new(assembly, [], workspace.Output, Path.Combine(workspace.Root, "manifest.json"),
            BuildMode.Development, null, [], EnableSsr: false, BrowserEntries: entries,
            PnpmStoreDirectory: Path.Combine(RepositoryTemp.Root, "nodeapi-store"));

    private static ModuleRecord CreateModule(string assembly, string assemblyName, string path, string content)
        => new(assembly, assemblyName, path, path, path, content, ArtifactHash.ComputeSha256(content));

    private static string CompileCatalog(string directory, string unusedContent = "export const unused = 'UNUSED_MODULE_SENTINEL';",
        string assemblyName = "BrowserEntryHost", string? dependency = null, string? facade = null, string? browserImport = null)
    {
        var declarations = new[]
        {
            (Path: "app.js", Content: "export const openEditor = () => import('./pages/editor.js');"),
            (Path: "pages/editor.js", Content: "export const editor = 'LAZY_EDITOR_SENTINEL';"),
            (Path: "unused.js", Content: unusedContent)
        }.Select(module => $"new Module({Literal(assemblyName == "BrowserEntryHost" ? module.Path : assemblyName + "/" + module.Path)}, {Literal(module.Content)}, {Literal(ArtifactHash.ComputeSha256(module.Content))})");
        var metadata = dependency is null ? "" :
            $"[assembly: System.Reflection.AssemblyMetadata(\"Jazor.Npm.PackageDependency:widget\", {Literal(dependency)})]";
        var facadeReference = facade is null ? "" : "public static Facade? Reference => null;";
        browserImport ??= dependency is not null || facade is not null ? "widget" : null;
        var packageImports = browserImport is null ? "new string[0]" : $"new[] {{ {Literal(browserImport)} }}";
        var source = $$"""
            {{metadata}}
            namespace Jazor.Generated;
            internal static class ModuleCatalog
            {
                internal const int SchemaVersion = 2;
                internal const string AssemblyName = {{Literal(assemblyName)}};
                {{facadeReference}}
                internal static System.Collections.IEnumerable GetModules() => new object[] { {{string.Join(",", declarations)}} };
                private sealed class Module(string path, string content, string hash)
                {
                    public string Id => path;
                    public string TypeName => path;
                    public string RelativePath => path;
                    public string Content => content;
                    public string Hash => hash;
                    public string[] Dependencies => new string[0];
                    public string[] PackageImports => {{packageImports}};
                }
            }
            """;
        return CompileAssembly(directory, assemblyName, source, facade);
    }

    private static string CompileAssembly(string directory, string assemblyName, string source, string? reference = null)
    {
        var references = Net110.References.All.Cast<MetadataReference>();
        if (reference is not null)
            references = references.Append(MetadataReference.CreateFromFile(reference));
        var compilation = CSharpCompilation.Create(assemblyName,
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview))],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var assembly = Path.Combine(directory, assemblyName + ".dll");
        using var stream = File.Create(assembly);
        var result = compilation.Emit(stream);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return assembly;
    }

    private static string Literal(string value) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(value, quote: true);

    private sealed class Workspace : IDisposable
    {
        public Workspace()
        {
            Root = Path.Combine(RepositoryTemp.Root, "Jazor.EmitTest", "browser-entry", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }
        public string Root { get; }
        public string Output => Path.Combine(Root, "project");
        public void Dispose()
        {
            // Emit's collectible load context must release temporary catalog assemblies first.
            for (var attempt = 0; attempt < 10; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }
            Directory.Delete(Root, recursive: true);
        }
    }
}
