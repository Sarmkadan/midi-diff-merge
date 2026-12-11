using MidiDiffMerge.Cli;

namespace MidiDiffMerge.Tests;

public sealed class ParsedArgsTests
{
    [Fact]
    public void Parse_EqualsSyntax_SetsValue()
    {
        var parsed = ParsedArgs.Parse(["--quantize=1/16", "--onset-tolerance=5", "a", "b"]);

        Assert.Equal("1/16", parsed.Quantize);
        Assert.Equal(5, parsed.OnsetTolerance);
        Assert.Equal(["a", "b"], parsed.Files);
    }

    [Fact]
    public void Parse_DoubleDash_TreatsRestAsFiles()
    {
        var parsed = ParsedArgs.Parse(["--json", "--", "--odd.mid", "-x.mid"]);

        Assert.True(parsed.Json);
        Assert.Equal(["--odd.mid", "-x.mid"], parsed.Files);
    }

    [Fact]
    public void Parse_UnknownShortOption_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => ParsedArgs.Parse(["-q", "a", "b"]));

        Assert.Equal("unknown option -q", ex.Message);
    }

    [Fact]
    public void Parse_DashAsReportValue_IsAccepted()
    {
        var parsed = ParsedArgs.Parse(["--report", "-"]);

        Assert.Equal("-", parsed.Report);
    }

    [Fact]
    public void Parse_MissingValue_Throws()
    {
        Assert.Throws<ArgumentException>(() => ParsedArgs.Parse(["-o"]));
        Assert.Throws<ArgumentException>(() => ParsedArgs.Parse(["-o", "--json"]));
    }

    [Fact]
    public void Parse_FlagWithValue_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => ParsedArgs.Parse(["--json=1"]));

        Assert.Equal("option --json takes no value", ex.Message);
    }

    [Theory]
    [InlineData("128")]
    [InlineData("4294967296")]
    public void Parse_VelocityToleranceOutOfRange_Throws(string value)
    {
        var ex = Assert.Throws<ArgumentException>(() => ParsedArgs.Parse(["--velocity-tolerance", value]));

        Assert.Equal("option --velocity-tolerance must be between 0 and 127", ex.Message);
    }

    [Fact]
    public void Parse_VelocityTolerance127_IsAccepted()
    {
        var parsed = ParsedArgs.Parse(["--velocity-tolerance", "127"]);

        Assert.Equal(127, parsed.VelocityTolerance);
    }

    [Fact]
    public void Parse_TickToleranceAboveIntMax_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => ParsedArgs.Parse(["--onset-tolerance", "2147483648"]));

        Assert.Equal("option --onset-tolerance is too large", ex.Message);
    }

    [Fact]
    public void Parse_NegativeNumber_Throws()
    {
        Assert.Throws<ArgumentException>(() => ParsedArgs.Parse(["--onset-tolerance", "-5"]));
    }

    [Fact]
    public void Parse_RepeatedOutput_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => ParsedArgs.Parse(["-o", "x", "--output", "y"]));

        Assert.Equal("option --output given more than once", ex.Message);
    }

    [Fact]
    public void Parse_OptionsAfterFiles_AreStillParsed()
    {
        var parsed = ParsedArgs.Parse(["a", "b", "--json"]);

        Assert.True(parsed.Json);
        Assert.Equal(["a", "b"], parsed.Files);
    }
}
