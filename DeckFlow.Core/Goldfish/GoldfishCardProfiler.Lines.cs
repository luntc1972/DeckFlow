using System.Text.RegularExpressions;
using DeckFlow.Core.Analysis;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Classifies Oracle text according to the clauses represented in a card profile.</summary>
public static partial class GoldfishCardProfiler
{
    private static readonly Regex SentenceBoundary = Pattern(@"[.!?]\s*");
    private static readonly Regex LandEntry = Pattern(@"\benters (?:the battlefield )?(?:tapped|untapped)\b");
    private static readonly Regex ManaInstruction = Pattern(
        @"^(?:\{T\}:\s*)?add (?:\{[WUBRGC]\}(?:\s*(?:,|or)?\s*\{[WUBRGC]\})*|(?:one|two|three|four|five|six|[1-6]) mana of any (?:one )?color)");

    // Only ignore instructions that cannot change this model: library ordering is abstracted,
    // searches already shuffle, colors come from the deck, and rivals do not use cards or mana.
    private static readonly Regex NeutralRider = Pattern(
        @"^(?:then )?(?:(?:you may )?shuffle(?: (?:your|their|that player's) library)?|if you search your library this way, shuffle(?: your library)?"
        + @"|activate only as a sorcery|reveal it|(?:scry|surveil) [0-9]+|you have no maximum hand size"
        + @"|look at the top (?:[0-9]+|one|two|three|four|five|six|seven|eight|nine|ten) cards? of your library(?: and|, then) put (?:it|them) back in any order"
        + @"|(?:they|it) can['’]t be regenerated|in your commander's color identity"
        + @"|(?:its controller|that player|an opponent) (?:may )?(?:draws? (?:a|one|two|three|four|five|six|seven|eight|nine|ten|[0-9]+) cards?"
        + @"|gains? (?:one|two|three|four|five|six|seven|eight|nine|ten|[0-9]+) life|adds? (?:(?:\{[WUBRGC]\})+|(?:one|[0-9]+) mana)(?: of any color)?"
        + @"|creates? (?:a|an|one|two|three|[0-9]+) (?:[0-9]+/[0-9]+ )?(?:(?!(?:and|then|you)\b)[a-z]+ )+tokens?"
        + @"|(?:searches|search) (?:their|that player's) library for (?:a|one) (?:basic )?land card, (?:puts|put) (?:it|that card) onto the battlefield(?: tapped)?,? (?:then )?shuffles?))$");

    /// <summary>Splits Oracle text into the normalized lines used by the profiler.</summary>
    private static string[] OracleLines(string text) =>
        text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Determines which parts of an Oracle line the native model covers.</summary>
    private static GoldfishOracleLine ReadLine(GoldfishCard card, string type, string line,
        List<(int Start, int End)>? spans, bool land, bool backFace = false,
        (bool Counterspell, bool Removal) newAnswers = default)
    {
        if (!backFace && ((card.PowerFromLandNames && GoldfishOracle.LandNamePower.IsMatch(line))
            || (card.TypedTarget is { Removal: not null } target && target.CoversLine(line))
            || (card.TableInteraction.TargetRule is { Action: GoldfishTargetProfile.Operation.PhaseOut } phase
                && phase.CoversLine(line))))
        {
            return new GoldfishOracleLine(line, GoldfishLineStatus.Read);
        }

        if (!backFace && card.CastingRestrictions.Count > 0)
        {
            string normalized = GoldfishCastingRestrictions.Normalize(line);
            if (card.CastingRestrictions.FirstOrDefault(rule => rule.Line == normalized) is { } restriction)
            {
                var status = restriction.ActivationTypes == CardType.None ? GoldfishLineStatus.Read : GoldfishLineStatus.PartlyRead;
                return new GoldfishOracleLine(line, status);
            }
        }

        if (!backFace && card.CannotBlock && line == "This creature can't block.")
        {
            return new GoldfishOracleLine(line, GoldfishLineStatus.Read);
        }

        bool spacecraft = !backFace && card.Station is not null;
        string text = line;
        bool tier = spacecraft && GoldfishStation.TryTier(line, out _, out text);
        bool read = false;
        if (!tier)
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
            if ((!backFace && ReadsSentence(card, type, clause, newAnswers)) || NeutralRider.IsMatch(clause))
            {
                read = true;
                continue;
            }

            if (!backFace && !clause.Contains(':'))
            {
                if (GoldfishKeywordTable.Find(clause) is { Name: "Partner" })
                {
                    read = true;
                    continue;
                }

                string[] keywords = clause.Split(',');
                if (!card.HasDefender && clause.Contains("defender", StringComparison.OrdinalIgnoreCase)
                    && keywords.Any(static keyword => GoldfishKeywordTable.Find(keyword) is { Name: "Defender" }))
                {
                    unread = true;
                    continue;
                }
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

                if (!backFace && (GoldfishOracle.Kicker.IsMatch(action)
                    || GoldfishOracle.KickedRider.IsMatch(action)
                    || (action.Contains(',') && GoldfishOracle.KickedRider.IsMatch(action[(action.IndexOf(',') + 1)..].TrimStart()))
                    || (card.CyclingCost is not null && GoldfishOracle.Cycling.IsMatch(action))
                    || (card.WarpCost is not null && GoldfishOracle.Warp.IsMatch(line.Trim()))))
                {
                    claimedEnd = end;
                }

                if (claimedEnd >= end || ((tier || read || claimedEnd > start)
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

        return new GoldfishOracleLine(line, tier || read
            ? unread ? GoldfishLineStatus.PartlyRead : GoldfishLineStatus.Read
            : GoldfishLineStatus.Unread)
        {
            OnlyTierRead = tier && unread && !read,
        };
    }

    /// <summary>Checks whether native card and interaction rules cover a complete sentence.</summary>
    private static bool ReadsSentence(GoldfishCard card, string type, string sentence,
        (bool Counterspell, bool Removal) newAnswers) =>
        sentence.Equals("You may look at the top card of your library any time", StringComparison.OrdinalIgnoreCase)
        || (card.IsTargetedRemoval && !newAnswers.Removal && DeckStatClassifier.IsTargetedRemovalCard(type, sentence))
        || (newAnswers.Removal && GoldfishAnswerWording.IsRemoval(sentence))
        || (card.IsSweeper && DeckStatClassifier.IsBoardWipeCard(sentence))
        || (card.TableInteraction.Kind == TableRemoval.Kind.PlayerBounce && card.TypedTarget?.Target == GoldfishTargetProfile.Subject.Player)
        || (card.Answers.HasFlag(Answer.Counterspell) && !newAnswers.Counterspell && DeckStatClassifier.IsCounterspellCard(sentence))
        || (newAnswers.Counterspell && GoldfishAnswerWording.IsCounterspell(sentence))
        || TableCounterspell.ReadsAnswerRider(card, sentence)
        || (card.Answers.HasFlag(Answer.TargetedRemoval) && InstantTargetProtection.IsMatch(sentence))
        || (card.Answers.HasFlag(Answer.Destroy) && InstantDestroyProtection.IsMatch(sentence))
        || (card.HasBoardProtection && DeckStatClassifier.IsProtectionCard(string.Empty, sentence))
        || (card.IsEvasive && Unblockable.IsMatch(sentence + "."))
        || (card.UntapsFirstTap && FirstTapUntap.IsMatch(sentence))
        || (card.CounterMultiplier > 1 && CounterMultiplier.IsMatch(sentence))
        || (card.TapCounterBonus > 0 && ReadsTapCounterBonus(sentence, card.Name))
        || (card.FreeWithCommander && FreeWithCommander.IsMatch(sentence))
        || (card.StationMultiplier > 1 && GoldfishStation.Multiplier(sentence) > 1)
        || (card.PowerFromLandNames && GoldfishOracle.LandNamePower.IsMatch(sentence))
        || (card.SpacecraftEntryCharge > 0 && GoldfishStation.EntryCharge(sentence) > 0);

    private static bool IsDefenderLine(string line)
    {
        string[] keywords = line.Split(',', StringSplitOptions.TrimEntries);
        return keywords.Contains("Defender", StringComparer.OrdinalIgnoreCase)
            && keywords.All(keyword => GoldfishKeywordTable.Find(keyword) is { Section: GoldfishKeywordTable.Section.Ability });
    }

    /// <summary>Checks whether the simulator accounts for the keyword's effect.</summary>
    private static bool IsCoveredKeyword(string text) =>
        GoldfishKeywordTable.Find(text) is
        {
            // These keywords require a validated front-face ability.
            Name: not "Transmute" and not "Vanishing" and not "Extort",
            Section: GoldfishKeywordTable.Section.Ability,
            Status: GoldfishKeywordTable.Status.Played or GoldfishKeywordTable.Status.NoEffectHere,
        };
}
