using DeckFlow.Web.Security;
using Xunit;

namespace DeckFlow.Web.Tests.Security;

public sealed class ClientIpPartitionTests
{
    [Fact]
    public void Normalize_TwoIpv6SameSlash64_ReturnsSamePrefix()
    {
        Assert.Equal("2001:db8:abcd:1234::/64", ClientIpPartition.Normalize("2001:db8:abcd:1234::1"));
        Assert.Equal("2001:db8:abcd:1234::/64", ClientIpPartition.Normalize("2001:db8:abcd:1234:ffff:ffff:ffff:ffff"));
    }

    [Fact]
    public void Normalize_TwoIpv6DifferentSlash64_ReturnsDifferentPrefixes()
    {
        Assert.NotEqual(ClientIpPartition.Normalize("2001:db8:abcd:1234::1"), ClientIpPartition.Normalize("2001:db8:abcd:1235::1"));
    }

    [Theory]
    [InlineData("::ffff:192.0.2.1", "192.0.2.1")]
    [InlineData("192.0.2.1", "192.0.2.1")]
    [InlineData("unknown", "unknown")]
    [InlineData("garbage", "garbage")]
    public void Normalize_NonNativeIpv6_ReturnsExpectedKey(string input, string expected)
    {
        Assert.Equal(expected, ClientIpPartition.Normalize(input));
    }
}
