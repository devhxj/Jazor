namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    public Task SourceBinaryOperators_CallBoundMethodsInOperandOrder()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(60, """
            public static class M
            {
                public sealed class C
                {
                    public int Value;
                    public static C operator +(C a, C b) { trace += "+"; return new C { Value = a.Value + b.Value }; }
                    public static bool operator <(C a, C b) { trace += "<"; return a.Value < b.Value; }
                    public static bool operator >(C a, C b) { trace += ">"; return a.Value > b.Value; }
                    public static bool operator ==(C a, C b) { trace += "="; return a.Value == b.Value; }
                    public static bool operator !=(C a, C b) { trace += "!"; return a.Value != b.Value; }
                }

                private static string trace = "";
                private static C Read(int n) { trace += n.ToString(); return new C { Value = n }; }

                public static string Run()
                {
                    C total = Read(1) + Read(2);
                    if (Read(4) < Read(5) && total == Read(3) && Read(6) > Read(5) && total != Read(4))
                        return trace;
                    return "";
                }
            }
            """, null, Expected: "\"12+45<3=65>4!\""));

    [TestMethod]
    public Task SourceUnaryOperators_CallEachBodyOnce()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(61, """
            public static class M
            {
                public sealed class C
                {
                    public static int operator +(C a) { trace += "+"; return 1; }
                    public static int operator -(C a) { trace += "-"; return 2; }
                    public static int operator !(C a) { trace += "!"; return 3; }
                    public static int operator ~(C a) { trace += "~"; return 4; }
                }

                private static string trace = "";
                private static C Read() { trace += "r"; return new C(); }

                public static string Run()
                {
                    int sum = +Read() + -Read() + !Read() + ~Read();
                    return trace + sum.ToString();
                }
            }
            """, null, Expected: "\"r+r-r!r~10\""));

    [TestMethod]
    public Task SourceConversions_BindReturnTypeOverloadsAndPreserveNullAndExceptions()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(62, """
            #nullable enable
            public static class M
            {
                public sealed class C
                {
                    public int Value;
                    public static implicit operator C(int value) { trace += "i"; return new C { Value = value }; }
                    public static explicit operator int(C? value) { trace += "x"; return value?.Value ?? 2; }
                    public static explicit operator string?(C? value)
                    {
                        trace += "s";
                        if (value is null) return null;
                        throw new System.Exception("conversion failed");
                    }
                }

                private static string trace = "";
                private static int Read() { trace += "r"; return 7; }

                public static string Run()
                {
                    C data = Read();
                    C? missing = null;
                    if ((int)data != 7 || (string?)missing is not null || (int)missing != 2) return "";
                    try { _ = (string?)data; }
                    catch (System.Exception error) { return trace + error.Message; }
                    return "";
                }
            }
            """, null, Expected: "\"rixsxsconversion failed\""));
}
