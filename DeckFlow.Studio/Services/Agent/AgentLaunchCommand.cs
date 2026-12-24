using System.Globalization;
using System.Text;

namespace DeckFlow.Studio.Services.Agent;

internal static class AgentLaunchCommand
{
    internal static (string? Command, string? Message) Build(string runId, string runRoot, string? privateDir)
    {
        if (ToWslPath(runRoot) is not { } root)
        {
            return (null, "Studio cannot turn this run folder into a WSL path, so it cannot build the command. Move the DeckFlow data folder to a local drive, then restart Studio.");
        }

        if (!Guid.TryParse(runId, out var id))
        {
            return (null, "Studio cannot build the command because the run ID is invalid.");
        }

        string? message = null;
        string folder;
        if (privateDir is null || (string.IsNullOrWhiteSpace(privateDir) && !HasRefusedCharacter(privateDir)))
        {
            folder = "<set AgentWorkbench:AgentPrivateDir>";
            message = "Set AgentWorkbench:AgentPrivateDir (environment: AgentWorkbench__AgentPrivateDir) to your private folder, then restart Studio.";
        }
        else
        {
            var converted = ToWslPath(privateDir);
            if (HasRefusedCharacter(privateDir) || (converted is not null && converted.AsSpan().ContainsAny("*?[](){},\\")))
            {
                return (null, "The private folder path contains a character the launcher does not accept. Change AgentWorkbench:AgentPrivateDir and restart Studio.");
            }

            if (converted is null)
            {
                return (null, "Studio cannot turn the private folder into a WSL path, so it cannot build the command. Set AgentWorkbench:AgentPrivateDir to a folder on a local drive, then restart Studio.");
            }

            folder = converted;
        }

        return ($"MTG_DATA_DIR={Quote(root)} " + "WSLENV=\"MTG_DATA_DIR${WSLENV:+:$WSLENV}\" "
            + $"bash agent-skills/deckflow-agent/launch.sh {id:D} --private-dir {Quote(folder)}", message);
    }

    internal static string? ToWslPath(string path)
    {
        if (HasRefusedCharacter(path))
        {
            return null;
        }

        if (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/')
        {
            return $"/mnt/{char.ToLowerInvariant(path[0])}/{path[3..].Replace('\\', '/')}";
        }

        return path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal) ? path : null;
    }

    private static bool HasRefusedCharacter(string value)
    {
        foreach (var character in value.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(character) is UnicodeCategory.Control or UnicodeCategory.Format)
            {
                return true;
            }
        }

        return false;
    }

    private static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";
}
