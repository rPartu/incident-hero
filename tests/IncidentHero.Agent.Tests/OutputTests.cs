using IncidentHero.Agent.Tools;

namespace IncidentHero.Agent.Tests;

public sealed class OutputTests
{
    [Fact]
    public void Rows_past_the_cap_are_cut_and_counted()
    {
        var output = new OutputBuilder(cap: 500).Line("Q1 logs  {x}");
        for (var i = 0; i < 20; i++)
        {
            output.Row($"row {i:00} " + new string('x', 40));
        }

        var text = output.ToString();

        Assert.True(text.Length <= 500, $"{text.Length} characters");
        var shown = text.Split('\n').Count(line => line.StartsWith("row ", StringComparison.Ordinal));
        Assert.Contains($"{20 - shown} more rows cut to stay under the 500-character limit", text, StringComparison.Ordinal);
        Assert.Contains("row 00", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(276.4, "276")]
    [InlineData(19.62, "19.6")]
    [InlineData(1.234, "1.23")]
    [InlineData(0.004840241796200345, "0.00484")]
    [InlineData(191400, "191400")]
    [InlineData(double.NaN, "-")]
    public void Numbers_keep_three_significant_figures(double value, string expected)
    {
        Assert.Equal(expected, OutputBuilder.Number(value));
    }
}
