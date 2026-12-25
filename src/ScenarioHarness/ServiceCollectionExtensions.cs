using Microsoft.Extensions.DependencyInjection;
using ScenarioHarness.Triggers;

namespace ScenarioHarness;

// Registers the harness's commands and every kind of trigger. Program and the tests both use it, so
// the tests check the same set of triggers the harness runs.
public static class ServiceCollectionExtensions
{
    // lab defaults to the dev lab's settings; tests pass their own.
    public static IServiceCollection AddScenarioHarness(this IServiceCollection services, string repoRoot, LabSettings? lab = null)
    {
        services.AddSingleton(new HarnessPaths(repoRoot));
        services.AddSingleton(lab ?? LabSettings.Default);
        services.AddSingleton<Workspace>();
        services.AddSingleton<TriggerCommand>();

        // Each kind of trigger is registered here, once, as an ITrigger; TriggerCommand gets them all.
        services.AddHttpClient(WireMockTrigger.HttpClientName, client => client.BaseAddress = WireMockTrigger.AdminAddress);
        services.AddSingleton<ITrigger, WireMockTrigger>();
        services.AddSingleton<ITrigger, PostgresTrigger>();
        services.AddSingleton<ITrigger, RabbitMqTrigger>();

        return services;
    }
}
