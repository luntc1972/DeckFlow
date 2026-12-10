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

    internal static bool TryResolve(PrivateKbRoot root, string relativePath, bool requireFile, out string file)
    {
        file = "";
        if (string.IsNullOrWhiteSpace(relativePath)) return false;
        var parts = relativePath.Split('/');
        if (parts.Length != 3 || parts[0] is not ("content-kb" or "unpublished")
            || parts.Any(part => !SafeSegment(part))
            || !string.Equals(Path.GetExtension(parts[2]), ".md", StringComparison.OrdinalIgnoreCase)
            || !ContentKbArtifactPath.TryResolveContained(root.Root, relativePath, out file)) return false;
        return (!requireFile || File.Exists(file))
            && !IsLink(Path.Combine(root.Root, parts[0]))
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
