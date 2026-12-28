namespace IncidentHero.Agent.Tools.Formatting;

internal static class AttributeText
{
    private const int ValueLength = 300;

    // "http.route=/payments  server.port=9091", in name order.
    public static string Join(IEnumerable<KeyValuePair<string, string>> attributes) =>
        string.Join("  ", attributes
            .OrderBy(attribute => attribute.Key, StringComparer.Ordinal)
            .Select(attribute => $"{attribute.Key}={ValueText.Short(attribute.Value, ValueLength)}"));
}
