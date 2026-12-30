using Xunit;

namespace DeckFlow.Studio.Tests.TestDoubles;

internal sealed class RealCliFactAttribute : FactAttribute
{
    /// <summary>Skips process tests when the Windows CLI adapter is unavailable.</summary>
    public RealCliFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "The real CLI tests require the Windows CLI adapter.";
        }
    }
}
