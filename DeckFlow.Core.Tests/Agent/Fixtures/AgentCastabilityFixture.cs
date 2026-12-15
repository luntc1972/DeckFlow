using DeckFlow.Core.Agent;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Tests.Agent.Fixtures;

internal sealed record AgentCastabilityFixture
{
    internal required AgentRunSpec Spec { get; init; }
    internal required AgentDeckRevision Revision { get; init; }
    internal required IReadOnlyDictionary<Guid, AgentCardFacts> Facts { get; init; }
    internal required IReadOnlyDictionary<Guid, string> Names { get; init; }
    internal required IReadOnlyList<CardFact> ReferenceFacts { get; init; }

    internal static AgentCastabilityFixture Create(
        IReadOnlyList<ScryfallCardData> spells,
        IReadOnlyList<ScryfallCardData>? commanders = null,
        int filler = 0)
    {
        var entries = new List<AgentCardQuantity>();
        var facts = new Dictionary<Guid, AgentCardFacts>();
        var names = new Dictionary<Guid, string>();
        var reference = new List<CardFact>();

        void Add(ScryfallCardData card, int quantity, AgentZone zone)
        {
            Guid id = Id(entries.Count + 1);
            entries.Add(new AgentCardQuantity { CardId = id, Quantity = quantity, Zone = zone });
            names.Add(id, card.Name);
            facts.Add(id, new AgentCardFacts
            {
                CardId = id,
                Name = card.Name,
                ManaCost = card.ManaCost,
                Layout = card.Layout,
                ProducedMana = card.ProducedMana,
                TypeLine = card.TypeLine,
                OracleText = card.OracleText,
                ColorIdentity = card.ColorIdentity,
                Faces = card.CardFaces?.Select(face => new AgentCardFaceFacts
                {
                    Name = face.Name ?? card.Name,
                    ManaCost = face.ManaCost,
                    TypeLine = face.TypeLine,
                    OracleText = face.OracleText,
                }).ToArray(),
            });
            reference.Add(ScryfallCardFactMapper.ToCardFact(card, quantity, zone == AgentZone.CommandZone));
        }

        foreach (ScryfallCardData commander in commanders ?? [])
        {
            Add(commander, 1, AgentZone.CommandZone);
        }

        foreach (ScryfallCardData spell in spells)
        {
            Add(spell, 1, AgentZone.MainDeck);
        }

        Add(new ScryfallCardData { Name = "Island", TypeLine = "Basic Land — Island", ProducedMana = ["U"] },
            36, AgentZone.MainDeck);
        if (filler > 0)
        {
            Add(Spell("Endless One", "{X}", 0, "Creature — Eldrazi"), filler, AgentZone.MainDeck);
        }

        return new AgentCastabilityFixture
        {
            Spec = new AgentRunSpec
            {
                RunId = Id(101),
                Commanders = entries.Where(entry => entry.Zone == AgentZone.CommandZone)
                    .Select((entry, slot) => new AgentCommanderSlot { CardId = entry.CardId, Slot = slot })
                    .ToArray(),
                Goals = [new AgentGoal { Kind = AgentGoalKind.Castability, Subject = "ignored" }],
                Authorization = new AgentRunAuthorization { KnowledgeSource = AgentProvider.Local },
                ToolSettings = new AgentToolSettings { Seed = 7351 },
            },
            Revision = new AgentDeckRevision { RevisionId = Id(102), Entries = entries.AsReadOnly() },
            Facts = facts,
            Names = names,
            ReferenceFacts = reference.AsReadOnly(),
        };
    }

    internal AgentCastabilityResult Measure() => AgentCastabilityMeasure.Measure(Spec, Revision, Facts, Names);

    internal Guid CardId(string name) => Names.Single(pair => pair.Value == name).Key;

    internal ManabaseDeck ClassifyReference() => ManabaseClassifier.Classify(ReferenceFacts,
        isSingleton: true, rampCreditV2: true, landRampSim: true, payLifeUntapped: true,
        checkLandUntapped: true, restrictedLands: false);

    internal static ScryfallCardData Spell(
        string name, string cost, int manaValue, string type = "Sorcery", string? text = null)
        => new() { Name = name, ManaCost = cost, Cmc = manaValue, TypeLine = type, OracleText = text };

    internal static Guid Id(int value) => new(value, 0, 0, new byte[8]);
}
