using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises Linux mount-table parsing and visible mount resolution on any OS.</summary>
public sealed class LinuxAgentRunRootMountsTests
{
    private const string Root = "80 65 8:48 / / rw,relatime shared:1 - ext4 /dev/sdd rw";

    /// <summary>Classifies only the explicitly supported file systems.</summary>
    [Theory]
    [InlineData("ext4", AgentRunRootVolume.LocalLinux)]
    [InlineData("xfs", AgentRunRootVolume.LocalLinux)]
    [InlineData("btrfs", AgentRunRootVolume.LocalLinux)]
    [InlineData("nfs", AgentRunRootVolume.Network)]
    [InlineData("nfs4", AgentRunRootVolume.Network)]
    [InlineData("cifs", AgentRunRootVolume.Network)]
    [InlineData("smb3", AgentRunRootVolume.Network)]
    [InlineData("smbfs", AgentRunRootVolume.Network)]
    [InlineData("9p", AgentRunRootVolume.Network)]
    [InlineData("ceph", AgentRunRootVolume.Network)]
    [InlineData("glusterfs", AgentRunRootVolume.Network)]
    [InlineData("afs", AgentRunRootVolume.Network)]
    [InlineData("ncpfs", AgentRunRootVolume.Network)]
    [InlineData("lustre", AgentRunRootVolume.Network)]
    [InlineData("fuse", AgentRunRootVolume.Unknown)]
    [InlineData("fuse.sshfs", AgentRunRootVolume.Unknown)]
    [InlineData("fuseblk", AgentRunRootVolume.Unknown)]
    [InlineData("overlay", AgentRunRootVolume.Unknown)]
    [InlineData("tmpfs", AgentRunRootVolume.Unknown)]
    [InlineData("ext2", AgentRunRootVolume.Unknown)]
    [InlineData("ext3", AgentRunRootVolume.Unknown)]
    [InlineData("f2fs", AgentRunRootVolume.Unknown)]
    [InlineData("zfs", AgentRunRootVolume.Unknown)]
    [InlineData("ntfs3", AgentRunRootVolume.Unknown)]
    [InlineData("vfat", AgentRunRootVolume.Unknown)]
    [InlineData("exfat", AgentRunRootVolume.Unknown)]
    [InlineData("EXT4", AgentRunRootVolume.Unknown)]
    [InlineData("proc", AgentRunRootVolume.Unknown)]
    [InlineData("sysfs", AgentRunRootVolume.Unknown)]
    public void Classify_FileSystemType_ReturnsExpectedVolume(string type, AgentRunRootVolume expected)
    {
        Assert.Equal(expected, LinuxAgentRunRootMounts.Classify($"80 65 8:48 / / rw - {type} source rw\n", "/run"));
    }

    /// <summary>Resolves nested mounts and uses only whole path components.</summary>
    [Theory]
    [InlineData("/data", AgentRunRootVolume.Unknown)]
    [InlineData("/data/run", AgentRunRootVolume.Network)]
    [InlineData("/data/nested", AgentRunRootVolume.LocalLinux)]
    [InlineData("/data/nested/run", AgentRunRootVolume.LocalLinux)]
    [InlineData("/database", AgentRunRootVolume.LocalLinux)]
    public void Classify_NestedMounts_MatchesWholeComponents(string path, AgentRunRootVolume expected)
    {
        var table = Root + "\n"
            + "81 80 0:1 / /data rw - nfs server:/data rw\n"
            + "82 81 8:51 / /data/nested rw shared:2 master:1 - xfs /dev/sde rw";

        Assert.Equal(expected, LinuxAgentRunRootMounts.Classify(table, path));
    }

    /// <summary>Rejects non-canonical paths before considering either local or network mounts.</summary>
    [Theory]
    [InlineData("/data//share/run")]
    [InlineData("/data/./share/run")]
    [InlineData("/other/../data/share/run")]
    [InlineData("/data/share/run//")]
    [InlineData("//")]
    public void Classify_NonCanonicalRequestedPath_ReturnsUnknown(string path)
    {
        var networkTable = Root + "\n81 80 0:1 / /data/share rw - nfs server:/data rw";

        Assert.Equal(AgentRunRootVolume.LocalLinux, LinuxAgentRunRootMounts.Classify(Root, "/data/share/run/"));
        Assert.Equal(AgentRunRootVolume.Network, LinuxAgentRunRootMounts.Classify(networkTable, "/data/share/run/"));
        Assert.Equal(AgentRunRootVolume.Unknown, LinuxAgentRunRootMounts.Classify(Root, path));
        Assert.Equal(AgentRunRootVolume.Unknown, LinuxAgentRunRootMounts.Classify(networkTable, path));
    }

    /// <summary>Uses the latest of two mounts at the same point, including at the namespace root.</summary>
    [Theory]
    [InlineData("/data")]
    [InlineData("/")]
    public void Classify_StackedMounts_UsesLastListedAtSamePoint(string point)
    {
        var table = Root + "\n"
            + $"81 80 8:51 / {point} rw - xfs /dev/sde rw\n"
            + $"82 80 0:1 / {point} rw - tmpfs tmpfs rw\n"
            + $"83 82 0:2 / {point} rw - nfs server:/data rw";
        var path = point.TrimEnd('/') + "/run";

        Assert.Equal(AgentRunRootVolume.Network, LinuxAgentRunRootMounts.Classify(table, path));
    }

    /// <summary>Ignores a descendant hidden by an overmount of its parent.</summary>
    [Fact]
    public void Classify_Overmount_IgnoresHiddenDescendantDuringLookup()
    {
        var table = Root + "\n"
            + "81 80 8:51 / /data rw - xfs /dev/sde rw\n"
            + "82 81 8:52 / /data/store rw - ext4 /dev/sdf rw\n"
            + "83 80 0:1 / /data rw - tmpfs tmpfs rw";

        Assert.Equal(AgentRunRootVolume.Unknown, LinuxAgentRunRootMounts.Classify(table, "/data/store/run"));
    }

    /// <summary>Enters the shallowest sibling first, even when a deeper sibling matches.</summary>
    [Fact]
    public void Classify_ShallowSibling_HidesDeeperSibling()
    {
        var table = Root + "\n"
            + "81 80 8:51 / /data/store rw - ext4 /dev/sde rw\n"
            + "82 80 0:1 / /data rw - tmpfs tmpfs rw";

        Assert.Equal(AgentRunRootVolume.Unknown, LinuxAgentRunRootMounts.Classify(table, "/data/store/run"));
    }

    /// <summary>Accepts either form of namespace root parent ID.</summary>
    [Theory]
    [InlineData(65)]
    [InlineData(80)]
    public void Classify_NamespaceRoot_AcceptsMissingOrSelfParent(int parentId)
    {
        var table = $"80 {parentId} 8:48 / / rw - ext4 /dev/sdd rw";

        Assert.Equal(AgentRunRootVolume.LocalLinux, LinuxAgentRunRootMounts.Classify(table, "/"));
    }

    /// <summary>Rejects mounts strictly below the run root regardless of type or visibility.</summary>
    [Theory]
    [InlineData("/data/run/agent-runs", "/", false, AgentRunRootVolume.Unknown)]
    [InlineData("/data/run/agent-runs", "/", true, AgentRunRootVolume.Unknown)]
    [InlineData("/data/run/agent-runs/id/run.lock", "/source/run.lock", false, AgentRunRootVolume.Unknown)]
    [InlineData("/data/run-sibling", "/", false, AgentRunRootVolume.LocalLinux)]
    public void Classify_DescendantMount_RejectsEvenWhenHidden(
        string point, string fileSystemRoot, bool hidden, AgentRunRootVolume expected)
    {
        var table = Root + "\n"
            + "81 80 8:51 / /data rw - xfs /dev/sde rw\n"
            + $"82 81 8:51 {fileSystemRoot} {point} rw - xfs /dev/sde rw";
        if (hidden)
        {
            table += "\n83 80 8:52 / /data rw - ext4 /dev/sdf rw";
        }

        Assert.Equal(expected, LinuxAgentRunRootMounts.Classify(table, "/data/run/"));
    }

    /// <summary>Uses the mount point instead of the file system root for lookup.</summary>
    [Theory]
    [InlineData("/local", AgentRunRootVolume.LocalLinux)]
    [InlineData("/network", AgentRunRootVolume.Network)]
    [InlineData("/export/run", AgentRunRootVolume.LocalLinux)]
    public void Classify_SubvolumeAndExport_UseMountPoint(string path, AgentRunRootVolume expected)
    {
        var table = Root + "\n"
            + "81 80 8:51 /@snapshots /local rw - btrfs /dev/sde rw\n"
            + "82 80 0:1 /export /network rw - nfs server:/data rw";

        Assert.Equal(expected, LinuxAgentRunRootMounts.Classify(table, path));
    }

    /// <summary>Accepts namespace records while classifying local and network run roots.</summary>
    [Theory]
    [InlineData("/data/run", AgentRunRootVolume.LocalLinux)]
    [InlineData("/data/share/run", AgentRunRootVolume.Network)]
    public void Classify_NamespaceBindMounts_ClassifiesRunRoot(string path, AgentRunRootVolume expected)
    {
        var table = Root + "\n"
            + "36 80 0:5 / /run/docker rw - tmpfs tmpfs rw\n"
            + "42 36 0:4 net:[4026531840] /run/docker/netns/default rw - nsfs nsfs rw\n"
            + "256 80 0:6 / /run/snapd rw - tmpfs tmpfs rw\n"
            + "824 256 0:4 mnt:[4026532233] /run/snapd/ns/docker.mnt rw - nsfs nsfs rw\n"
            + "81 80 0:1 / /data/share rw - nfs server:/data rw";

        Assert.Equal(expected, LinuxAgentRunRootMounts.Classify(table, path));
    }

    /// <summary>Decodes all four kernel escapes in mount points in a single pass.</summary>
    [Theory]
    [InlineData(@"/data\040set", "/data set")]
    [InlineData(@"/data\011set", "/data\tset")]
    [InlineData(@"/data\012set", "/data\nset")]
    [InlineData(@"/data\134040set", @"/data\040set")]
    public void Classify_EscapedMountPoint_DecodesKernelEscapes(string mountPoint, string path)
    {
        var table = Root + "\n" + $"81 80 0:1 / {mountPoint} rw - nfs server:/data rw";

        Assert.Equal(AgentRunRootVolume.Network, LinuxAgentRunRootMounts.Classify(table, path));
    }

    /// <summary>Rejects invalid UTF-8 even in a mount unrelated to the run root.</summary>
    [Fact]
    public void Classify_InvalidUtf8Table_ReturnsUnknown()
    {
        var table = "80 65 8:48 / / rw - ext4 /dev/sdd rw\n81 80 0:1 / /data/? rw - tmpfs tmpfs rw"u8.ToArray();

        Assert.Equal(AgentRunRootVolume.LocalLinux, LinuxAgentRunRootMounts.Classify(table, "/run"));
        table[Array.IndexOf(table, (byte)'?')] = 0xFF;
        Assert.Equal(AgentRunRootVolume.Unknown, LinuxAgentRunRootMounts.Classify(table, "/run"));
    }

    /// <summary>Rejects a table containing a non-canonical mount point.</summary>
    [Theory]
    [InlineData("/data/share/")]
    [InlineData("/data//share")]
    [InlineData("//")]
    [InlineData("/data/./share")]
    [InlineData("/data/../share")]
    public void Classify_NonCanonicalMountPoint_ReturnsUnknown(string point)
    {
        var table = Root + $"\n81 80 0:1 / {point} rw - nfs server:/data rw";

        Assert.Equal(AgentRunRootVolume.Unknown, LinuxAgentRunRootMounts.Classify(table, "/other"));
    }

    /// <summary>Rejects malformed or ambiguous tables even when the relevant entry looks valid.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("80 81 8:48 / / rw - ext4 /dev/sdd rw\n81 80 8:51 / /data rw - xfs /dev/sde rw")]
    [InlineData(Root + "\n81 66 0:1 / / rw - tmpfs tmpfs rw")]
    [InlineData("80 65 8:48 / /data rw - ext4 /dev/sdd rw")]
    [InlineData(Root + "\n81 82 0:1 / /data rw - tmpfs tmpfs rw\n82 81 0:2 / /data/run rw - tmpfs tmpfs rw")]
    [InlineData(Root + "\n80 80 0:1 / /data rw - tmpfs tmpfs rw")]
    [InlineData(Root + "\n81 80 0:1 / /data rw - tmpfs tmpfs")]
    [InlineData(Root + "\n81 80 0:1 / /data - tmpfs tmpfs rw")]
    [InlineData(Root + "\n81 80 0:1 / /data rw tmpfs tmpfs rw")]
    [InlineData(Root + "\nwrong 80 0:1 / /data rw - tmpfs tmpfs rw")]
    [InlineData(Root + "\n81 80 0.1 / /data rw - tmpfs tmpfs rw")]
    [InlineData(Root + "\n81 80 0:1 / relative rw - tmpfs tmpfs rw")]
    [InlineData(Root + "\n81 80 0:1 / /data\\041 rw - tmpfs tmpfs rw")]
    [InlineData(Root + "\n81 80 0:1 / /data\\04 rw - tmpfs tmpfs rw")]
    [InlineData(Root + "\n81 80 0:1  /data rw - tmpfs tmpfs rw")]
    [InlineData(Root + "\n\n")]
    public void Classify_AmbiguousTable_ReturnsUnknown(string table)
    {
        Assert.Equal(AgentRunRootVolume.Unknown, LinuxAgentRunRootMounts.Classify(table, "/other"));
    }
}
