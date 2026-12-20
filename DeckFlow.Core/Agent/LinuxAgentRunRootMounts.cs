using System.Globalization;
using System.Text;

namespace DeckFlow.Core.Agent;

internal static class LinuxAgentRunRootMounts
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    internal static AgentRunRootVolume Classify(ReadOnlySpan<byte> tableBytes, string fullPath)
    {
        try
        {
            // Why: Replacement characters could collapse distinct mount points into one.
            return Classify(StrictUtf8.GetString(tableBytes), fullPath);
        }
        catch (DecoderFallbackException)
        {
            return AgentRunRootVolume.Unknown;
        }
    }

    internal static AgentRunRootVolume Classify(string tableText, string fullPath)
    {
        var path = fullPath.Length > 1 && fullPath.EndsWith('/') && fullPath[^2] != '/' ? fullPath[..^1] : fullPath;
        if (!IsCanonicalPath(path))
        {
            return AgentRunRootVolume.Unknown;
        }

        var mounts = new List<Mount>();
        var ids = new HashSet<int>();
        if (tableText.EndsWith('\n'))
        {
            tableText = tableText[..^1];
        }

        foreach (var line in tableText.Split('\n'))
        {
            if (ParseMount(line) is not { } mount || !ids.Add(mount.Id))
            {
                return AgentRunRootVolume.Unknown;
            }

            mounts.Add(mount);
        }

        Mount? root = null;
        foreach (var mount in mounts)
        {
            if (mount.ParentId != mount.Id && ids.Contains(mount.ParentId))
            {
                continue;
            }

            if (root is not null || mount.Point != "/")
            {
                return AgentRunRootVolume.Unknown;
            }

            root = mount;
        }

        if (root is null)
        {
            return AgentRunRootVolume.Unknown;
        }

        var children = mounts.Where(mount => mount.Id != root.Id).ToLookup(mount => mount.ParentId);
        var pending = new Stack<Mount>();
        pending.Push(root);
        var reachableCount = 0;
        while (pending.TryPop(out var parent))
        {
            reachableCount++;
            foreach (var child in children[parent.Id])
            {
                pending.Push(child);
            }
        }

        // Why: A disconnected parent cycle can exist even when the namespace root is unique.
        if (reachableCount != mounts.Count)
        {
            return AgentRunRootVolume.Unknown;
        }

        var visible = root;
        while (true)
        {
            Mount? next = null;
            foreach (var child in children[visible.Id])
            {
                if (ContainsPath(child.Point, path) && (next is null || child.Point.Length <= next.Point.Length))
                {
                    next = child;
                }
            }

            if (next is null)
            {
                break;
            }

            visible = next;
        }

        // Why: Mounts anywhere below the run root are disallowed, including hidden mounts.
        if (mounts.Any(mount => mount.Point.Length > path.Length && ContainsPath(path, mount.Point)))
        {
            return AgentRunRootVolume.Unknown;
        }

        // Why: Only what was tested is accepted.
        return visible.FileSystemType switch
        {
            "ext4" or "xfs" or "btrfs" => AgentRunRootVolume.LocalLinux,
            "nfs" or "nfs4" or "cifs" or "smb3" or "smbfs" or "9p" or "ceph" or "glusterfs" or "afs" or "ncpfs" or "lustre"
                => AgentRunRootVolume.Network,
            _ => AgentRunRootVolume.Unknown,
        };
    }

    private static bool IsCanonicalPath(string path) =>
        path == "/" || (path.StartsWith('/') && !path[1..].Split('/').Any(component => component is "" or "." or ".."));

    private static bool ContainsPath(string mountPoint, string path) =>
        path.StartsWith(mountPoint, StringComparison.Ordinal)
        && (path.Length == mountPoint.Length || mountPoint == "/" || path[mountPoint.Length] == '/');

    private static Mount? ParseMount(string line)
    {
        var separator = line.IndexOf(" - ", StringComparison.Ordinal);
        if (separator < 0)
        {
            return null;
        }

        var fields = line[..separator].Split(' ');
        var fileSystem = line[(separator + 3)..].Split(' ');
        // Why: The filesystem root can be an nsfs identifier, so only the mount point is a path.
        if (fields.Length < 6 || fileSystem.Length != 3 || Array.Exists(fields, string.IsNullOrEmpty)
            || Array.Exists(fileSystem, string.IsNullOrEmpty)
            || !TryParseNumber(fields[0], out var id) || id == 0
            || !TryParseNumber(fields[1], out var parentId)
            || !IsDeviceNumber(fields[2])
            || DecodeMountPath(fields[4]) is not { } point || !IsCanonicalPath(point))
        {
            return null;
        }

        return new Mount(id, parentId, point, fileSystem[0]);
    }

    private static bool TryParseNumber(ReadOnlySpan<char> text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    private static bool IsDeviceNumber(string text)
    {
        var separator = text.IndexOf(':');
        return separator >= 0 && TryParseNumber(text.AsSpan(0, separator), out _)
            && TryParseNumber(text.AsSpan(separator + 1), out _);
    }

    private static string? DecodeMountPath(string text)
    {
        if (!text.StartsWith('/') || text.Contains('\t') || text.Contains('\0'))
        {
            return null;
        }

        var escape = text.IndexOf('\\');
        if (escape < 0)
        {
            return text;
        }

        var decoded = new StringBuilder(text.Length);
        var start = 0;
        while (escape >= 0)
        {
            if (text.Length - escape < 4)
            {
                return null;
            }

            var character = text.AsSpan(escape + 1, 3) switch
            {
                "040" => ' ',
                "011" => '\t',
                "012" => '\n',
                "134" => '\\',
                _ => '\0',
            };
            if (character == '\0')
            {
                return null;
            }

            decoded.Append(text, start, escape - start).Append(character);
            start = escape + 4;
            escape = text.IndexOf('\\', start);
        }

        return decoded.Append(text, start, text.Length - start).ToString();
    }

    private sealed record Mount(int Id, int ParentId, string Point, string FileSystemType);
}
