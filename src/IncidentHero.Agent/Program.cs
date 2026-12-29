// The incident agent. Investigates the running lab's logs, metrics and traces with a local model and
// saves a structured diagnosis:
//
//   dotnet run --project src/IncidentHero.Agent -- diagnose [--window <n>m | --from <time> --to <time>]
//
// It only reads telemetry, through Grafana's MCP server, and never changes the lab. The models and the
// addresses of Ollama and the MCP server come from appsettings.json (the "Agent" section). Each run
// is saved under artifacts/runs/ in this repo: diagnosis.json and run.json, which holds every query
// the agent sent and exactly what it got back.
using IncidentHero.Agent.Agents;
using IncidentHero.Agent.Configuration;
using IncidentHero.Agent.Diagnosis;
using IncidentHero.Agent.Incident;
using IncidentHero.Agent.Runs;
using IncidentHero.Agent.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol;

var startedAt = DateTimeOffset.UtcNow;
var window = IncidentWindowParser.Parse(args, startedAt, out var error);
if (window is null)
{
    return Fail($"{error}\n\n{IncidentWindowParser.Usage}");
}

var repoRoot = FindRepoRoot(Environment.CurrentDirectory);
if (repoRoot is null)
{
    return Fail("Run the agent from inside the incident-hero repository: runs are saved under its artifacts/ folder.");
}

// The settings are read from next to the binary, so they apply whichever folder the agent runs from.
// The arguments are a command, not configuration, so they aren't passed to the host.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory });
var settings = builder.Configuration.GetSection("Agent");
var options = settings.Get<AgentOptions>()!;
using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancel.Cancel();
};

Console.WriteLine($"Investigator: {options.Investigator.Model} (context {options.Investigator.ContextLength:N0} tokens, up to {options.Investigator.MaxToolCalls} queries)");
Console.WriteLine($"Answerer:     {options.Answerer.Model} (context {options.Answerer.ContextLength:N0} tokens)");
Console.WriteLine($"Incident:     {window}");
Console.WriteLine($"Baseline:     {window.Baseline}");

await using var grafana = await ConnectToGrafanaAsync();
if (grafana is null)
{
    return Fail($"Grafana's MCP server at {options.Grafana.McpEndpoint} can't be reached.\nIs the lab running? See the README.");
}

builder.Services.Configure<AgentOptions>(settings);
builder.Services.AddIncidentAgent(grafana.Tools);
using var host = builder.Build();

Console.WriteLine("Investigating...");
var recorder = host.Services.GetRequiredService<RunRecorder>();
recorder.CallRecorded += call => Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {call.Id} {call.Tool} {call.Outcome}: {call.Arguments}");
RunResult result;
try
{
    result = await host.Services.GetRequiredService<DiagnosisRunner>().RunAsync(Instructions.Build(window), cancel.Token);
}
catch (Exception ex) when (DiagnosisRunner.IsModelServerFailure(ex))
{
    result = RunResult.Stopped($"Ollama at {options.Ollama.Endpoint} failed: {ex.Message}\nIs it running, with the model pulled? See the README.", DateTimeOffset.UtcNow - startedAt);
}
catch (OperationCanceledException) when (cancel.IsCancellationRequested)
{
    result = RunResult.Stopped("Stopped with Ctrl+C.", DateTimeOffset.UtcNow - startedAt);
}

// Saved however the run ended: the queries of a run that failed show how far it got.
var folder = RunWriter.Write(repoRoot, startedAt, options, window, result, recorder);

Console.WriteLine();
var failed = recorder.Calls.Count(call => call.Outcome == "error");
var pastLimit = recorder.Calls.Count(call => call.Outcome == "limit");
Console.WriteLine($"{recorder.Calls.Count - pastLimit} queries, {failed} failed, in {result.Duration.TotalSeconds:0} s. {pastLimit} more were refused, past the limit.");
if (result.Diagnosis is { } diagnosis)
{
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(diagnosis, RunWriter.Json));
    if (result.ReplacedComponent is { } replaced)
    {
        Console.WriteLine($"The model named {replaced} with no-fault, so the component was saved as none.");
    }
    if (result.InventedEvidence.Count > 0)
    {
        Console.WriteLine($"Invented evidence: {result.InventedEvidence.Count} on the first check, {result.Correction?.StillInvented.Count} after the correction (see run.json).");
        if (result.Correction?.Failure is { } reason)
        {
            Console.WriteLine($"The correction wasn't used: {reason}");
        }
    }
}
else
{
    Console.WriteLine($"No diagnosis: {result.Failure}");
}
Console.WriteLine($"Saved in {folder}");
return result.Diagnosis is null ? 2 : 0;

async Task<GrafanaTools?> ConnectToGrafanaAsync()
{
    try
    {
        return await GrafanaTools.ConnectAsync(options.Grafana.McpEndpoint, window, cancel.Token);
    }
    catch (Exception ex) when (ex is HttpRequestException or TimeoutException or McpException)
    {
        return null;
    }
}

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
