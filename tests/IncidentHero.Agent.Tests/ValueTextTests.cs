using IncidentHero.Agent.Tools.Formatting;

namespace IncidentHero.Agent.Tests;

public sealed class ValueTextTests
{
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
        Assert.Equal(expected, ValueText.Number(value));
    }
}
