using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Content;

namespace DeckFlow.CLI.AgentTools;

internal static class WslPathNormalizer
{
    internal static string NormalizePath(string value, bool isWindows)
    {
        if (!isWindows || value.Length < 6 || !value.StartsWith("/mnt/", StringComparison.Ordinal)
            || !char.IsAsciiLetter(value[5]) || (value.Length > 6 && value[6] != '/'))
        {
            return value;
        }

        var remainder = value.Length == 6 ? "" : value[7..];
        return $"{char.ToUpperInvariant(value[5])}:\\{remainder.Replace('/', '\\')}";
    }

    internal static string[] NormalizeArguments(string[] args, bool isWindows)
    {
        if (!isWindows || args is ["agent", "reject", ..])
        {
            return args;
        }

        return args.Select(static argument =>
        {
            var equals = argument.StartsWith('-') ? argument.IndexOf('=') : -1;
            return equals < 0
                ? NormalizePath(argument, isWindows: true)
                : argument[..(equals + 1)] + NormalizePath(argument[(equals + 1)..], isWindows: true);
        }).ToArray();
    }

    internal static void NormalizeEnvironment(Func<string, string?> get, Action<string, string> set, bool isWindows)
    {
        if (!isWindows)
        {
            return;
        }

        foreach (var name in new[]
        {
            "MTG_DATA_DIR", PrivateKbRoot.EnvironmentVariableName, "DECKFLOW_AGENT_INPUT_DIR", CategoryKnowledgeApiEnvironment.KeyFileEnvVar, RulingsFolderResolver.EnvironmentVariableName
        })
        {
            var value = get(name);
            if (value is null)
            {
                continue;
            }

            var translated = NormalizePath(value, isWindows: true);
            if (translated != value)
            {
                set(name, translated);
            }
        }
    }
}
