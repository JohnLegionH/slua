// Copyright (c) 2026 Legion Builds
// Licensed under the MIT License; see LICENSE.txt in the repository root.
using System.Text;
using SluaHost;
using Xunit;

namespace SluaHost.Tests;

/// <summary>
/// The list given to <c>slua_set_host_functions</c> may also hold <c>const integer NAME = value</c> lines. The name is then a
/// constant for SLua and LSL scripts as the runtime's own constants are. A script that uses the name for something of its own
/// keeps its own value (SLua) or is refused (LSL); it never gets the host's value in place of its own.
/// The list is process-wide, so these tests share the collection of the other process-wide settings.
/// </summary>
[Collection("engine identity")]
public sealed class HostConstantsTests : IDisposable
{
    const string One = "const integer HOST_NUMBER = 1234";

    public void Dispose() => Host.SetHostFunctions(null);

    static byte[] Compiled(string source, bool lsl)
    {
        try { return Host.Compile(source, lsl); }
        catch (SluaException e) { Assert.Fail("did not compile: " + e.Message); throw; }
    }

    static SluaException Refused(string list) => Assert.Throws<SluaException>(() => Host.SetHostFunctions(list));

    static void Says(string source, bool lsl, string expected)
    {
        using var rig = new V4Rig();
        using var s = rig.Fresh(Compiled(source, lsl));
        s.Start();
        rig.StepUntilLines(s, l => l.Contains("OwnerSay str:" + expected));
    }

    static string Lsl(string body) => "default { state_entry() { " + body + " } }";

    // ---- the value ----

    [Theory]
    [InlineData("1234", "1234")]
    [InlineData("-7", "-7")]
    [InlineData("0x1F", "31")]
    [InlineData("0", "0")]
    [InlineData("-2147483648", "-2147483648")]
    [InlineData("0xFFFFFFFF", "-1")]
    public void Lsl_AHostConstantHasItsValue(string written, string value)
    {
        Host.SetHostFunctions("const integer HOST_NUMBER = " + written);
        Says(Lsl("llOwnerSay((string)HOST_NUMBER);"), true, value);
    }

    [Theory]
    [InlineData("1234", "1234")]
    [InlineData("-7", "-7")]
    [InlineData("0x1F", "31")]
    public void Slua_AHostConstantHasItsValue(string written, string value)
    {
        Host.SetHostFunctions("const integer HOST_NUMBER = " + written);
        Says("ll.OwnerSay(tostring(HOST_NUMBER))", false, value);
    }

    [Fact]
    public void Slua_TheEnvironmentHoldsAHostConstantAsAGlobal()
    {
        // Compiled with no list, so the name is read from the environment when the script runs.
        byte[] asset = Compiled("ll.OwnerSay(tostring(HOST_NUMBER))", false);
        Host.SetHostFunctions(One);

        using var rig = new V4Rig();
        using var s = rig.Fresh(asset);
        s.Start();
        rig.StepUntilLines(s, l => l.Contains("OwnerSay str:1234"));
    }

    // ---- folded like a built-in one ----

    [Theory]
    [InlineData("local a = HOST_NUMBER + 1 ll.OwnerSay(tostring(a))", false)]
    [InlineData("default { state_entry() { llOwnerSay((string)(HOST_NUMBER + 1)); } }", true)]
    public void AHostConstantIsFoldedAsABuiltInOneIs(string source, bool lsl)
    {
        Host.SetHostFunctions(One);

        Assert.DoesNotContain("HOST_NUMBER", Encoding.Latin1.GetString(Compiled(source, lsl)));
        Assert.DoesNotContain("STATUS_PHYSICS", Encoding.Latin1.GetString(Compiled(source.Replace("HOST_NUMBER", "STATUS_PHYSICS"), lsl)));
        Says(source, lsl, "1235");
    }

    // ---- names the runtime already has ----

    [Theory]
    [InlineData("const integer STATUS_PHYSICS = 1")]
    [InlineData("const integer STATUS_PHYSICS = 0x1")]
    [InlineData("const integer TRUE = 1")]
    public void List_ARuntimeConstantWithItsOwnValueIsIgnored(string line)
    {
        Host.SetHostFunctions(line + "\n" + One);

        Says(Lsl("llOwnerSay((string)STATUS_PHYSICS + \" \" + (string)TRUE + \" \" + (string)HOST_NUMBER);"), true, "1 1 1234");

        Host.SetHostFunctions(null);
        Assert.NotEmpty(Compiled(Lsl("llOwnerSay((string)STATUS_PHYSICS);"), true));
    }

    [Theory]
    [InlineData("STATUS_PHYSICS", "2")]
    [InlineData("TRUE", "0")]
    [InlineData("PI", "3")]
    [InlineData("NULL_KEY", "0")]
    [InlineData("llSay", "1")]
    [InlineData("touch_start", "1")]
    [InlineData("print", "1")]
    [InlineData("vector", "1")]
    [InlineData("ll", "1")]
    [InlineData("LLEvents", "1")]
    [InlineData("ossl", "1")]
    [InlineData("iw", "1")]
    [InlineData("bot", "1")]
    public void List_ARuntimeNameWithAnotherValueIsRefusedByName(string name, string value)
    {
        var e = Refused(One + "\nconst integer " + name + " = " + value);

        Assert.Equal(-3, e.Code);
        Assert.Contains(name + " is already defined by the runtime", e.Message);
    }

    // ---- lines that are refused ----

    [Theory]
    [InlineData("const integer OTHER")]
    [InlineData("const integer OTHER =")]
    [InlineData("const integer OTHER = 1 2")]
    [InlineData("const integer OTHER = 1;")]
    [InlineData("const integer OTHER = one")]
    [InlineData("const integer OTHER = 1.5")]
    [InlineData("const integer OTHER = 0x")]
    [InlineData("const integer OTHER = 4294967296")]
    [InlineData("const integer OTHER = -2147483649")]
    [InlineData("const integer OTHER = 0x100000000")]
    [InlineData("const float OTHER = 1")]
    [InlineData("const integer 9OTHER = 1")]
    [InlineData("const integer = 1")]
    [InlineData("const")]
    public void List_AMalformedConstantLineIsRefusedWithItsNumber(string bad)
    {
        var e = Refused(One + "\n" + bad);

        Assert.Equal(-3, e.Code);
        Assert.Contains("line 2: ", e.Message);
    }

    [Fact]
    public void List_ANameListedTwiceWithTwoValuesIsRefusedAndWithOneValueIsAccepted()
    {
        Assert.Contains("line 2: ", Refused(One + "\nconst integer HOST_NUMBER = 5").Message);

        Host.SetHostFunctions(One + "\n" + One);
        Says(Lsl("llOwnerSay((string)HOST_NUMBER);"), true, "1234");
    }

    [Theory]
    [InlineData("integer osThing( integer n )\nconst integer osThing = 1")]
    [InlineData("const integer osThing = 1\ninteger osThing( integer n )")]
    public void List_ANameThatIsBothAFunctionAndAConstantIsRefused(string list)
    {
        Assert.Contains("line 2: ", Refused(list).Message);
    }

    [Theory]
    [InlineData("const integer OTHER = x")]
    [InlineData("const integer PI = 3")]
    [InlineData("integer llAbs( integer n )")]
    public void List_ARefusedListLeavesTheEarlierOneAsItWas(string bad)
    {
        Host.SetHostFunctions(One + "\ninteger osAddOne( integer n )");

        Refused("const integer NEWER = 1\n" + bad);

        Assert.NotEmpty(Compiled(Lsl("llOwnerSay((string)osAddOne(HOST_NUMBER));"), true));
        Says("ll.OwnerSay(tostring(HOST_NUMBER))", false, "1234");
        Assert.Throws<SluaException>(() => Host.Compile(Lsl("llOwnerSay((string)NEWER);"), true));
    }

    // ---- setting the list again ----

    [Fact]
    public void List_SettingItTwiceReplacesTheConstants()
    {
        Host.SetHostFunctions(One);
        Host.SetHostFunctions(One);
        Says(Lsl("llOwnerSay((string)HOST_NUMBER);"), true, "1234");

        Host.SetHostFunctions("const integer HOST_NUMBER = 5\nconst integer HOST_OTHER = 6");
        Says(Lsl("llOwnerSay((string)HOST_NUMBER + (string)HOST_OTHER);"), true, "56");
        Says("ll.OwnerSay(HOST_NUMBER .. '' .. HOST_OTHER)", false, "56");

        Host.SetHostFunctions("const integer HOST_OTHER = 6");
        Assert.Throws<SluaException>(() => Host.Compile(Lsl("llOwnerSay((string)HOST_NUMBER);"), true));
        Says("ll.OwnerSay(tostring(HOST_NUMBER))", false, "nil");
    }

    [Fact]
    public void WithNoConstantsGivenCompiledOutputIsAsItWas()
    {
        const string lsl = "default { state_entry() { llOwnerSay(\"hi \" + (string)STATUS_PHYSICS); } }";
        const string slua = "HOST_NUMBER = HOST_NUMBER or 2 ll.OwnerSay(tostring(HOST_NUMBER + STATUS_PHYSICS))";
        byte[] lslBefore = Compiled(lsl, true), sluaBefore = Compiled(slua, false);

        Host.SetHostFunctions("integer osAddOne( integer n )");
        Assert.Equal(lslBefore, Compiled(lsl, true));
        Assert.Equal(sluaBefore, Compiled(slua, false));

        Host.SetHostFunctions("const integer UNUSED = 1");
        Assert.Equal(lslBefore, Compiled(lsl, true));
        Assert.Equal(sluaBefore, Compiled(slua, false));

        Host.SetHostFunctions(One);
        Host.SetHostFunctions(null);
        Assert.Equal(lslBefore, Compiled(lsl, true));
        Assert.Equal(sluaBefore, Compiled(slua, false));
    }

    [Fact]
    public void AListOfConstantsAloneStillRefusesAnOsCallAsWithNoList()
    {
        Host.SetHostFunctions(One);

        var e = Assert.Throws<SluaException>(() => Host.Compile(Lsl("llOwnerSay(osGetGridName());"), true));

        Assert.Equal(-10, e.Code);
    }

    // ---- a script's own use of the name ----

    [Theory]
    [InlineData("local HOST_NUMBER = 5 ll.OwnerSay(tostring(HOST_NUMBER))", "5")]
    [InlineData("HOST_NUMBER = 5 ll.OwnerSay(tostring(HOST_NUMBER))", "5")]
    [InlineData("local function set() HOST_NUMBER = 6 end set() ll.OwnerSay(tostring(HOST_NUMBER))", "6")]
    [InlineData("local function get() return HOST_NUMBER end HOST_NUMBER = 7 ll.OwnerSay(tostring(get()))", "7")]
    [InlineData("HOST_NUMBER += 1 ll.OwnerSay(tostring(HOST_NUMBER))", "1235")]
    [InlineData("function HOST_NUMBER() return 'mine' end ll.OwnerSay(HOST_NUMBER())", "mine")]
    [InlineData("local function HOST_NUMBER() return 'mine' end ll.OwnerSay(HOST_NUMBER())", "mine")]
    [InlineData("local function f(HOST_NUMBER) return HOST_NUMBER end ll.OwnerSay(tostring(f(8)))", "8")]
    [InlineData("HOST_NUMBER, x = 9, 1 ll.OwnerSay(tostring(HOST_NUMBER))", "9")]
    // Setting a global to nil gives the script the environment's value again, as it does for any runtime global.
    [InlineData("local a = tostring(HOST_NUMBER) HOST_NUMBER = nil ll.OwnerSay(a .. ' ' .. tostring(HOST_NUMBER))", "1234 1234")]
    public void Slua_TheScriptsOwnValueWins(string source, string expected)
    {
        Host.SetHostFunctions(One);
        Says(source, false, expected);
    }

    [Theory]
    [InlineData("integer HOST_NUMBER = 5;\ndefault { state_entry() { llOwnerSay((string)HOST_NUMBER); } }")]
    [InlineData("default { state_entry() { integer HOST_NUMBER = 5; llOwnerSay((string)HOST_NUMBER); } }")]
    [InlineData("f(integer HOST_NUMBER) { llOwnerSay((string)HOST_NUMBER); }\ndefault { state_entry() { f(5); } }")]
    [InlineData("default { touch_start(integer HOST_NUMBER) { llOwnerSay((string)HOST_NUMBER); } }")]
    [InlineData("default { state_entry() { HOST_NUMBER = 5; } }")]
    [InlineData("HOST_NUMBER() { }\ndefault { state_entry() { } }")]
    public void Lsl_AScriptThatUsesTheNameForItsOwnIsRefusedAsItIsForARuntimeConstant(string source)
    {
        Host.SetHostFunctions(One);

        var host = Assert.Throws<SluaException>(() => Host.Compile(source, true));
        var runtime = Assert.Throws<SluaException>(() => Host.Compile(source.Replace("HOST_NUMBER", "STATUS_PHYSICS"), true));

        Assert.Equal(-5, host.Code);
        Assert.Equal(runtime.Code, host.Code);
    }
}
