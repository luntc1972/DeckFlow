using System.Text.RegularExpressions;
using DeckFlow.Core.Analysis;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

public static partial class GoldfishCardProfiler
{
    private static readonly Regex SentenceBoundary = Pattern(@"[.!?]\s*");
    private static readonly Regex LandEntry = Pattern(@"\benters (?:the battlefield )?(?:tapped|untapped)\b");
    private static readonly Regex ManaInstruction = Pattern(
        @"^(?:\{T\}:\s*)?add (?:\{[WUBRGC]\}(?:\s*(?:,|or)?\s*\{[WUBRGC]\})*|(?:one|two|three|four|five|six|[1-6]) mana of any (?:one )?color)");

    // Supported searches already shuffle. Revealing has no effect on target selection, and mana is spent on our turn.
    private static readonly Regex NeutralRider = Pattern(
        @"^(?:(?:then )?shuffle|activate only as a sorcery|reveal it)$");

    private static string[] OracleLines(string text) =>
        text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static GoldfishOracleLine ReadLine(GoldfishCard card, string type, string line,
        List<(int Start, int End)>? spans, bool land, bool backFace = false)
    {
        bool spacecraft = !backFace && card.Station is not null;
        string text = line;
        bool read = spacecraft && GoldfishStation.TryTier(line, out _, out text);
        if (!read)
        {
            text = line;
        }

        bool unread = false;
        int offset = line.Length - text.Length;
        foreach (string sentence in SentenceBoundary.Split(text))
        {
            if (sentence.Length == 0)
            {
                continue;
            }

            int sentenceStart = line.IndexOf(sentence, offset, StringComparison.Ordinal);
            offset = sentenceStart + sentence.Length;
            string clause = sentence.Trim();
            if ((!backFace && ReadsSentence(card, type, clause)) || (read && NeutralRider.IsMatch(clause)))
            {
                read = true;
                continue;
            }

            if (!backFace && !clause.Contains(':'))
            {
                string[] keywords = clause.Split(',');
                if (keywords.Any(IsCoveredKeyword))
                {
                    read = true;
                    unread |= !keywords.All(IsCoveredKeyword);
                    continue;
                }
            }

            int actionOffset = sentenceStart;
            foreach (string instruction in GoldfishOracle.ActionBoundary.Split(sentence))
            {
                string action = instruction.Trim().TrimEnd(',');
                if (action.Length == 0)
                {
                    continue;
                }

                int start = line.IndexOf(action, actionOffset, StringComparison.Ordinal);
                int end = start + action.Length;
                actionOffset = end;
                int claimedEnd = start;
                if (spans is not null)
                {
                    foreach (var span in spans)
                    {
                        if (span.Start <= start && span.End > start)
                        {
                            claimedEnd = Math.Max(claimedEnd, span.End);
                        }
                    }
                }

                if (land && LandEntry.IsMatch(action))
                {
                    claimedEnd = end;
                }
                else if (land ? card.LandMana.Amount > 0 :
                    card.PermanentMana.Amount > 0 || card.RitualMana.Amount > 0 || card.SacrificeMana.Amount > 0)
                {
                    Match mana = ManaInstruction.Match(action);
                    if ((!backFace && card.SacrificeMana.Amount > 0 && SacrificeForMana.IsMatch(action + "."))
                        || (!backFace && card.PermanentMana.Amount > 0 && Signet.IsMatch(action + ".")))
                    {
                        claimedEnd = end;
                    }
                    else if (mana.Success && (action.StartsWith("{T}", StringComparison.Ordinal)
                        || (!backFace && card.RitualMana.Amount > 0)))
                    {
                        claimedEnd = Math.Max(claimedEnd, start + mana.Length);
                    }
                }

                if (claimedEnd >= end || ((read || claimedEnd > start)
                    && NeutralRider.IsMatch(line[claimedEnd..end].Trim(' ', ',', ';'))))
                {
                    read = true;
                }
                else
                {
                    read |= claimedEnd > start;
                    unread = true;
                }
            }
        }

        return new GoldfishOracleLine(line, read
            ? unread ? GoldfishLineStatus.PartlyRead : GoldfishLineStatus.Read
            : GoldfishLineStatus.Unread);
    }

    private static bool ReadsSentence(GoldfishCard card, string type, string sentence) =>
        (card.IsTargetedRemoval && DeckStatClassifier.IsTargetedRemovalCard(type, sentence))
        || (card.IsSweeper && DeckStatClassifier.IsBoardWipeCard(sentence))
        || (card.Answers.HasFlag(Answer.Counterspell) && DeckStatClassifier.IsCounterspellCard(sentence))
        || (card.Answers.HasFlag(Answer.TargetedRemoval) && InstantTargetProtection.IsMatch(sentence))
        || (card.Answers.HasFlag(Answer.Destroy) && InstantDestroyProtection.IsMatch(sentence))
        || (card.HasBoardProtection && DeckStatClassifier.IsProtectionCard(string.Empty, sentence))
        || (card.IsEvasive && Unblockable.IsMatch(sentence + "."))
        || (card.StationMultiplier > 1 && GoldfishStation.Multiplier(sentence) > 1)
        || (card.SpacecraftEntryCharge > 0 && GoldfishStation.EntryCharge(sentence) > 0);

    private static bool IsCoveredKeyword(string text) =>
        GoldfishKeywordTable.Find(text) is
        {
            Section: GoldfishKeywordTable.Section.Ability,
            Status: GoldfishKeywordTable.Status.Played or GoldfishKeywordTable.Status.NoEffectHere,
        };
}
