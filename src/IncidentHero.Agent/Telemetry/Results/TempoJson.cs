using System.Globalization;
using System.Text.Json;

namespace IncidentHero.Agent.Telemetry.Results;

// Reads Tempo's JSON, which leaves out properties that are empty or zero, and writes large numbers as
// text. A missing property reads as "", 0 or an empty list.
internal static class TempoJson
{
    public static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? AsText(value) : "";

    public static long Number(JsonElement element, string property) =>
        long.TryParse(Text(element, property), CultureInfo.InvariantCulture, out var number) ? number : 0;

    public static IEnumerable<JsonElement> List(JsonElement element, string property) =>
        element.TryGetProperty(property, out var list) ? list.EnumerateArray() : [];

    // Attributes come as { "key": "http.route", "value": { "stringValue": "/payments" } }, where the
    // name inside "value" depends on the type.
    public static Dictionary<string, string> Attributes(JsonElement element)
    {
        var attributes = new Dictionary<string, string>();
        foreach (var attribute in List(element, "attributes"))
        {
            var typedValue = attribute.GetProperty("value").EnumerateObject().FirstOrDefault();
            attributes[Text(attribute, "key")] = AsText(typedValue.Value);
        }
        return attributes;
    }

    // Booleans in lower case, as TraceQL writes them; ToString gives "True".
    private static string AsText(JsonElement value) =>
        value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetRawText() : value.ToString();
}
