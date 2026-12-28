using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Commands;
using DeckFlow.Web.Services.Goldfish;
using Xunit;
using Xunit.Abstractions;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class SwapTestLiveTests(ITestOutputHelper output)
{
    private const string EnvGate = "DECKFLOW_LIVE_SWAP_TEST";
    private static readonly string[] WinotaCandidates =
    [
        "Goldnight Commander", "Hellrider", "Hero of Bladehold", "Adeline, Resplendent Cathar",
        "Zealous Conscripts", "Kiki-Jiki, Mirror Breaker", "Restoration Angel", "Felidar Guardian",
        "Karmic Guide", "Reveillark", "Sun Titan", "Goblin Bombardment", "Impact Tremors", "Aggravated Assault",
        "Sword of Feast and Famine", "Sword of Fire and Ice", "Skullclamp", "Grim Monolith",
        "Basalt Monolith", "Wurmcoil Engine",
    ];
    private static readonly string[] KenrithCandidates =
    [
        "Dualcaster Mage", "Twinflame", "Heat Shimmer", "Imperial Recruiter", "Aggravated Assault", "Bear Umbra",
        "Sword of Feast and Famine", "Savage Ventmaw", "Neheb, the Eternal", "Professional Face-Breaker",
        "Birgi, God of Storytelling", "Grinning Ignus", "Hullbreaker Horror", "Tidespout Tyrant",
        "Sensei's Divining Top", "Bolas's Citadel", "Mystic Forge", "Karmic Guide", "Reveillark", "Saffi Eriksdotter",
    ];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwentyCandidates_RequestCountAndTime(bool useWinota)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(EnvGate)))
        {
            return;
        }

        var directory = Directory.CreateTempSubdirectory("swap-test-live-");
        try
        {
            string deck = useWinota
                ? await File.ReadAllTextAsync(Path.Combine(GetRepoRoot(), "DeckFlow.Web", "e2e", "fixtures", "winota-cedh.txt"))
                : KenrithDeck;
            string commander = useWinota ? "Winota, Joiner of Forces" : "Kenrith, the Returned King";
            string outgoing = useWinota ? "Academy Rector" : "Demonic Consultation";
            string[] candidates = useWinota ? WinotaCandidates : KenrithCandidates;
            IReadOnlyList<CardSwap>[] variants = candidates.Select(name => (IReadOnlyList<CardSwap>)[new(outgoing, name)]).ToArray();
            var request = new SwapRequest(deck, commander, variants, []);
            var swapsFile = new SwapTestFile();

            var requests = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var timings = new ConcurrentQueue<RequestTiming>();
            var stopwatch = new Stopwatch();
            var budget = new AgentObservationRequestBudget(() => new RequestCounter(requests, timings, stopwatch)
            {
                InnerHandler = new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    AutomaticDecompression = DecompressionMethods.None,
                },
            }, maxNestedRequests: 1000);
            var options = new AgentToolHostOptions(AgentKnowledgeSource.Local, directory.FullName,
                AgentToolInvocation.DefaultContentRoot, null);
            await using var host = AgentToolHost.Build(options, budget, sealedFlags: new Dictionary<string, bool>(),
                needsLocalKnowledge: false);

            stopwatch.Start();
            var result = await SwapTestPipeline.RunAsync(request, 4, 1, swapsFile, useSavedReadings: false, host, null, default);
            stopwatch.Stop();

            foreach (var (hostname, count) in requests.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                output.WriteLine($"{hostname}: {count} requests");
            }

            TimeSpan lastResponse = TimeSpan.Zero;
            foreach (var timing in timings.OrderBy(timing => timing.Sent))
            {
                string duration = timing.Response is { } response
                    ? $"{(response - timing.Sent).TotalSeconds:F2}s"
                    : "no response";
                string bodyHash = timing.BodySha256 is { } hash ? $" SHA-256 {hash}" : "";
                output.WriteLine($"{timing.Sent.TotalSeconds:F2}s {duration} {timing.Method} {timing.Host} {timing.Path}{bodyHash}");
                if (timing.Response is { } received && received > lastResponse)
                {
                    lastResponse = received;
                }
            }

            int mainCount = timings.FirstOrDefault(timing => timing.MainCount.HasValue)?.MainCount ?? 0;
            output.WriteLine($"Names sent to the combo search: {mainCount}");
            output.WriteLine($"Seconds after the last response: {(stopwatch.Elapsed - lastResponse).TotalSeconds:F2}");

            int total = requests.Values.Sum();
            output.WriteLine($"Total requests: {total}");
            output.WriteLine($"Elapsed seconds: {stopwatch.Elapsed.TotalSeconds:F2}");
            output.WriteLine($"Variants: {result.Data.Variants.Count}");
            output.WriteLine($"Warnings: {string.Join(" | ", result.Warnings)}");

            Assert.InRange(total, 0, 8);
            Assert.InRange(stopwatch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(60));
            Assert.Equal(20, result.Data.Variants.Count);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static string GetRepoRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, ".editorconfig"))
                && File.Exists(Path.Combine(directory.FullName, "DeckFlow.sln")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Could not locate the DeckFlow repository.");
    }

    private sealed record RequestTiming(TimeSpan Sent, TimeSpan? Response, string Method, string Host, string Path,
        string? BodySha256, int? MainCount);

    private sealed class RequestCounter(
        ConcurrentDictionary<string, int> requests,
        ConcurrentQueue<RequestTiming> timings,
        Stopwatch stopwatch) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri uri = request.RequestUri!;
            string? bodySha256 = null;
            int? mainCount = null;
            if (uri.Host.Equals("backend.commanderspellbook.com", StringComparison.OrdinalIgnoreCase))
            {
                byte[] body = request.Content is { } content
                    ? await content.ReadAsByteArrayAsync(cancellationToken)
                    : [];
                bodySha256 = Convert.ToHexStringLower(SHA256.HashData(body));
                if (body.Length > 0)
                {
                    using var json = JsonDocument.Parse(body);
                    if (json.RootElement.TryGetProperty("main", out var main) && main.ValueKind == JsonValueKind.Array)
                    {
                        mainCount = main.GetArrayLength();
                    }
                }
            }

            requests.AddOrUpdate(uri.Host, 1, static (_, count) => count + 1);
            TimeSpan sent = stopwatch.Elapsed;
            TimeSpan? received = null;
            try
            {
                var response = await base.SendAsync(request, cancellationToken);
                received = stopwatch.Elapsed;
                return response;
            }
            finally
            {
                string path = Uri.UnescapeDataString(uri.PathAndQuery);
                timings.Enqueue(new(sent, received, request.Method.Method, uri.Host, path[..Math.Min(path.Length, 200)],
                    bodySha256, mainCount));
            }
        }
    }

    private const string KenrithDeck = """
        Commander
        1 Kenrith, the Returned King

        Deck
        1 Thassa's Oracle
        1 Demonic Consultation
        1 Tainted Pact
        1 Laboratory Maniac
        1 Jace, Wielder of Mysteries
        1 Underworld Breach
        1 Brain Freeze
        1 Lion's Eye Diamond
        1 Isochron Scepter
        1 Dramatic Reversal
        1 Basalt Monolith
        1 Grim Monolith
        1 Power Artifact
        1 Rings of Brighthearth
        1 Walking Ballista
        1 Heliod, Sun-Crowned
        1 Kiki-Jiki, Mirror Breaker
        1 Splinter Twin
        1 Deceiver Exarch
        1 Pestermite
        1 Felidar Guardian
        1 Restoration Angel
        1 Zealous Conscripts
        1 Conspicuous Snoop
        1 Village Bell-Ringer
        1 Corridor Monitor
        1 Food Chain
        1 Eternal Scourge
        1 Misthollow Griffin
        1 Squee, the Immortal
        1 Devoted Druid
        1 Vizier of Remedies
        1 Swift Reconfiguration
        1 Luxior, Giada's Gift
        1 Freed from the Real
        1 Pemmin's Aura
        1 Bloom Tender
        1 Priest of Titania
        1 Incubation Druid
        1 Faeburrow Elder
        1 Selvala, Heart of the Wilds
        1 Umbral Mantle
        1 Staff of Domination
        1 Sword of the Paruns
        1 Aetherflux Reservoir
        1 Temur Sabertooth
        1 Cloudstone Curio
        1 Deadeye Navigator
        1 Peregrine Drake
        1 Palinchron
        1 Great Whale
        1 Ghostly Flicker
        1 Archaeomancer
        1 Eternal Witness
        1 Displacer Kitten
        1 Teferi, Time Raveler
        1 Exquisite Blood
        1 Sanguine Bond
        1 Vito, Thorn of the Dusk Rose
        1 Marauding Blight-Priest
        1 Mikaeus, the Unhallowed
        1 Triskelion
        1 Phyrexian Altar
        1 Ashnod's Altar
        1 Altar of Dementia
        1 Viscera Seer
        1 Carrion Feeder
        1 Gravecrawler
        1 Rooftop Storm
        1 Blood Artist
        1 Zulaport Cutthroat
        1 Murderous Redcap
        1 Kitchen Finks
        1 Melira, Sylvok Outcast
        1 Cauldron Familiar
        1 Animate Dead
        1 Worldgorger Dragon
        1 Dance of the Dead
        1 Necromancy
        1 Nim Deathmantle
        1 Midnight Guard
        1 Presence of Gond
        1 Intruder Alarm
        1 Krark-Clan Ironworks
        1 Scrap Trawler
        1 Myr Retriever
        1 Sol Ring
        1 Mana Vault
        1 Command Tower
        1 City of Brass
        1 Mana Confluence
        1 Exotic Orchard
        1 Reflecting Pool
        3 Island
        1 Swamp
        1 Forest
        1 Plains
        """;
}
