using IncidentHero.Agent.Diagnosis;
using IncidentHero.Agent.Runs;

namespace IncidentHero.Agent.Tests;

public sealed class CitationVerifierTests
{
    private const string Output = """
        Q1 metrics  histogram_quantile(0.95, ...)
           range 10:00:00 to 10:10:00 UTC
           1 series, up to 21 points each
        min      max      mean
        0.00481  0.00499  0.00488
        """;

    [Theory]
    [InlineData("0.00481 0.00499")]
    [InlineData("range 10:00:00 to 10:10:00 UTC\nmin max mean\n0.00481  0.0")]
    public void A_quote_is_accepted_when_each_of_its_lines_is_in_the_output(string quote) =>
        Assert.Empty(Verify("Q1", quote));

    [Theory]
    [InlineData("Q1", "min max mean\n0.00481 0.9", "quote not found in the call's output")]
    [InlineData("Q1", " ", "no quote")]
    [InlineData("Q2", "0.00481", "no such call in this run")]
    public void Evidence_is_flagged_with_its_reason(string callId, string quote, string reason) =>
        Assert.Equal(reason, Assert.Single(Verify(callId, quote)).Reason);

    [Fact]
    public void A_quote_cited_to_the_wrong_call_names_the_call_that_has_it()
    {
        Assert.Equal("Q1", Assert.Single(Verify("Q2", "0.00481")).FoundIn);
        Assert.Null(Assert.Single(Verify("Q2", "7.7")).FoundIn);
    }

    private static IReadOnlyList<InventedEvidence> Verify(string callId, string quote)
    {
        var recorder = new RunRecorder();
        recorder.Add(new ToolCall("Q1", "query_prometheus", default, "ok", Output, 5));
        return CitationVerifier.Find([new Evidence(callId, quote, "x")], recorder);
    }
}
