using System.Text;
using System.Text.RegularExpressions;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Creates plain Studio failure text and removes sensitive CLI output.</summary>
internal static class AgentCliErrorText
{
    private const int InputLimit = 16_384;
    private const int OutputLimit = 500;
    // Why: Compiling runs the JIT inside the match timeout, redacting readable errors on slow machines.
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(200);
    private const string SecretSuffix = "(?:(?:api|agent|secret|private|access)[_-]?key|token|password|passwd|pwd|secret|authorization|cookie)";
    private const string PlaceholderText = "<path>|<run root>|<redacted>";
    private const string Placeholders = "(?<placeholder>" + PlaceholderText + ")";
    private const string AssignmentSeparator = """[\\"' \t]*[:=]""";
    private const string SecretMarkers =
        "(?<assignment>" + SecretSuffix + AssignmentSeparator + """[ \t]*)|""" +
        """(?<credential>(?:Bearer|(?<!-)--(?:(?!""" + SecretSuffix + """:)[\p{L}\p{Nd}_.:-])*""" +
        SecretSuffix + "(?!" + AssignmentSeparator +
        """))[ \t]+(?=[^ \t]))""";
    private const string PathMarkers =
        """[a-z]:(?:\\|/(?![/<]))|\\Users[\\/]|\\\\|(?<!:)//|file:/|/(?:mnt/[a-z]|home|root|tmp|users)(?=[\\/\s"']|$)|(?<![\p{L}\p{Nd}_./<-])/(?![\s/]|$|""" + PlaceholderText + ")";

    private static readonly Regex Controls = new("""\x1b\[[0-?]*[ -/]*[@-~]|[^\P{Cc}\n\t]""", Options, MatchTimeout);
    private static readonly Regex SecretName = new(
        """(?:\A[\s\\"']*Bearer| Bearer|""" + SecretSuffix + """[:=]?)[\s\\"']*\z""", Options, MatchTimeout);

    /// <summary>Returns a Studio sentence for a CLI outcome and recognized code.</summary>
    internal static string Sentence(AgentWorkbenchOutcome outcome, AgentErrorCode? code) => code switch
    {
        AgentErrorCode.InvalidRunInput => "Check the inputs for this agent run.",
        AgentErrorCode.UnresolvedCards => "Some card names were not recognised.",
        AgentErrorCode.InvalidDeck => "The deck needs one or two commanders. If you pasted a deck list, put them under a Commander heading.",
        AgentErrorCode.RunRootRejected => "Studio could not use the configured agent run folder.",
        AgentErrorCode.PathTraversal => "The agent rejected a location outside the run folder.",
        AgentErrorCode.RunLocked => "Another operation is using this agent run.",
        AgentErrorCode.StateCorrupt => "The saved agent run state could not be read.",
        AgentErrorCode.StateMissing => "The saved agent run state is missing.",
        AgentErrorCode.RunStorageFailure => "The agent could not access its run storage.",
        AgentErrorCode.BudgetExhausted => "The agent run has used its budget.",
        AgentErrorCode.DeadlineExpired => "The agent run reached its deadline.",
        AgentErrorCode.ProposalAlreadyDecided => "This proposal already has a decision.",
        AgentErrorCode.StaleRevision => "The agent run changed before this request could be applied.",
        AgentErrorCode.RunFinalized => "This agent run has already been finalized.",
        AgentErrorCode.RevisionNotFound => "The requested agent revision could not be found.",
        AgentErrorCode.RevisionPreviewNotFound => "The requested agent revision preview could not be found.",
        AgentErrorCode.RevisionRejected => "The run store refused this proposal: it failed a validation or evaluation check.",
        AgentErrorCode.RevisionEvidenceMissing => "The run store refused this proposal: evidence it needs is missing or could not be verified.",
        AgentErrorCode.RevisionExplorationOnly => "The run store refused this proposal: it was evaluated for exploration only.",
        AgentErrorCode.RulingsUnavailable => "Card rulings are not available for this run. Check the rulings folder setting.",
        AgentErrorCode.OwnerRulingProtected => "The agent cannot change a ruling you saved. Change it yourself if you want a different ruling.",
        _ => outcome switch
        {
            AgentWorkbenchOutcome.Succeeded => "The agent request completed.",
            AgentWorkbenchOutcome.MalformedInput => "Check the inputs for this agent request.",
            AgentWorkbenchOutcome.Rejected => "The agent rejected this request.",
            AgentWorkbenchOutcome.Exhausted => "The agent ran out of budget or time.",
            AgentWorkbenchOutcome.Stale => "The agent run changed before the request could be completed.",
            AgentWorkbenchOutcome.Cancelled => "The agent request was cancelled.",
            AgentWorkbenchOutcome.TimedOut => "The agent request timed out.",
            AgentWorkbenchOutcome.NotConnected => "Studio could not connect to the agent CLI.",
            _ => "The agent could not complete this request."
        }
    };

    /// <summary>Describes an envelope schema mismatch and identifies the selected CLI.</summary>
    internal static string SchemaMismatch(string? received, string cliPath) =>
        $"The agent CLI and Studio do not match. Studio expected envelope schema version 1 and received {received ?? "none"}. CLI: {cliPath}.";

    /// <summary>Removes paths, secret values and control characters, and bounds the output length.</summary>
    internal static string Scrub(string? text, string? runRoot, string? apiKeyFile = null) =>
        Scrub(text, runRoot, out _, apiKeyFile);

    /// <summary>Scrubs CLI text and flags missing secret values or truncated input.</summary>
    internal static string Scrub(string? text, string? runRoot, out bool missingSecretValue, string? apiKeyFile = null)
    {
        missingSecretValue = false;
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        try
        {
            missingSecretValue = text.Length > InputLimit;
            var keyFilePattern = KeyFilePattern(apiKeyFile);
            var limit = Math.Min(text.Length, InputLimit);
            var keyFileStraddlesLimit = false;
            if (missingSecretValue && keyFilePattern is not null)
            {
                foreach (Match keyFile in keyFilePattern.Matches(text))
                {
                    if (keyFile.Index >= limit)
                    {
                        break;
                    }

                    if (keyFile.Index + keyFile.Length > limit)
                    {
                        limit = keyFile.Index;
                        keyFileStraddlesLimit = true;
                        break;
                    }
                }
            }

            var scrubbed = Controls.Replace(text[..limit]
                .Replace("\r\n", "\n").Replace('\r', '\n'), string.Empty);

            var pattern = Placeholders + "|" + SecretMarkers + "|" + PathMarkers;
            if (!string.IsNullOrWhiteSpace(runRoot))
            {
                var trimmedRoot = runRoot.TrimEnd('\\', '/');
                if (trimmedRoot.Length > 0 && !(trimmedRoot.Length == 2 && trimmedRoot[1] == ':' && char.IsAsciiLetter(trimmedRoot[0])))
                {
                    runRoot = trimmedRoot;
                }

                var rootPattern = string.Join(@"[\\/]", runRoot.Split('\\', '/').Select(Regex.Escape));
                pattern = Placeholders + "|" + SecretMarkers + "|(?<root>" + rootPattern +
                    """(?=[\\/]|["']?$))|""" + PathMarkers + "|" + rootPattern;
            }

            var output = new StringBuilder();
            var start = 0;
            while (true)
            {
                var end = scrubbed.IndexOf('\n', start);
                var line = end < 0 ? scrubbed[start..] : scrubbed[start..end];
                var marker = Regex.Match(line, pattern, Options, MatchTimeout);
                while (marker.Success && marker.Groups["placeholder"].Success)
                {
                    marker = marker.NextMatch();
                }

                var secret = marker.Groups["assignment"].Success || marker.Groups["credential"].Success;
                var cut = !marker.Success ? line.Length : secret ? marker.Index + marker.Length : marker.Index;
                var copied = 0;

                // Detect markers first and redact key file echoes in the portion that would be kept.
                for (var keyFile = keyFilePattern?.Match(line);
                    keyFile is { Success: true } && keyFile.Index <= cut;
                    keyFile = keyFile.NextMatch())
                {
                    output.Append(line.AsSpan(copied, keyFile.Index - copied)).Append("<redacted>");
                    copied = keyFile.Index + keyFile.Length;
                }

                if (copied <= cut)
                {
                    output.Append(line.AsSpan(copied, cut - copied));
                    if (secret || (!marker.Success && end < 0 && keyFileStraddlesLimit))
                    {
                        output.Append("<redacted>");
                    }
                    else if (marker.Success)
                    {
                        output.Append(marker.Groups["root"].Success ? "<run root>" : "<path>");
                    }
                }

                if (marker.Groups["assignment"].Success &&
                    line[cut..].All(character => char.IsWhiteSpace(character) || character is '\\' or '"' or '\''))
                {
                    missingSecretValue = true;
                    break;
                }

                if (end < 0)
                {
                    break;
                }

                output.Append('\n');
                if (output.Length >= OutputLimit)
                {
                    return Cap(output.ToString(), end + 1 < scrubbed.Length);
                }

                start = end + 1;
            }

            return Cap(output.ToString());
        }
        catch (RegexMatchTimeoutException)
        {
            missingSecretValue = true;
            return "<redacted>";
        }
    }

    /// <summary>Redacts the configured key file path while preserving other text.</summary>
    internal static string RedactKeyFile(string text, string? apiKeyFile)
    {
        try
        {
            return ReplaceKeyFile(text, KeyFilePattern(apiKeyFile));
        }
        catch (RegexMatchTimeoutException)
        {
            return "<redacted>";
        }
    }

    /// <summary>Checks whether diagnostic text contains the configured key file path.</summary>
    internal static bool ContainsKeyFile(string text, string? apiKeyFile)
    {
        try
        {
            return KeyFilePattern(apiKeyFile)?.IsMatch(text) == true;
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    private static Regex? KeyFilePattern(string? apiKeyFile) =>
        string.IsNullOrWhiteSpace(apiKeyFile) ? null :
            new Regex(string.Join(@"[\\/]+", apiKeyFile.Trim().Split('\\', '/').Select(Regex.Escape)),
                Options, MatchTimeout);

    private static string ReplaceKeyFile(string text, Regex? pattern) =>
        pattern?.Replace(text, "<redacted>") ?? text;

    /// <summary>Identifies a standalone argument that introduces a secret in later arguments.</summary>
    internal static bool IsSecretName(string argument)
    {
        try
        {
            return SecretName.IsMatch(argument);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    /// <summary>Bounds text to 500 characters, including the truncation ellipsis.</summary>
    internal static string Cap(string text) => Cap(text, false);

    private static string Cap(string text, bool hasMore) =>
        !hasMore && text.Length <= OutputLimit ? text : text[..(OutputLimit - 1)] + "…";
}
