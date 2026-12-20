namespace DeckFlow.CLI;

internal static class SqlitePathGuard
{
    private static readonly string[] SidecarSuffixes = ["-wal", "-shm", "-journal"];

    internal static bool IsDatabaseOrSidecar(string candidatePath, string? sqlitePath)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return sqlitePath is not null
            && (string.Equals(candidatePath, sqlitePath, comparison)
                || SidecarSuffixes.Any(suffix => string.Equals(candidatePath, sqlitePath + suffix, comparison)));
    }
}
