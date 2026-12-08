using Bunit;
using Microsoft.AspNetCore.Components;

namespace DeckFlow.Studio.Tests;

internal static class RendererEventExtensions
{
    internal static Task EventAsync<T>(this IRenderedComponent<T> cut, Action action) where T : IComponent
        => cut.InvokeAsync(action);

    internal static Task ClickAsync<T>(this IRenderedComponent<T> cut, string selector) where T : IComponent
        => cut.InvokeAsync(() => cut.Find(selector).Click());
}
