namespace IncidentHero.Agent.Telemetry.Results;

// Loki and Tempo give times in nanoseconds since 1970.
internal static class UnixTime
{
    public static DateTimeOffset FromNanoseconds(long nanoseconds) =>
        DateTimeOffset.UnixEpoch.AddTicks(nanoseconds / TimeSpan.NanosecondsPerTick);
}
