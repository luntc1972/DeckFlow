using DeckFlow.Studio.Services;

namespace DeckFlow.Studio.Tests.Services;

public sealed class ArtifactMarkdownRendererTests
{
    [Fact]
    public void Render_PreservesReviewPreview()
    {
        var html = ArtifactMarkdownRenderer.Render("---\ntitle: Sample\n---\n## Summary\n\n- **Clip**\n").Value;

        Assert.Equal("<h2 id=\"summary\">Summary</h2>\n<ul>\n<li><strong>Clip</strong></li>\n</ul>\n", html);
    }

    [Fact]
    public void Render_DisablesRawHtml()
    {
        var html = ArtifactMarkdownRenderer.Render("<script>alert(1)</script>").Value;

        Assert.DoesNotContain("<script>", html);
    }
}
