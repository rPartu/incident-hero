// The incident agent. Investigates the running lab's logs, metrics and traces with a local model and
// saves a structured diagnosis:
//
//   dotnet run --project src/IncidentHero.Agent -- diagnose [--window <n>m | --from <time> --to <time>]
//
// It only reads telemetry, through Grafana's datasource proxy, and never changes the lab. The model
// and the addresses of Ollama and Grafana come from appsettings.json (the "Agent" section). Each run
// is saved under artifacts/runs/ in this repo: diagnosis.json and run.json, which holds every query
// the agent sent and exactly what it got back.
using IncidentHero.Agent;
using IncidentHero.Agent.Diagnosis;
using IncidentHero.Agent.Telemetry;
using IncidentHero.Agent.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OllamaSharp.Models;

var startedAt = DateTimeOffset.UtcNow;
var window = CommandLine.Parse(args, startedAt, out var error);
if (window is null)
{
    return Fail($"{error}\n\n{CommandLine.Usage}");
}

var repoRoot = FindRepoRoot(Environment.CurrentDirectory);
if (repoRoot is null)
{
    return Fail("Run the agent from inside the incident-hero repository: runs are saved under its artifacts/ folder.");
}

// The settings are read from next to the binary, so they apply whichever folder the agent runs from.
// The arguments are a command, not configuration, so they aren't passed to the host.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory });
builder.Services.Configure<AgentOptions>(builder.Configuration.GetSection("Agent"));
builder.Services.AddHttpClient<GrafanaClient>((services, http) =>
{
    http.BaseAddress = services.GetRequiredService<IOptions<AgentOptions>>().Value.Grafana.BaseAddress;
    // Each query has its own 30 s limit (GrafanaClient.QueryTimeout); this is only a backstop.
    http.Timeout = TimeSpan.FromMinutes(1);
});
using var host = builder.Build();

var options = host.Services.GetRequiredService<IOptions<AgentOptions>>().Value;
var grafana = host.Services.GetRequiredService<GrafanaClient>();
using var ollama = new OllamaApiClient(options.Ollama.Endpoint, options.Ollama.Model);
using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancel.Cancel();
};

using (var health = new HttpClient { BaseAddress = options.Grafana.BaseAddress, Timeout = TimeSpan.FromSeconds(10) })
{
    var problem = await Preflight.CheckAsync(health, ollama, options.Ollama, cancel.Token);
    if (problem is not null)
    {
        return Fail(problem);
    }
}

Console.WriteLine($"Model:     {options.Ollama.Model} (context {options.Ollama.ContextLength:N0} tokens)");
Console.WriteLine($"Incident:  {window}");
Console.WriteLine($"Baseline:  {window.Baseline}");

var discovery = await Discovery.DescribeAsync(grafana, window, cancel.Token);
var recorder = new RunRecorder();
var tools = new TelemetryTools(grafana, window, recorder, options.MaxToolCalls);

Console.WriteLine("Investigating...");
var result = await DiagnosisRun.RunAsync(
    ollama,
    chatOptions => chatOptions.AddOllamaOption(OllamaOption.NumCtx, options.Ollama.ContextLength),
    tools,
    recorder,
    Instructions.Build(window, discovery),
    options.MaxToolCalls,
    cancel.Token);

var folder = RunWriter.Write(repoRoot, startedAt, options.Ollama.Model, window, result, recorder);

Console.WriteLine();
Console.WriteLine($"{recorder.Calls.Count} queries ({recorder.Calls.Count(call => call.Outcome == "query-error")} rejected) in {result.Duration.TotalSeconds:0} s.");
if (result.Diagnosis is { } diagnosis)
{
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(diagnosis, RunWriter.Json));
    if (result.InventedEvidence.Count > 0)
    {
        Console.WriteLine($"Invented evidence: {result.InventedEvidence.Count} (see run.json).");
    }
}
else
{
    Console.WriteLine($"No diagnosis: {result.Failure}");
}
Console.WriteLine($"Saved in {folder}");
return result.Diagnosis is null ? 2 : 0;

static string? FindRepoRoot(string folder)
{
    for (var dir = new DirectoryInfo(folder); dir is not null; dir = dir.Parent)
    {
        if (File.Exists(Path.Combine(dir.FullName, "IncidentHero.slnx")))
        {
            return dir.FullName;
        }
    }
    return null;
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
