using System.Threading.Tasks;

namespace DeckFlow.Studio.Tests;

/// <summary>Provides dispatcher-safe component disposal for bUnit test contexts.</summary>
internal static class BunitContextDisposal
{
    /// <summary>Disposes rendered components on the context's dispatcher.</summary>
    internal static Task DisposeComponentsOnDispatcherAsync(this Bunit.BunitContext context)
    {
        // Why: bUnit 2.9.0 clears its root list after scheduling detachment.
        // A busy dispatcher can defer detachment until the list is empty.
        // Entering the dispatcher first lets detachment run before the clear.
        return context.Renderer.Dispatcher.InvokeAsync(() => context.DisposeComponentsAsync());
    }
}
