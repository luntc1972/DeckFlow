using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Controllers.Api;
using DeckFlow.Web.Services;
using DeckFlow.Core.Integration.CategoryKnowledgeApi;
using Microsoft.AspNetCore.Mvc.Routing;
using Xunit;

namespace DeckFlow.Core.Tests.CategoryKnowledgeApi;

public sealed class CategoryKnowledgeApiContractTests
{
    // Why: mirrors the site's MVC JSON settings (web defaults plus the enum converter Program.cs adds).
    private static readonly JsonSerializerOptions ServerJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public void EveryAbstractReaderMethod_HasRouteExceptGetCategoryRows()
    {
        // Why: default-implemented members compose routed reads, so only abstract members need their own route.
        var readerMethods = typeof(ICategoryKnowledgeReader).GetMethods()
            .Where(method => method.IsAbstract)
            .Select(method => method.Name)
            .Where(name => name != nameof(ICategoryKnowledgeReader.GetCategoryRowsAsync))
            .ToHashSet(StringComparer.Ordinal);
        var routeConstants = typeof(CategoryKnowledgeApiRoutes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.Name != nameof(CategoryKnowledgeApiRoutes.Prefix))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);
        var controllerRoutes = typeof(CategoryKnowledgeApiController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Select(method => method.GetCustomAttribute<HttpMethodAttribute>()?.Template)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(readerMethods, CategoryKnowledgeHttpReader.RouteByMethod.Keys.ToHashSet(StringComparer.Ordinal));
        Assert.Equal(routeConstants, CategoryKnowledgeHttpReader.RouteByMethod.Values.ToHashSet(StringComparer.Ordinal));
        Assert.Equal(routeConstants, controllerRoutes);
    }

    [Fact]
    public void CommanderRowsResponse_RoundTripsWithServerJson()
    {
        var sent = new CommanderRowsResponse(new[] { new CategoryKnowledgeRow("Ramp", "Fire // Ice", 4, 2) }, Truncated: true);

        var received = JsonSerializer.Deserialize<CommanderRowsResponse>(JsonSerializer.Serialize(sent, ServerJson), CategoryKnowledgeHttpReader.JsonOptions)!;

        Assert.True(received.Truncated);
        Assert.Equal(sent.Rows, received.Rows);
    }

    [Fact]
    public void CardDeckTotals_RoundTripsWithServerJson()
    {
        var sent = new CardDeckTotals(9, new Dictionary<string, int> { ["Mainboard"] = 8, ["Sideboard"] = 1 });

        var received = JsonSerializer.Deserialize<CardDeckTotals>(JsonSerializer.Serialize(sent, ServerJson), CategoryKnowledgeHttpReader.JsonOptions)!;

        Assert.Equal(9, received.TotalDeckCount);
        Assert.Equal(sent.BoardDeckCounts.OrderBy(pair => pair.Key), received.BoardDeckCounts.OrderBy(pair => pair.Key));
    }

    [Fact]
    public void BoardRolesForNamesRequest_RoundTripsToServer()
    {
        var sent = new BoardRolesForNamesRequest(["Jötun Grunt", "Urza's Saga"], "maybeboard", 7, 0.25, 2);

        var received = JsonSerializer.Deserialize<BoardRolesForNamesRequest>(
            JsonSerializer.Serialize(sent, CategoryKnowledgeHttpReader.JsonOptions), ServerJson)!;

        Assert.Equal(sent.Names.AsEnumerable(), received.Names.AsEnumerable());
        Assert.Equal(sent.Board, received.Board);
        Assert.Equal(sent.MinimumDistinctDecks, received.MinimumDistinctDecks);
        Assert.Equal(sent.MinimumRoleShare, received.MinimumRoleShare);
        Assert.Equal(sent.MaximumRolesPerCard, received.MaximumRolesPerCard);
    }

    [Fact]
    public void CategoriesForNamesRequest_RoundTripsToServer()
    {
        var sent = new CategoriesForNamesRequest(new[] { "Jötun Grunt", "Urza's Saga" }, 0.15, 3);

        var received = JsonSerializer.Deserialize<CategoriesForNamesRequest>(JsonSerializer.Serialize(sent, CategoryKnowledgeHttpReader.JsonOptions), ServerJson)!;

        Assert.Equal(sent.Names, received.Names);
        Assert.Equal(0.15, received.MinimumObservationShare);
        Assert.Equal(3, received.MaximumCategoriesPerCard);
    }
}
