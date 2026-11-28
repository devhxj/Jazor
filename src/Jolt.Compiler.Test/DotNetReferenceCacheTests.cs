using Jolt.Project;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jolt.Compiler.Test;

[TestClass]
public sealed class DotNetReferenceCacheTests
{
    [TestMethod]
    public async Task LoadSources_RefreshesEqualSizeReferenceWithUnchangedTimestamp()
    {
        var project = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "jolt-reference-" + Guid.NewGuid()));
        try
        {
            var projectPath = Path.Combine(project.FullName, "App.csproj");
            await File.WriteAllTextAsync(projectPath, """<Project Sdk="Microsoft.NET.Sdk" />""");
            var referencePath = Path.Combine(project.FullName, "Fixture.Dependency.dll");
            var context = project.CreateSubdirectory(".jazor");
            await File.WriteAllLinesAsync(Path.Combine(context.FullName, "project.inputs"),
                [$"project|{projectPath}", $"reference|{referencePath}"]);

            var original = EmitReference("First");
            var replacement = EmitReference("Other");
            Assert.AreEqual(original.Length, replacement.Length, "The replacement must keep the original PE length.");
            await File.WriteAllBytesAsync(referencePath, original);
            var timestamp = File.GetLastWriteTimeUtc(referencePath);
            var firstReference = await LoadReference();
            Assert.AreEqual("First", ReadTypeName(firstReference));
            Assert.AreSame(firstReference, await LoadReference());

            var pending = Path.Combine(project.FullName, "pending.dll");
            await File.WriteAllBytesAsync(pending, replacement);
            File.SetLastWriteTimeUtc(pending, timestamp);
            File.Move(pending, referencePath, overwrite: true);
            Assert.AreEqual(timestamp, File.GetLastWriteTimeUtc(referencePath));

            var currentReference = await LoadReference();
            Assert.AreEqual("Other", ReadTypeName(currentReference));
            Assert.AreEqual("First", ReadTypeName(firstReference));
            Assert.AreSame(currentReference, await LoadReference());

            async Task<MetadataReference> LoadReference() =>
                (await JoltProjectLoader.LoadSourcesAsync(project.FullName, null, CancellationToken.None)).Options.References!.Single();
        }
        finally
        {
            project.Delete(recursive: true);
        }
    }

    private static readonly MetadataReference Framework = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);

    private static byte[] EmitReference(string typeName)
    {
        var compilation = CSharpCompilation.Create("Fixture.Dependency", [CSharpSyntaxTree.ParseText($"namespace Fixture; public sealed class {typeName} {{ }}")],
            [Framework], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return image.ToArray();
    }

    private static string ReadTypeName(MetadataReference reference) =>
        CSharpCompilation.Create("Consumer", references: [Framework, reference]).GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly
            ? assembly.GlobalNamespace.GetNamespaceMembers().Single(ns => ns.Name == "Fixture").GetTypeMembers().Single().Name
            : throw new InvalidOperationException("The loader did not bind the reference as an assembly.");
}
