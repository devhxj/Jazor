using Basic.Reference.Assemblies;
using ECMAScript;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Jazor.EmitTest;

[TestClass]
public sealed class ConstrainedOperatorAnalyzerTests
{
    [TestMethod]
    public async Task Analyze_ConstrainedAddition_AllowsClosedCallsAndForwardingButReportsOpenAndEscapingUses()
    {
        const string source = """
            using System;
            using System.Numerics;
            using ECMAScript;
            [ECMAScriptModule("generic.mjs")]
            public static class Generic
            {
                private static T Add<T>(T a, T b) where T : IAdditionOperators<T, T, T> => checked(a + b);
                private static T Forward<T>(T a, T b) where T : IAdditionOperators<T, T, T> => Add(a, b);
                private static T Identity<T>(T value) where T : IAdditionOperators<T, T, T> => value;
                public static Func<int, int> IdentityGroup() => Identity<int>;
                public static int Closed() => Forward(1, 2);
                public static T Open<T>(T a, T b) where T : IAdditionOperators<T, T, T> => Add(a, b);
                public static T PublicOperator<T>(T a, T b) where T : IAdditionOperators<T, T, T> => a + b;
                public static Func<int, int, int> Escape() => Add<int>;
                private static T Zero<T>() => default(T);
                private static T ForwardDefault<T>() => Zero<T>();
                public static int ClosedDefault() => ForwardDefault<int>();
                public static T OpenDefault<T>() => ForwardDefault<T>();
                public static Func<int> DefaultGroup() => Zero<int>;
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, path: "generic.cs");
        var compilation = CSharpCompilation.Create("Generic", [tree],
            Net110.References.All.Cast<MetadataReference>().Append(
                MetadataReference.CreateFromFile(typeof(ECMAScriptModuleAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(d => d.ToString())));

        var diagnostics = await compilation.WithAnalyzers([new Jazor.Analyzer.Analyzer()]).GetAnalyzerDiagnosticsAsync();
        var ordered = diagnostics.OrderBy(d => d.Location.SourceSpan.Start).ToArray();
        CollectionAssert.AreEqual(new[] { "Add(a, b)", "a + b", "Add<int>", "ForwardDefault<T>()", "Zero<int>" },
            ordered.Select(d => tree.GetText().ToString(d.Location.SourceSpan)).ToArray());
        Assert.Contains("closed type argument", ordered[0].GetMessage());
        Assert.Contains("IAdditionOperators", ordered[1].GetMessage());
        Assert.Contains("require a direct call", ordered[2].GetMessage());
        Assert.Contains("closed type argument", ordered[3].GetMessage());
        Assert.Contains("require a direct call", ordered[4].GetMessage());
    }
}
