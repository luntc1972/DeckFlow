namespace DeckFlow.Web.Models;

/// <summary>Provides badge styling for feedback statuses.</summary>
public static class FeedbackStatusDisplay
{
    /// <summary>Gets the CSS class for the status badge.</summary>
    public static string GetBadgeClass(FeedbackStatus status)
    {
        return status == FeedbackStatus.New ? "admin-badge--info" : "admin-badge--neutral";
    }
}
