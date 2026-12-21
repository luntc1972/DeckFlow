using System;
using System.Runtime.CompilerServices;

namespace DeckFlow.Tests;

internal static class TestEnvironment
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        // Why: inherited developer data settings must not select real data; tests can still set their own paths.
        Environment.SetEnvironmentVariable("MTG_DATA_DIR", null);
        Environment.SetEnvironmentVariable("DECKFLOW_KB_ROOT", null);
        Environment.SetEnvironmentVariable("DECKFLOW_DATABASE_PROVIDER", null);
        Environment.SetEnvironmentVariable("DECKFLOW_DATABASE_CONNECTION_STRING", null);
    }
}
