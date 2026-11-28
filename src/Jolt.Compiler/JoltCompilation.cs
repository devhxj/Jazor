using System.Security.Cryptography;
using System.Text.Json;
using Jazor.Npm;
using Jolt.Npm;
using Jolt.Syntax;
using Jazor.Common.SourceMaps;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Jolt.Compiler;

public sealed record JoltSource(string Path, string Content);

public sealed record JoltCompileOptions(
    string RootNamespace = "App",
    IReadOnlyList<NpmVueComponent>? NpmComponents = null,
    IReadOnlyList<MetadataReference>? References = null)
{
    public IReadOnlyList<NpmValueExport> NpmValues { get; init; } = [];
    public IReadOnlyList<JoltSource> CSharpSources { get; init; } = [];
    internal IReadOnlyList<JoltSource> ProjectSources { get; init; } = [];
    internal IReadOnlyList<string> ProjectDefines { get; init; } = [];
    public IReadOnlyList<NpmVueComponent> VueComponents { get; init; } = [];
    public string VueSourceRootRelative { get; init; } = ".";
    public bool Router { get; init; }

    internal string Fingerprint(IReadOnlyList<JoltSource> sources) =>
        Fingerprint(OptionsFingerprint(), sources);

    internal static string Fingerprint(string optionsFingerprint, IReadOnlyList<JoltSource> sources) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { optionsFingerprint, sources })));

    internal string OptionsFingerprint()
    {
        // 使用 Roslyn 实际绑定的模块版本。引用路径和修改时间都不能代表程序集内容。
        var references = JoltProjectCompiler.PlatformReferences.Value.AddRange(References ?? [])
            .Cast<PortableExecutableReference>().SelectMany(reference =>
                ((AssemblyMetadata)reference.GetMetadata()).GetModules().Select(module => new { Version = module.GetModuleVersionId(), reference.Properties.Aliases, reference.Properties.EmbedInteropTypes }));
        var inputs = JsonSerializer.SerializeToUtf8Bytes(new
        {
            RootNamespace, Router, VueSourceRootRelative,
            CSharpSources, ProjectSources, ProjectDefines, references,
            NpmComponents, NpmValues, VueComponents,
            Compiler = typeof(JoltProjectCompiler).Module.ModuleVersionId,
            Emitter = typeof(Jazor.Compiler.AstConverter).Module.ModuleVersionId,
        });
        return Convert.ToHexString(SHA256.HashData(inputs));
    }
}

public sealed record JoltModule(string Name, string Path, string Content, string SourceMap)
{
    public IReadOnlyList<string> ClrImports { get; init; } = [];
    public IReadOnlyList<string> LocalVueImports { get; init; } = [];
    public string? ScopedCss { get; init; }
    public string TypeScriptDeclaration { get; init; } = "";
    internal string? TypeScriptSourceMap { get; init; }

    public string? CreateTypeScriptSourceMap(string declarationFileName, string relativeSourcePath)
    {
        if (TypeScriptSourceMap is not { } encodedMap)
            return null;
        return RelocateDeclarationMap(encodedMap, declarationFileName, relativeSourcePath.Replace('\\', '/'));
    }

    internal static string RelocateDeclarationMap(string encodedMap, string fileName, string sourcePath)
    {
        var map = new SourceMapReader().Read(encodedMap);
        return new SourceMapWriter().Write(map with
        {
            File = fileName,
            Sources = [map.Sources[0] with { Path = sourcePath }],
        });
    }
}

public sealed record JoltCompileResult(IReadOnlyList<JoltModule> Modules, IReadOnlyList<Diagnostic> Diagnostics)
{
    public const string RouterModulePath = "_routes.mjs";
    public string? RouterModule { get; init; }
}

public sealed record JoltProjectionSpan(TextSpan Source, TextSpan Generated);

public sealed record JoltLocalProperty(string Name, string? Type, bool Required, TextSpan? Source)
{
    internal string? DocumentationXml { get; init; }
}
public sealed record JoltLocalModel(string Property, string Type);
public enum JoltMarkupKind { Component, Property, Slot }
public sealed record JoltMarkupSymbol(string ComponentPath, JoltMarkupKind Kind, string Name = "");
public sealed record JoltMarkupBinding(JoltMarkupSymbol Symbol, TextSpan Span, bool IsDeclaration = false);

public sealed record JoltLocalComponent(string Name, string Path, IReadOnlyList<JoltLocalProperty> Properties, IReadOnlyList<string> Slots)
{
    public string Namespace { get; init; } = "";
    public bool HasReferenceContract { get; init; }
    public IReadOnlyList<JoltLocalModel> Models { get; init; } = [];
}

public sealed record JoltProjectedDocument(
    JoltDocument Document,
    SemanticModel SemanticModel,
    IReadOnlyList<JoltProjectionSpan> Spans,
    IReadOnlyList<JoltLocalComponent> LocalComponents)
{
    public IReadOnlyList<JoltMarkupBinding> MarkupBindings { get; init; } = [];
    public IReadOnlyList<string> Imports { get; init; } = [];
    public IReadOnlyList<NpmVueComponent> VueComponents { get; init; } = [];
    public IReadOnlyDictionary<(string Scope, string Member), (string Path, TextSpan Span)> SlotMemberOrigins { get; init; }
        = new Dictionary<(string, string), (string, TextSpan)>();
    public IReadOnlyDictionary<(string Scope, string Member), NpmDefinition> ExternalSlotMemberOrigins { get; init; }
        = new Dictionary<(string, string), NpmDefinition>();
}

public sealed record JoltAnalysis(IReadOnlyList<JoltProjectedDocument> Documents, IReadOnlyList<Diagnostic> Diagnostics)
{
    public IReadOnlyList<JoltLocalComponent> LocalComponents { get; init; } = [];
    public IReadOnlyDictionary<ISymbol, NpmDefinition> NpmValueDefinitions { get; init; }
        = new Dictionary<ISymbol, NpmDefinition>(SymbolEqualityComparer.Default);
}
