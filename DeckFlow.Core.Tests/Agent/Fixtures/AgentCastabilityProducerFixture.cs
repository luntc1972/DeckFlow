using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Web.Services.Modular;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Core.Tests.Agent.Fixtures;

internal sealed class AgentCastabilityProducerFixture(Func<Guid, AgentCardFacts?> lookup) : IAgentCardFacts
{
    private readonly List<IReadOnlyList<Guid>> _batches = [];

    internal IReadOnlyList<IReadOnlyList<Guid>> Batches => _batches;

    internal Func<CancellationToken, Task>? BeforeResolveAsync { get; init; }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AgentCardFacts>?> ResolveAsync(IReadOnlyList<Guid> canonicalIds,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _batches.Add(canonicalIds.ToArray());
        if (BeforeResolveAsync is { } beforeResolve)
        {
            await beforeResolve(cancellationToken);
        }

        return canonicalIds.Select(lookup).OfType<AgentCardFacts>().ToArray();
    }

    /// <inheritdoc />
    public Task<AgentCardRulings?> GetRulingsAsync(Guid canonicalId, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("Castability does not request rulings.");

    internal static AgentCardFacts CardFacts(Guid id, string name, bool land, bool commander) => new()
    {
        CardId = id,
        Name = name,
        ManaCost = land ? "" : "{2}{U}",
        TypeLine = land ? "Basic Land — Island" : commander ? "Legendary Creature — Human Wizard" : "Sorcery",
        OracleText = land ? "{T}: Add {U}." : commander ? "" : "Draw two cards.",
        ColorIdentity = ["U"],
        Legalities = new Dictionary<string, string> { ["commander"] = "legal" },
        Faces = []
    };

    internal static AgentCastabilityGoalProducer Create(AgentWorkflowFixture run, AgentRoleCountProducerFixture transport,
        IReadOnlyDictionary<Guid, string> names, IAgentCardFacts? fake = null, bool reuseRoleFacts = true) =>
        new(run.Store, names, new FixedClock(),
            (spec, budget) => AgentToolHost.Build(
                new AgentToolHostOptions(AgentKnowledgeSource.Local, transport.DataDir, AppContext.BaseDirectory, null),
                budget, sealedFlags: spec.ToolSettings.FeatureFlags, needsLocalKnowledge: false,
                configureServices: services =>
                {
                    if (fake is not null)
                    {
                        services.AddSingleton(fake);
                    }
                    else if (!reuseRoleFacts)
                    {
                        services.AddSingleton<IAgentCardFacts>(provider => provider.GetRequiredService<AgentCommanderFactsResolver>());
                    }
                }),
            () => transport.CreateTransport(names));

    internal async Task CacheAsync(AgentWorkflowFixture run, string dataDir, Guid id)
    {
        var session = new AgentObservationSession(run.Store, run.RunId, dataDir, dataDir, new FixedClock(), _ => null,
            async (invocation, invoke, _, token) =>
            {
                using var services = new ServiceCollection().AddSingleton<IAgentCardFacts>(this).BuildServiceProvider();
                var outcome = await invoke(services, token);
                return new AgentToolEnvelope
                {
                    Tool = invocation.Tool,
                    KnowledgeSource = "local",
                    Data = outcome.Data,
                    Ok = outcome.ErrorMessage is null,
                };
            });

        var evidence = AgentWorkflowFixture.Value(await session.ObserveCardFactsAsync([id]));
        Assert.Equal(AgentEvidenceCompleteness.Complete, evidence.Completeness);
    }

    private sealed class FixedClock : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => AgentWorkflowFixture.Now;
    }
}
