using Jazor.Compiler;

namespace Jazor.CompilerTest;

public sealed partial class ReleaseControlFlowCoverageTests
{
    [TestMethod]
    public async Task GenericPattern_NullAndReadonlyAliasUseBoundStaticType()
    {
        await AssertJavaScriptAsync("""
            private static bool Accept<T>(T value) where T : class
            {
                T alias = value;
                return alias is T && ((object)null is not T) && default(T) is not T;
            }
            public static bool Run(bool exists) => Accept(exists ? "value" : null);
            """, """
            assert.equal(Run(true), true);
            assert.equal(Run(false), false);
            """);
    }

    [TestMethod]
    public async Task GenericPattern_NestedMemberUsesItsOwnInputAndPreservesEvaluationCount()
    {
        await AssertJavaScriptAsync("""
            private static int reads;
            public sealed class Box<T> where T : class
            {
                private readonly T value;
                public Box(T value) => this.value = value;
                public T Value { get { reads++; return value; } }
            }
            private static bool Match<T>(Box<T> box) where T : class => box is { Value: T };
            public static int Run(int kind)
            {
                reads = 0;
                Box<string> box = kind == 0 ? null : new Box<string>(kind == 1 ? null : "value");
                return (Match(box) ? 10 : 0) + reads;
            }
            """, """
            assert.equal(Run(0), 0);
            assert.equal(Run(1), 1);
            assert.equal(Run(2), 11);
            """);
    }

    [TestMethod]
    public async Task GenericRuntimeCast_NestedOpaqueMemberHasNoStaticWitness()
    {
        var converter = CreateConverter("""
            public sealed class Box { public object Value => "value"; }
            private static bool Match<T>(Box box) where T : class => box is { Value: T };
            public static bool Run() => Match<string>(new Box());
            """, out var model);
        var diagnostic = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        Assert.Contains("Use a value statically assignable", diagnostic.Message);
        Assert.AreEqual("T", model.SyntaxTree.GetText().ToString(diagnostic.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task NominalPattern_ReferenceCastPreservesOnlyCompatibleObjects()
    {
        await AssertJavaScriptAsync("""
            public class Parent { }
            public sealed class Child : Parent { }
            private static bool Matches(object input)
            {
                Parent parent = input as Parent;
                Child child = parent as Child;
                return child is Child;
            }
            public static bool Run(int kind) => Matches(kind == 0 ? new Child() : kind == 1 ? new Parent() : null);
            """, """
            assert.equal(Run(0), true);
            assert.equal(Run(1), false);
            assert.equal(Run(2), false);
            """);
    }

    [TestMethod]
    public async Task InterfacePattern_DoesNotFoldOpenArrayArgumentToFalse()
    {
        var converter = CreateConverter("""
            public interface ITag<T> { }
            public sealed class Tagged<T> : ITag<T[]> { }
            private static bool Matches<T>() => (object)new Tagged<T>() is ITag<int[]>;
            public static bool Run() => Matches<int>();
            """, out var model);
        var diagnostic = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        Assert.Contains("Cannot prove interface compatibility", diagnostic.Message);
        Assert.Contains("ITag<int[]>", model.SyntaxTree.GetText().ToString(diagnostic.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task PatternSwitch_WithoutDefaultPreservesFallThrough()
    {
        await AssertJavaScriptAsync("""
            public static int Run(int input)
            {
                switch (input)
                {
                    case > 5: return 7;
                    case < 0: return 9;
                }
                return input;
            }
            """, """
            assert.equal(Run(6), 7);
            assert.equal(Run(-1), 9);
            assert.equal(Run(5), 5);
            """);
    }
}
