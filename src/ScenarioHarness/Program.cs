// Plants a scenario's fault in a throwaway copy of the lab, sets it off, and cleans up:
//
//   dotnet run --project src/ScenarioHarness -- apply <scenario>   build a workspace with the defect
//   dotnet run --project src/ScenarioHarness -- trigger <scenario> set the fault off in the running lab
//   dotnet run --project src/ScenarioHarness -- reset              remove the workspace and the lab's ledger data
//
// Each scenario lives in scenarios/<name>/: defect.patch, fix.patch, answer-key.md and one trigger
// file, whose name says which kind of trigger sets it off (see Triggers/). The workspace sits beside
// the repo, at ../incident-hero-workspace, and holds only the lab's code with the defect committed
// in (see Workspace.cs), so the main checkout never changes.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ScenarioHarness;

var repoRoot = Git.Run(Environment.CurrentDirectory, "rev-parse", "--show-toplevel");
if (!repoRoot.Succeeded)
{
    return Fail("Run the harness from inside the incident-hero repository.");
}

// The arguments are commands, not configuration, so they aren't passed to the host.
var builder = Host.CreateApplicationBuilder();
// Keep the output to the harness's own messages: HttpClient logs every request at Information.
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddScenarioHarness(repoRoot.Output);
using var host = builder.Build();

try
{
    switch (args)
    {
        case ["apply", var scenario]:
            host.Services.GetRequiredService<Workspace>().Apply(scenario);
            return 0;
        case ["trigger", var scenario]:
            await host.Services.GetRequiredService<TriggerCommand>().RunAsync(scenario, CancellationToken.None);
            return 0;
        case ["reset"]:
            host.Services.GetRequiredService<Workspace>().Reset();
            return 0;
        default:
            return Fail("Usage: apply <scenario> | trigger <scenario> | reset");
    }
}
catch (HarnessException ex)
{
    return Fail(ex.Message);
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
