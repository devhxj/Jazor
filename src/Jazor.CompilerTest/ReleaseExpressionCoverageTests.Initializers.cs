namespace Jazor.CompilerTest;

public sealed partial class ReleaseExpressionCoverageTests
{
    [TestMethod]
    public Task NestedListInitializer_UsesMappedAddOnTheOriginalList() => AssertMatchesClrAsync("""
        using System.Collections.Generic;

        public static class Subject
        {
            private sealed class Collection
            {
                public List<int> Values { get; } = new() { 4 };
            }

            public static string Run()
            {
                var collection = new Collection { Values = { 7, 9 } };
                return $"{collection.Values.Count}:{collection.Values[0]},{collection.Values[1]},{collection.Values[2]}";
            }
        }
        """);
}
