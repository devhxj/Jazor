namespace Jazor.CompilerTest;

public sealed partial class ReleaseExpressionCoverageTests
{
    [TestMethod]
    public Task ModuleAndInheritedProperties_PreserveStorageAndExpressionBodyConversions() => AssertMatchesClrAsync("""
        public static class Subject
        {
            private static int _values, _next = 3;
            public static int Auto { get; set; } = 4;
            public static int Backed { get => field; set => field = value + 1; } = 6;
            public static int Expression => _values + _next + Auto + Backed;

            private class Base
            {
                public virtual int Value { get; set; } = 2;
                public virtual long Converted => Value;
            }

            private sealed class Derived : Base
            {
                public override int Value
                {
                    get => base.Value + 1;
                    set => base.Value = value + 2;
                }
            }

            public static string Run()
            {
                _values = 5;
                Auto = 7;
                Backed = 8;
                Base value = new Derived();
                value.Value = 10;
                return $"{Expression}:{value.Value}:{value.Converted + 1L}";
            }
        }
        """);
}
