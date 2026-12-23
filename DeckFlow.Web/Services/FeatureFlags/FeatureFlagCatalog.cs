namespace DeckFlow.Web.Services.FeatureFlags;

/// <summary>
/// Human-readable descriptions for the known runtime feature flags, surfaced on the
/// /Admin/Flags page so an operator can see what each toggle does without reading code.
/// Keep this in sync with the seed list in <see cref="FeatureFlagStore"/>; the
/// <c>FeatureFlagCatalogTests</c> guard fails if a seeded key has no description here.
/// Unknown keys (e.g. a flag added to the DB out-of-band) degrade gracefully to an empty
/// string via <see cref="Describe"/>.
/// </summary>
public static class FeatureFlagCatalog
{
    /// <summary>Retired feature keys retained only to identify historical persisted rows.</summary>
    // Why: hide historical rows and return 404 for toggles without deleting the database row.
    public static IReadOnlySet<string> RetiredKeys { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "content.kb.enabled",
        "tool.knowledge-base.enabled",
        "sync.directpush-gitbody",
        "sync.reconcile",
    };

    /// <summary>Flag key (dotted namespace) → one-line operator description.</summary>
    public static readonly IReadOnlyDictionary<string, string> Descriptions =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["service.scryfall-tagger.enabled"] =
                "Use the Scryfall oracle-tag bulk index to enrich category suggestions. Off falls back to the other suggestion sources.",
            ["tool.help.enabled"] =
                "Show the in-app Help section and its navigation link.",
            ["service.harvest-cron.enabled"] =
                "Run the scheduled background content-harvest job. Off pauses automated harvesting (manual harvest still works).",
            ["tool.categories.enabled"] =
                "Enable the Commander Categories page and the category-suggestion tools.",
            ["tool.manabase.enabled"] =
                "Enable the Mana Base analyzer tool and its navigation link.",
            ["tool.deck-analysis.enabled"] =
                "Enable the Deck Analysis tool that builds the ChatGPT deck-analysis prompt packet.",
            ["tool.deck-comparison.enabled"] =
                "Enable the Deck Comparison tool that builds the head-to-head comparison prompt for two decks.",
            ["tool.cedh-meta-gap.enabled"] =
                "Enable the cEDH Meta Gap tool that builds the prompt comparing a deck against the cEDH metagame.",
            ["tool.deck-sync.enabled"] =
                "Enable the Deck Sync tool (and its /api/deck/diff endpoint) that diffs two decks card-by-card.",
            ["tool.convert.enabled"] =
                "Enable the Convert tool that rewrites a decklist between Moxfield and Archidekt formats.",
            ["tool.deck-primer.enabled"] =
                "Enable the Deck Primer tool that generates a primer write-up prompt for a deck.",
            ["tool.deck-history.enabled"] =
                "Deck History tool: version a deck into a downloadable snapshot-history JSON file with notes, pair diffs, and an evolution prompt.",
            ["tool.cut-lab.enabled"] =
                "Cut Lab tool: intake an oversized (101–150 card) Commander pool, declare deck intent (primary/secondary plan, bracket, play experience), and lock cards, named packages, and role groups so later cut rounds can never propose them. Seeded OFF.",
            ["analysis.cut-lab.proven-equivalence"] =
                "Shows disclosure-only Cut Lab findings for distinct cards with identical complete Oracle profiles. " +
                "Never changes the cut tally, queue order, or which card is proposed. Seeded OFF.",
            ["tool.deck-modules.enabled"] =
                "Deck Modules tool: import one baseline deck, manually assign 2-4 named strategy alternatives with linked mana support, and compile a complete 100-card configuration with Commander checks against Scryfall card data (banned or not legal cards, copy limits and command zone color identity) and an exact swap/reset checklist. Session-scoped only, no saved projects. Seeded OFF.",
            ["service.scryfall-collection-cache.enabled"] =
                "Cache individual Scryfall cards/collection results in process memory (24h TTL). Off makes every lookup hit Scryfall as before. Seeded OFF.",
            ["tool.card-lookup.enabled"] =
                "Enable the Card Lookup tool that fetches Scryfall card details for a list of card names.",
            ["tool.mechanic-lookup.enabled"] =
                "Enable the Mechanic Lookup tool that finds cards matching a rules mechanic or keyword.",
            ["tool.judge-questions.enabled"] =
                "Enable the Judge Questions tool that builds rules-question prompts for a deck.",
            ["tool.commander-categories.enabled"] =
                "Enable the Commander Categories page and its commander-specific category lookup.",
            ["analysis.reference.full-oracle-text"] =
                "Include full Oracle rules text for reference cards in the deck-analysis prompt (larger but more precise).",
            ["analysis.reference.deck-stats"] =
                "Append computed deck statistics to the deck-analysis prompt.",
            ["analysis.manabase.accuracy"] =
                "Bundled manabase sim-accuracy improvements (mana quantity, repeatable-ramp credit, color-aware mulligan, land-ramp simulation, health-band headline floor, pay-life untapped lands, and MDFC land backs modeled as real lands).",
            ["analysis.manabase.health-band-castability"] =
                "Let the deck's weakest color affect the overall health rating: if that color's hardest spell is cast below the target (80% Casual, 88% cEDH), it counts as a color problem and can drop the verdict from Solid to Workable. On by default.",
            ["analysis.manabase.plain-language-verdict"] =
                "Show a plain-language 'Reading your deck' verdict, friendly one-line explanations for each manabase metric, and (Casual only) a ramp vs. draw slot-budget advisory. On by default; recommendations are heuristic and never change the land count, color counts, castability, or health rating.",
            ["analysis.manabase.commander-castability"] =
                "Shows command-zone castability - individual cast probability for each commander/partner/background, plus (Casual only) a companion's on-curve chance including the +3 generic 'to hand' rule tax (a heuristic); on by default.",
            ["analysis.manabase.tap-analyzer"] =
                "Surface untapped-source frequency and turn-1 untapped availability on the mana base page and its " +
                "paste artifact. Off = byte-identical output.",
            ["analysis.command-zone-awareness"] =
                "Names the full command zone - all partners/Background plus any companion as side metadata - in the /deck-analysis prompt for all three AI variants; off by default, output byte-identical when off.",
            ["tool.bracket.enabled"] =
                "Enable the Bracket Check tool — auto-classify a Commander deck into its official 1-5 bracket " +
                "and generate a balancer prompt. Off = byte-identical to pre-Phase-76.",
            ["analysis.multi-axis-score"] =
                "Show a four-axis Power/Speed/Control/Consistency score block in the deck-analysis " +
                "Step-3 results and include the score in all three prompt artifacts. Off = byte-identical.",
            ["analysis.interaction-audit"] =
                "Show the deck-analysis interaction and answers audit block - bucketed card-backed " +
                "interaction counts plus coverage-gap advisories - in the Step-3 readout and all " +
                "three prompt artifacts. Off = byte-identical to pre-Phase-79.",
            ["analysis.wincon-map"] =
                "Show the deck-analysis win-condition & combo map block - ranked combos, one-card-away " +
                "near-combos, an assembly-path count, a coarse assembly band, and closing cards - in the " +
                "Step-3 readout and all three prompt artifacts. Off = byte-identical to pre-Phase-80.",
            ["analysis.commander-category-norms"] =
                "Add a harvested commander-category norms block - up to 15 categories with the share of harvested " +
                "decks for the deck's commander that run each, plus the deck count and a LOW/MEDIUM/HIGH confidence " +
                "tier - to all three deck-analysis prompt artifacts. Omitted below 10 harvested decks or when the " +
                "lookup fails. Off = byte-identical to pre-Phase-5.",
            ["tool.primer.stale-flag"] =
                "Surface a 'deck changed since this primer was generated' stale banner on the Deck Primer " +
                "page, shown only on resume-without-rebuild when the current deck differs from the generated " +
                "primer's deck. Never auto-rebuilds or re-fetches. Off = byte-identical output and zips.",
            ["analysis.manabase.mulligan-eval"] =
                "Show the opening-hand / mulligan evaluator block on the mana base page and its paste " +
                "artifact - a keepable-hand band, London mulligan keep-depth process, and representative " +
                "openers with a per-play on-curve and has-a-plan read, all a heuristic consistency signal " +
                "derived from the existing simulation. Off = byte-identical output.",
            ["analysis.manabase.plan-presence"] =
                "Add a 'with a plan' line to the mana base opening-hand block and paste artifact: the share " +
                "of keepable openers holding a win-directed card (payoff / engine / tutor-combo / interaction) " +
                "castable on curve, with a per-role breakdown. Role coverage from your category knowledge + " +
                "Commander Spellbook + a heuristic; a consistency signal, not keep/mulligan advice. Turning it " +
                "on adds a per-analysis category lookup and a Commander Spellbook fetch. Off = byte-identical " +
                "output; note the same role-classification I/O still runs in cEDH when the " +
                "cedh-interaction-lens flag (seeded ON) is active.",
            ["analysis.manabase.keep-shapes"] =
                "Show the cEDH three-shape keep gate plus the casual curve-coverage line in the mana base " +
                "opening-hand block and paste artifact: headline mana-keepable and plan-keepable rates, " +
                "shape-labeled representative openers, a turn cap so a turn-6 payoff is never called workable, " +
                "the commander surfaced for commander-central decks, and a casual 'plays a spell on ~N of the " +
                "first 5 turns' read. cEDH gate + casual metric; off = byte-identical output.",
            ["analysis.manabase.focused-tier"] =
                "Show the Focused mid-power manabase mode between Casual and cEDH. Focused keeps the " +
                "Casual land target and display surfaces, but raises the color-support threshold from 80% to 85%. " +
                "Seeded OFF; off = byte-identical to today's two-mode UI and behavior.",
            ["analysis.cut-lab.sim-final-roles"] =
                "Cut Lab: the simulator takes each card's plan roles from the roles Cut Lab shows (categories, combos, tag roles, overrides) instead of its own classifier. Seeded OFF; off = unchanged simulator.",
            ["analysis.cut-lab.oracle-tag-roles"] =
                "Cut Lab: add Scryfall oracle-tag roles (interaction-mass, recursion, protection, draw) to cards and mark them in the UI. Seeded OFF; off = unchanged roles, cuts and simulator.",
            ["analysis.cut-lab.commander-floors"] =
                "Cut Lab: enable the commander-aware floor defaults layer on the role-floors table and floor resolution. " +
                "Seeded OFF; off = byte-identical to the pre-Phase-3 bracket-only UI and behavior.",
            ["analysis.cut-lab.functional-twins"] =
                "Cut Lab: surface the Slot Congestion structural finding - three or more unlocked, " +
                "non-commander cards sharing the same role, the same exact mana value, and the same primary " +
                "card type. This finding is disclosure-only: it is excluded from the cut-round tally, so turning " +
                "it ON cannot change which card Cut Lab proposes next, the queue order, or combo-protection " +
                "composition. Seeded OFF; off = no Slot Congestion finding is produced.",
            ["analysis.manabase.source-list"] =
                "Show two display-only disclosures inside the mana base untapped-sources lens: a full " +
                "mana-source list with pip letters plus a tapped-sources subset. Page HTML only; off = byte-identical output.",
            ["analysis.manabase.cedh-interaction-lens"] =
                "cEDH-only kill switch for the 'Early interaction' lens, the full castability table " +
                "exposure in cEDH mode, and the two prompt-artifact interaction blocks. Seeded ON; off = " +
                "byte-identical output.",
            ["analysis.manabase.ritual-burst-mana"] =
                "Credit instant/sorcery rituals as one-shot burst mana in cEDH and Focused castability. " +
                "Conditional rituals check eligible creature draws or lands on the cast attempt. Land sacrifice " +
                "only helps non-commander finishers. Land and color counts stay unchanged. Seeded OFF.",
            ["analysis.manabase.ritual-land-credit"] =
                "Apply a cEDH-only land-target credit for unconditional net-positive rituals when recommending land " +
                "count. Separate from analysis.manabase.ritual-burst-mana: this changes the strategic " +
                "land target, not the tactical castability burst sim. Off = byte-identical output.",
            ["analysis.manabase.scry-credit"] =
                "Credit qualifying cheap scry spells as +0.2 any-color effective sources per copy in " +
                "the analyzer's Karsten color-count lane only. Separate from the ≤2 MV ramp/draw land " +
                "credit, so draw+scry cards can count in both places; castability and land target stay unchanged. Off = byte-identical output.",
            ["analysis.manabase.colorless-snow"] =
                "Track true {C} and snow {S} costs as separate source-requirement categories. The " +
                "sim requires real colorless producers for {C} and snow permanents for {S}; off keeps " +
                "the historic colorless-pip drop path byte-identical.",
            ["analysis.manabase.restricted-lands"] =
                "Apply the restricted-land approximation for Cavern of Souls, Unclaimed Territory, " +
                "Ancient Ziggurat, and Nykthos, Shrine to Nyx, plus the related disclosure marker on " +
                "the mana base page. Discounts colored-source weight by deck composition; the deck's " +
                "land/source rows disclose the approximation when present. Off = byte-identical output.",
            ["analysis.manabase.cedh-land-target"] =
                "Enable the hybrid cEDH land target: keep the Karsten curve anchor, but drop the flat 28 " +
                "floor and optionally nudge toward the commander's committed cEDH land baseline when sample " +
                "size is deep enough. cEDH only; off = byte-identical output.",
            ["analysis.manabase.baseline"] =
                "Manabase: show the empirical community land baseline (per bracket) beside the Karsten target.",
        };

    /// <summary>
    /// Returns the operator description for <paramref name="key"/>, or an empty string when the
    /// key is not catalogued (so the view renders a blank cell rather than throwing).
    /// </summary>
    /// <param name="key">Dotted-namespace flag key.</param>
    public static string Describe(string key) =>
        Descriptions.TryGetValue(key, out string? description) ? description : string.Empty;
}
