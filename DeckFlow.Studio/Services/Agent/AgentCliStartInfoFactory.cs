using System.Diagnostics;
using System.Text;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Creates process start information for direct CLI execution.</summary>
internal static class AgentCliStartInfoFactory
{
    /// <summary>Creates a redirecting process configuration with only the supplied environment.</summary>
    public static ProcessStartInfo Create(
        AgentCliLocation cli,
        AgentCliInvocation invocation,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo(cli.Path)
        {
            WorkingDirectory = Path.GetDirectoryName(cli.Path) ?? string.Empty,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
        };

        foreach (var argument in invocation.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment.Clear();
        foreach (var pair in environment)
        {
            startInfo.Environment.Add(pair.Key, pair.Value);
        }

        return startInfo;
    }
}
