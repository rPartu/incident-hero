using System.Text.Json;
using IncidentHero.Agent.Telemetry.Results;
using IncidentHero.Agent.Tools.Formatting;

namespace IncidentHero.Agent.Tests;

public sealed class LogFormatterTests
{
    private static string Format(JsonElement result)
    {
        var output = new OutputBuilder("Q1");
        LogFormatter.Format(LogLine.ReadAll(result), output);
        return output.ToString();
    }

    [Fact]
    public void Lines_with_one_template_fold_into_one_entry_with_their_field_values()
    {
        const string template = "Settle requested for unknown entry {EntryId}";
        var lines = Enumerable.Range(0, 30).Select(i => (i, $"Settle requested for unknown entry 9f2c", Synthetic.Labels("ledger-api", "warn", template, ("EntryId", "9f2c"), ("trace_id", $"t{i}"))));

        var text = Format(Synthetic.LokiStreams(lines));

        Assert.Contains("[10:00:00-10:00:29] ledger-api warn ×30  template: Settle requested for unknown entry {EntryId}", text, StringComparison.Ordinal);
        Assert.Contains("EntryId: 9f2c (all 30)", text, StringComparison.Ordinal);
        Assert.Contains("trace_id of newest: t29", text, StringComparison.Ordinal);
        Assert.Contains("1 distinct messages", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Fields_with_many_values_show_how_many_and_the_commonest()
    {
        const string template = "Failed to settle delivery {DeliveryTag}";
        var lines = Enumerable.Range(0, 10).Select(i => (i, $"Failed to settle delivery {i % 4}", Synthetic.Labels("settlement-worker", "warn", template, ("DeliveryTag", $"{i % 4}"))));

        var text = Format(Synthetic.LokiStreams(lines));

        Assert.Contains("DeliveryTag: 4 distinct: 0 ×3, 1 ×3, 2 ×2", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Lines_without_a_template_fold_only_when_identical()
    {
        var lines = new[]
        {
            (0, "connection reset", Synthetic.Labels("payments-api", "error", null)),
            (1, "connection reset", Synthetic.Labels("payments-api", "error", null)),
            (2, "connection refused", Synthetic.Labels("payments-api", "error", null)),
        };

        var text = Format(Synthetic.LokiStreams(lines));

        Assert.Contains("payments-api error ×2  connection reset", text, StringComparison.Ordinal);
        Assert.Contains("payments-api error ×1  connection refused", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Reading_the_line_limit_says_more_lines_matched()
    {
        var lines = Enumerable.Range(0, LogFormatter.LineLimit).Select(i => (i, "x", Synthetic.Labels("ledger-api", "info", "x")));

        Assert.Contains("That is the limit, so more lines matched: count them with count_over_time", Format(Synthetic.LokiStreams(lines)), StringComparison.Ordinal);
    }

    [Fact]
    public void Noise_fields_are_left_out_and_the_logger_category_kept()
    {
        var text = Format(Fixture.Json("loki-streams.json").GetProperty("data").GetProperty("result"));

        Assert.Contains("template: Payment {PaymentId} settled", text, StringComparison.Ordinal);
        Assert.Contains("scope_name: ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("observed_timestamp", text, StringComparison.Ordinal);
        Assert.DoesNotContain("telemetry_sdk", text, StringComparison.Ordinal);
        Assert.Equal(text, Format(Fixture.Json("loki-streams.json").GetProperty("data").GetProperty("result")));
    }
}
