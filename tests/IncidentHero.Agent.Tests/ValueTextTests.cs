using IncidentHero.Agent.Tools.Formatting;

namespace IncidentHero.Agent.Tests;

public sealed class ValueTextTests
{
    [Theory]
    [InlineData(0.004840241796200345, "0.00484")]
    [InlineData(191400, "191400")]
    [InlineData(double.NaN, "-")]
    public void Numbers_are_short_and_never_use_an_exponent(double value, string expected)
    {
        Assert.Equal(expected, ValueText.Number(value));
    }
}
