namespace DeckFlow.Core.Agent;

/// <summary>
/// Provides shared run-root validation rules. Validators call <see cref="Normalize"/> first
/// and stop if it returns null, before probing the volume, walking components, or checking Git ancestors.
/// </summary>
public static class AgentRunRootRules
{
    /// <summary>Returns the fully qualified run root, or null if the path is invalid.</summary>
    public static string? Normalize(string? root) => AgentRunStore.NormalizeRunRoot(root);

    /// <summary>Checks the path and its ancestors for a Git directory or worktree marker file.</summary>
    public static bool HasGitAncestor(string fullPath)
    {
        for (var directory = new DirectoryInfo(Path.GetFullPath(fullPath)); directory is not null; directory = directory.Parent)
        {
            var marker = Path.Combine(directory.FullName, ".git");
            if (Directory.Exists(marker) || File.Exists(marker))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks whether the volume is accepted by the run store.</summary>
    public static bool IsAcceptedVolume(AgentRunRootVolume volume) =>
        volume is AgentRunRootVolume.LocalFixedNtfs or AgentRunRootVolume.LocalLinux;

    /// <summary>Checks the root components without creating directories and returns the checked root.</summary>
    /// <exception cref="AgentRunStore.StoreException">A component is a reparse point or an invalid child name.</exception>
    /// <exception cref="IOException">A component could not be read due to an I/O error.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to a component was denied.</exception>
    internal static string WalkRootComponents(string normalizedRoot)
    {
        var volumeRoot = Path.GetPathRoot(normalizedRoot)!;
        var checkedRoot = volumeRoot;
        foreach (var component in normalizedRoot[volumeRoot.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            checkedRoot = AgentRunStore.ChildPath(checkedRoot, component);
        }

        return checkedRoot;
    }

    /// <summary>
    /// Checks a normalized root for a reparse point or an invalid child name without creating directories.
    /// </summary>
    /// <exception cref="IOException">A component could not be read due to an I/O error.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to a component was denied.</exception>
    public static bool HasReparsePointComponent(string normalizedRoot)
    {
        try
        {
            WalkRootComponents(normalizedRoot);
            return false;
        }
        catch (AgentRunStore.StoreException)
        {
            return true;
        }
    }
}
