using DeckFlow.Core.Knowledge;
using Markdig;
using Microsoft.AspNetCore.Components;

namespace DeckFlow.Studio.Services;

public static class ArtifactMarkdownRenderer
{
    // ── Notes markdown rendering ────────────────────────────────────────────
    // Why: the review preview showed raw markdown (## Summary, - **[mm:ss]** …) in a <pre>; render
    // it to HTML so reviewers read the notes the same way a KB visitor does on /content-kb. Mirrors
    // the public detail page's pipeline exactly, including DisableHtml() — the notes are transcript-
    // derived, so raw/embedded HTML must be escaped, never executed.
    private static readonly MarkdownPipeline NotesPipeline =
        new MarkdownPipelineBuilder().UseAdvancedExtensions().DisableHtml().Build();

    public static MarkupString Render(string? markdown)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return default;
        }

        // Strip the YAML frontmatter before rendering the local Studio preview. Otherwise the
        // source/title/tags metadata block renders as visible text at the top of the preview.
        var (_, body) = ContentArtifactParser.SplitHeader(markdown);
        return RenderBody(body);
    }

    public static MarkupString RenderBody(string body) => (MarkupString)Markdown.ToHtml(body, NotesPipeline);
}
