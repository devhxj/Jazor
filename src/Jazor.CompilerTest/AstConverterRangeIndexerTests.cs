using Jazor.Compiler;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.ComplierTest;

[TestClass]
public sealed class AstConverterRangeIndexerTests
{
    [TestMethod]
    public async Task ConvertModule_RangeIndexer_DispatchesLiteralAndStoredRangesAndPreservesSliceControls()
    {
        await RunModuleAsync(
            """
            using System;

            public static class TestModule
            {
                public sealed class Buffer
                {
                    public int this[int index] => index + 40;

                    public int this[Range range] => Encode(range.Start) * 100 + Encode(range.End);

                    private static int Encode(Index index) => index.Value + (index.IsFromEnd ? 10 : 0);
                }

                private static Range GetRange() => ^3..5;

                public static int[] ReadRanges(Buffer buffer)
                {
                    Range stored = GetRange();
                    return [buffer[1..^2], buffer[..3], buffer[^2..], buffer[..], buffer[2..4],
                            buffer[(Range)(1..^1)], buffer[stored], buffer[2]];
                }

                public static int[] SliceArray(int[] items) => items[1..^1];
                public static string SliceString(string text) => text[1..^1];
            }
            """,
            """
            import assert from "node:assert/strict";
            import { Buffer, ReadRanges, SliceArray, SliceString } from "./scenario.mjs";

            globalThis.__jazorTest("Range overload receives Index boundaries through the CLR runtime", () => {
                assert.deepEqual(ReadRanges(new Buffer()), [112, 3, 1210, 10, 204, 111, 1305, 42]);
                assert.deepEqual(SliceArray([1, 2, 3, 4]), [2, 3]);
                assert.equal(SliceString("abcd"), "bc");
            });
            """);
    }

    [TestMethod]
    public async Task ConvertModule_RangeIndexerReadAndAssignment_EvaluateReceiverBoundsAndValueOnceInOrder()
    {
        await RunModuleAsync(
            """
            #nullable enable
            using System;

            public static class TestModule
            {
                public sealed class Buffer
                {
                    public int Trace;
                    public int Stored;

                    public int this[Range range]
                    {
                        get
                        {
                            Mark(4);
                            return range.Start.Value * 10 + range.End.Value;
                        }
                        set
                        {
                            Mark(5);
                            value += 1;
                            Stored = range.Start.Value * 100 + range.End.Value * 10 + value;
                        }
                    }

                    public Buffer Receiver()
                    {
                        Mark(1);
                        return this;
                    }

                    public int Mark(int digit)
                    {
                        Trace = Trace * 10 + digit;
                        return digit;
                    }
                }

                public static int[] Read(Buffer buffer)
                {
                    int result = buffer.Receiver()[buffer.Mark(2)..^buffer.Mark(3)];
                    return [buffer.Trace, result];
                }

                public static int[] Write(Buffer buffer)
                {
                    int result = (buffer.Receiver()[buffer.Mark(2)..^buffer.Mark(3)] = buffer.Mark(4));
                    return [buffer.Trace, buffer.Stored, result];
                }

                public static int[] WriteStored(Buffer buffer)
                {
                    Range range = 2..^3;
                    buffer.Receiver()[range] = buffer.Mark(4);
                    return [buffer.Trace, buffer.Stored];
                }

                public static int? ReadConditional(Buffer? receiver, Buffer trace)
                    => receiver?[trace.Mark(2)..^trace.Mark(3)];

                public static int[] Update(Buffer original, Buffer replacement)
                {
                    Buffer receiver = original;
                    Range range = 2..^3;

                    int ChangeTarget()
                    {
                        receiver = replacement;
                        range = 8..9;
                        return original.Mark(6);
                    }

                    int result = (receiver[range] += ChangeTarget());
                    return [original.Trace, original.Stored, replacement.Trace, replacement.Stored, result];
                }
            }
            """,
            """
            import assert from "node:assert/strict";
            import { Buffer, Read, ReadConditional, Update, Write, WriteStored } from "./scenario.mjs";

            globalThis.__jazorTest("Range indexer receiver, boundaries, assignment value and accessor run in order", () => {
                assert.deepEqual(Read(new Buffer()), [1234, 23]);
                assert.deepEqual(Write(new Buffer()), [12345, 235, 4]);
                assert.deepEqual(WriteStored(new Buffer()), [145, 235]);
            });

            globalThis.__jazorTest("conditional Range indexing skips boundaries for a null receiver", () => {
                const trace = new Buffer();
                assert.equal(ReadConditional(null, trace), null);
                assert.equal(trace.Trace, 0);
                assert.equal(ReadConditional(trace, trace), 23);
                assert.equal(trace.Trace, 234);
            });

            globalThis.__jazorTest("compound Range assignment keeps the receiver and range captured before the RHS", () => {
                assert.deepEqual(Update(new Buffer(), new Buffer()), [465, 260, 0, 0, 29]);
            });
            """);
    }

    [TestMethod]
    public async Task ConvertModule_ImplicitIndexAndRange_EvaluateInputsBeforeReadingLength()
    {
        await RunModuleAsync(
            """
            using System;

            public static class TestModule
            {
                public sealed class Buffer
                {
                    public int Trace;

                    public int Length
                    {
                        get { Mark(4); return 8; }
                    }

                    public int this[int index]
                    {
                        get { Mark(5); return index; }
                    }

                    public int Slice(int start, int length)
                    {
                        Mark(5);
                        return start * 10 + length;
                    }

                    public Buffer Receiver()
                    {
                        Mark(1);
                        return this;
                    }

                    public int Mark(int digit)
                    {
                        Trace = Trace * 10 + digit;
                        return digit;
                    }
                }

                public sealed class Boundary
                {
                    public Buffer Buffer;

                    public Boundary(Buffer buffer) => Buffer = buffer;

                    public static implicit operator Index(Boundary value) => ^value.Buffer.Mark(2);
                }

                public static int[] ReadIndex(Buffer buffer)
                {
                    int result = buffer.Receiver()[^buffer.Mark(2)];
                    return [buffer.Trace, result];
                }

                public static int[] ReadRange(Buffer buffer)
                {
                    int result = buffer.Receiver()[^buffer.Mark(3)..^buffer.Mark(2)];
                    return [buffer.Trace, result];
                }

                public static int[] ReadFromStartRange(Buffer buffer)
                {
                    int result = buffer.Receiver()[buffer.Mark(2)..buffer.Mark(3)];
                    return [buffer.Trace, result];
                }

                public static int[] ReadCastIndex(Buffer buffer)
                {
                    int result = buffer.Receiver()[(Index)(Index)(^buffer.Mark(2))];
                    return [buffer.Trace, result];
                }

                public static int[] ReadCastRange(Buffer buffer)
                {
                    int result = buffer.Receiver()[(Range)(Range)((Index)buffer.Mark(2)..(Index)(^buffer.Mark(3)))];
                    return [buffer.Trace, result];
                }

                public static int[] ReadConvertedRange(Buffer buffer)
                {
                    int result = buffer.Receiver()[new Boundary(buffer)..^buffer.Mark(1)];
                    return [buffer.Trace, result];
                }
            }
            """,
            """
            import assert from "node:assert/strict";
            import { Buffer, ReadCastIndex, ReadCastRange, ReadConvertedRange, ReadFromStartRange, ReadIndex, ReadRange } from "./scenario.mjs";

            globalThis.__jazorTest("implicit Index and Range evaluate receiver, bounds, then length", () => {
                assert.deepEqual(ReadIndex(new Buffer()), [1245, 6]);
                assert.deepEqual(ReadRange(new Buffer()), [13245, 51]);
                assert.deepEqual(ReadFromStartRange(new Buffer()), [1235, 21]);
                assert.deepEqual(ReadCastIndex(new Buffer()), [1245, 6]);
                assert.deepEqual(ReadCastRange(new Buffer()), [12345, 23]);
                assert.deepEqual(ReadConvertedRange(new Buffer()), [12145, 61]);
            });
            """);
    }

    internal static async Task RunModuleAsync(string source, string test)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, path: "RangeIndexer.cs");
        var compilation = CSharpCompilation.Create(
            "RangeIndexerTests",
            [tree],
            TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(static diagnostic => diagnostic.ToString())));

        var type = compilation.GetTypeByMetadataName("TestModule");
        Assert.IsNotNull(type);
        var module = await new AstConverter(type, compilation.GetSemanticModel(tree)).Convert();
        Assert.IsNotNull(module);

        var root = RepositoryTemp.CreateDirectory("jazor-range-indexer-");
        try
        {
            await SemanticWalkerEnumerableElementAtTests.MaterializeRuntimeCatalogAsync(root);
            var testPath = Path.Combine(root, "scenario.test.mjs");
            await File.WriteAllTextAsync(Path.Combine(root, "scenario.mjs"), module.ToKnRECMAScript());
            await File.WriteAllTextAsync(testPath, test);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
