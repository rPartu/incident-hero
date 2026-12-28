using System.Text.Json;

namespace IncidentHero.Agent.Tests.Support;

// Saved backend responses, in Fixtures/, recorded from the dev lab under normal load.
public static class Fixture
{
    public static string Text(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    public static JsonElement Json(string name) => JsonDocument.Parse(Text(name)).RootElement.Clone();

    public static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
