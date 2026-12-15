using DeckFlow.Core.Models;
using DeckFlow.Core.Reporting;

namespace DeckFlow.Core.Knowledge;

internal static class DeckCategoryLabels
{
    internal static IEnumerable<string> GetDistinctLabels(DeckEntry entry)
    {
        var labels = entry.CategoryLabels is { } structured
            ? structured.Select(label => label.Trim()).Where(label => label.Length > 0)
            : CategoryKnowledgeReporter.SplitCategories(entry.Category);
        return labels.GroupBy(label => label, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.Min(StringComparer.Ordinal)!);
    }
}
