using System.Diagnostics;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Starts a CLI process with the supplied start information.</summary>
internal interface IAgentCliProcessStarter
{
    /// <summary>Starts the process and returns its redirected streams and lifetime controls.</summary>
    IAgentCliProcess Start(ProcessStartInfo startInfo);
}
