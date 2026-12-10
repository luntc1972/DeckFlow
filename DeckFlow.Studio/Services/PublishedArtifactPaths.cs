using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;

namespace DeckFlow.Studio.Services;

internal static class PublishedArtifactPaths
{
    internal static string AreaName(PublishedArea area) => area switch
    {
        PublishedArea.Published => "content-kb",
        PublishedArea.Unpublished => "unpublished",
        _ => throw new ArgumentOutOfRangeException(nameof(area))
    };

    internal static bool IsNotesArtifact(string relativePath) =>
        string.Equals(Path.GetExtension(relativePath), ".md", StringComparison.OrdinalIgnoreCase)
        && !relativePath.EndsWith(ContentKbPromptResolver.PromptSuffix, StringComparison.OrdinalIgnoreCase);

    internal static bool TryMapArea(PrivateKbRoot root, string relativePath, PublishedArea from, PublishedArea to,
        out string mappedRelative, out string file)
    {
        mappedRelative = "";
        file = "";
        var prefix = AreaName(from) + "/";
        if (string.IsNullOrEmpty(relativePath) || !relativePath.StartsWith(prefix, StringComparison.Ordinal)
            || !TryResolve(root, relativePath, requireFile: false, out _)) return false;

        mappedRelative = AreaName(to) + "/" + relativePath[prefix.Length..];
        return TryResolve(root, mappedRelative, requireFile: false, out file);
    }

    /// <summary>Maps a safe published artifact path to its unpublished counterpart.</summary>
    internal static bool TryResolveUnpublished(PrivateKbRoot root, string relativePath, out string file)
    {
        return TryMapArea(root, relativePath, PublishedArea.Published, PublishedArea.Unpublished, out _, out file);
    }

    // Why: Studio deliberately accepts a stricter path shape than Core's content-kb-only
    // ContentKbArtifactPath. Do not unify them: Web depends on Core's existing contract.
    internal static bool TryResolve(PrivateKbRoot root, string relativePath, bool requireFile, out string file)
    {
        file = "";
        if (string.IsNullOrWhiteSpace(relativePath)) return false;
        var parts = relativePath.Split('/');
        if (parts.Length != 3 || (parts[0] != AreaName(PublishedArea.Published) && parts[0] != AreaName(PublishedArea.Unpublished))
            || parts.Any(part => !SafeSegment(part))
            || !string.Equals(Path.GetExtension(parts[2]), ".md", StringComparison.OrdinalIgnoreCase)
            || Path.IsPathRooted(relativePath) || ContentKbArtifactPath.IsWindowsRootedPath(relativePath)) return false;

        var rootFull = Path.GetFullPath(root.Root);
        var areaFull = Path.GetFullPath(Path.Combine(rootFull, parts[0])) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(rootFull, parts[0], parts[1], parts[2]));
        if (!candidate.StartsWith(areaFull, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetDirectoryName(Path.GetDirectoryName(candidate)),
                Path.TrimEndingDirectorySeparator(areaFull), StringComparison.OrdinalIgnoreCase)) return false;

        file = candidate;
        return (!requireFile || File.Exists(file))
            && !IsLink(Path.Combine(rootFull, parts[0]))
            && !IsLink(Path.GetDirectoryName(file)!) && !IsLink(file);
    }

    private static bool SafeSegment(string segment) => segment.Length > 0
        && segment is not ("." or "..") && !segment.EndsWith('.') && !segment.EndsWith(' ')
        && segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !segment.Any(c => c < 32 || "<>:\\|?*".Contains(c));

    internal static bool IsLink(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
}
