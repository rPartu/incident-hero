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
    [InlineData("range 10:00:00 to 10:10:00 UTC\nmin max mean\n0.00481  0.00499")]
    public void A_quote_is_accepted_when_each_of_its_lines_is_in_the_output(string quote) =>
        Assert.Empty(Verify("Q1", quote));

    [Theory]
    [InlineData("Q1", "min max mean\n0.00481 0.9", "quote not found in the call's output")]
    [InlineData("Q1", " ", "no quote")]
    [InlineData("Q2", "0.00481", "no such call in this run")]
    public void Evidence_is_flagged_with_its_reason(string callId, string quote, string reason) =>
        Assert.Equal(reason, Assert.Single(Verify(callId, quote)).Reason);

    [Theory]
    [InlineData("0.9", "0.95", false)]
    [InlineData("13", "13.5021", false)]
    [InlineData("13.", "13.5021", false)]
    [InlineData("5021", "13.5021", false)]
    [InlineData("5", "215", false)]
    [InlineData("9.3", "9.3E-05", false)]
    [InlineData("5", "-5", false)]
    [InlineData("5", "[1798569225,\"-5\"]", false)]
    [InlineData("05", "9.3E-05", false)]
    [InlineData("-5", "[1798569225,\"-5\"]", true)]
    [InlineData("29T19:05", "2026-12-29T19:05:36Z", true)]
    [InlineData("0.9", "0.95 0.9", true)]
    [InlineData("200", "200ms", true)]
    [InlineData("5", "[1798569225,\"5\"]", true)]
    [InlineData("\"durationMs\":13.5021", "{\"durationMs\":13.5021,\"kind\":\"server\"}", true)]
    public void A_figure_is_accepted_only_when_it_is_a_whole_figure_in_the_output(string quote, string output, bool accepted) =>
        Assert.Equal(accepted, Verify("Q1", quote, output).Count == 0);

    // The first five are from real runs, shortened.
    [Theory]
    [InlineData("\"values\":[[1798574400,\"0.0087\"]]\"", "\"values\":[[1798574400,\"0.0087\"],[1798574460,\"0.0097\"]]}", true)]
    [InlineData("\"values\":[[1798574820,\"0.0352\"],...]\"}", "\"values\":[[1798574820,\"0.0352\"],[1798574850,\"0.0361\"]]}", true)]
    [InlineData("[1798574820,\"0.0352\"],...,[1798575120,\"0.3759\"]", "[1798574820,\"0.0352\"],[1798574850,\"0.0361\"],[1798575120,\"0.3759\"]", false)]
    [InlineData("\"values\":[[1798574610,20],[1798574640,20.0028]", "\"values\":[[1798574610,\"20\"],[1798574640,\"20.0028\"]]", false)]
    [InlineData("\"totalLinesScanned\":209898,\"linesReturned\":0}", "\"linesReturned\":0,\"totalLinesScanned\":209898}", false)]
    [InlineData("\"values\":[[1798574400,\"0.00\"]]", "\"values\":[[1798574400,\"0.0087\"]]", false)]
    [InlineData("\"data\":[]}", "{\"data\":[],\"hints\":{}}", true)]
    [InlineData("\"data\":[]", "{\"data\":[{\"metric\":{}}]}", false)]
    [InlineData("\"exception_type\":\"\"", "\"exception_type\":\"TimeoutException\"", false)]
    [InlineData("\"exception_type\":\"\"}", "\"exception_type\":\"TimeoutException\"", false)]
    [InlineData("\"exception_type\":\"\"}", "{\"exception_type\":\"\",\"count\":1}", true)]
    [InlineData("\"service_name\":\"pay\"}", "\"service_name\":\"payments-api\"", false)]
    [InlineData("\"service_name\":\"payments\"}", "\"service_name\":\"payments-api\"", false)]
    [InlineData("]}]}", "{\"data\":[{\"a\":[1]}]}", false)]
    [InlineData("...", "{\"data\":[]}", false)]
    public void Only_what_the_model_added_at_the_end_is_ignored(string quote, string output, bool accepted) =>
        Assert.Equal(accepted, Verify("Q1", quote, output).Count == 0);

    [Theory]
    [InlineData("limit", "the call was refused, so it has no result")]
    [InlineData("error", "the call failed, so it has no result")]
    public void Evidence_from_a_call_without_a_result_is_flagged(string outcome, string reason)
    {
        var recorder = new RunRecorder();
        recorder.Add(new ToolCall("Q1", "search_tempo_traces", default, outcome, "Q1 search_tempo_traces\nLIMIT: this run's 15 queries are used up.", 0));

        var flagged = Assert.Single(CitationVerifier.Find([new Evidence("Q1", "LIMIT: this run's 15 queries are used up", "No slow traces.")], recorder));

        Assert.Equal(reason, flagged.Reason);
        Assert.Null(flagged.FoundIn);
    }

    [Fact]
    public void A_quote_cited_to_the_wrong_call_names_the_call_that_has_it()
    {
        Assert.Equal("Q1", Assert.Single(Verify("Q2", "0.00481")).FoundIn);
        Assert.Null(Assert.Single(Verify("Q2", "7.7")).FoundIn);
        // Only punctuation, which is in almost any output.
        Assert.Null(Assert.Single(Verify("Q1", "]}", "{\"a\":[1]}")).FoundIn);
    }

    private static IReadOnlyList<InventedEvidence> Verify(string callId, string quote, string output = Output)
    {
        var recorder = new RunRecorder();
        recorder.Add(new ToolCall("Q1", "query_prometheus", default, "ok", output, 5));
        return CitationVerifier.Find([new Evidence(callId, quote, "x")], recorder);
    }
}
