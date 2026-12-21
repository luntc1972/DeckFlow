using System.Net;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Knowledge.Discovery;

namespace DeckFlow.Core.Tests.AgentTools;

internal sealed class DiscoverToolFixture : IDisposable, ICardDiscoveryService
{
    private readonly AgentToolTestHost _host = new();

    public StringWriter Stdout { get; } = new();
    public StringWriter Stderr { get; } = new();
    public CategoryKnowledgeHealth Health => _host.Health;
    public CardDiscoveryRequest? Request { get; private set; }
    public string ApiKey
    {
        get => _host.ApiKey;
        set => _host.ApiKey = value;
    }
    public HttpStatusCode PreflightStatus
    {
        get => _host.PreflightStatus;
        set => _host.PreflightStatus = value;
    }
    public int PreflightCalls => _host.PreflightCalls;
    public Exception? Failure { get; set; }
    public Action<CategoryKnowledgeHealth>? DuringDiscovery { get; set; }
    public CardDiscoveryResult Result { get; set; } = new(["Kinnan, Bonder Prodigy"], ["G", "U"], "ramp", "id<=gu",
        [new DiscoveryCandidate("Llanowar Elves", "oracle-id", "printing-id", 1, "Creature — Elf Druid", "{T}: Add {G}.",
            ["G"], "legal", ["ramp"], ["classifier"], 4, 3, ["Mana dorks"])], 1,
        new Dictionary<string, int>(), false, ["search warning"]);

    public Task<int> InvokeAsync(string arguments, string input = "")
        => _host.InvokeWithKnowledgeAsync<ICardDiscoveryService>(arguments, this, Stdout, Stderr, new StringReader(input));

    public Task<CardDiscoveryResult> DiscoverAsync(CardDiscoveryRequest request, CancellationToken cancellationToken = default)
    {
        Request = request;
        DuringDiscovery?.Invoke(Health);
        return Failure is null ? Task.FromResult(Result) : Task.FromException<CardDiscoveryResult>(Failure);
    }

    public void Dispose()
    {
        _host.Dispose();
        Stdout.Dispose();
        Stderr.Dispose();
    }

}
