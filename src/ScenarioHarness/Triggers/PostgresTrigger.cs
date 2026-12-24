namespace ScenarioHarness.Triggers;

// Runs a SQL file in the running lab's ledger database, with psql inside the lab's Postgres
// container. The container is the one that mounts the lab's ledger volume: Aspire gives containers
// random names, and labs started by the tests use no named volume, so this never picks one of theirs.
// Aspire generates the database password and gives it to the container as POSTGRES_PASSWORD, so psql
// reads it there and the harness never sees it.
public sealed class PostgresTrigger(LabSettings lab) : ITrigger
{
    // Run by the shell inside the container, which expands the variables. ON_ERROR_STOP makes psql
    // stop at the first failing statement and exit non-zero; -X skips any psqlrc, and -q leaves only
    // errors in the output.
    private const string Psql =
        "PGPASSWORD=\"$POSTGRES_PASSWORD\" exec psql -X -q -v ON_ERROR_STOP=1 -U \"$POSTGRES_USER\" -d ledgerdb";

    public string FileName => "seed.sql";

    public async Task<string> TriggerAsync(string path, CancellationToken cancellationToken)
    {
        var sql = await File.ReadAllTextAsync(path, cancellationToken);
        var container = FindContainer();

        var result = Docker.Run(["exec", "-i", container, "sh", "-c", Psql], sql);
        if (!result.Succeeded)
        {
            throw new HarnessException($"{FileName} failed in the ledger database ({container}): {result.Message}");
        }

        return $"ran {FileName} in the ledger database ({container}).";
    }

    private string FindContainer() =>
        Docker.ContainersUsing(lab.LedgerVolume, includeStopped: false) switch
        {
            [var container] => container,
            null or [] => throw new HarnessException(
                $"The lab isn't running (no running container uses the volume {lab.LedgerVolume}). Start it first, from the scenario workspace."),
            var containers => throw new HarnessException(
                $"More than one running container uses the volume {lab.LedgerVolume} ({string.Join(", ", containers)}). Stop all but the lab's Postgres."),
        };
}
