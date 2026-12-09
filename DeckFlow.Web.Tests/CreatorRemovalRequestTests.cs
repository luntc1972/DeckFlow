using System.Diagnostics;
using System.IO;
using DeckFlow.Web.Controllers;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.ObjectPool;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class CreatorRemovalRequestTests
{
    [Fact]
    public async Task Feedback_RejectsNewCreatorRemoval_AndFormHasNoOption()
    {
        var controller = BuildController(out var store);
        var submission = new FeedbackSubmission { Type = FeedbackType.CreatorRemoval, Message = "Remove content." };
        var result = await controller.Index(submission, CancellationToken.None);
        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.Null(store.LastSubmission);

        var model = Assert.IsType<FeedbackSubmission>(Assert.IsType<ViewResult>(controller.Index("creator-removal")).Model);
        Assert.Equal(FeedbackType.Comment, model.Type);
        var html = await RenderFeedbackViewAsync(model, controller.ViewData.ModelState);
        Assert.DoesNotContain("Creator removal request</option>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HistoricalCreatorRemovalFeedback_StillLoads()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"creator-removal-{Guid.NewGuid():N}.db");
        try
        {
            var store = new FeedbackStore(databasePath);
            var id = await store.AddAsync(
                new FeedbackSubmission { Type = FeedbackType.CreatorRemoval, Message = "Please remove this creator content." },
                new FeedbackRequestContext(null, null, "/content-kb/123", "test"));

            var item = await store.GetAsync(id);

            Assert.NotNull(item);
            Assert.Equal(FeedbackType.CreatorRemoval, item.Type);
            Assert.Equal("/content-kb/123", item.PageUrl);
            var controller = new DeckFlow.Web.Controllers.Admin.AdminFeedbackController(store);
            var list = Assert.IsType<DeckFlow.Web.Controllers.Admin.AdminFeedbackListViewModel>(Assert.IsType<ViewResult>(await controller.Index()).Model);
            Assert.Contains(list.Items, row => row.Type == FeedbackType.CreatorRemoval);
            Assert.Equal(item.Type, Assert.IsType<FeedbackItem>(Assert.IsType<ViewResult>(await controller.Detail(id)).Model).Type);
        }
        finally
        {
            if (File.Exists(databasePath))
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearPool(new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.GetFullPath(databasePath)}"));
                File.Delete(databasePath);
            }
        }
    }

    private static FeedbackController BuildController(out FakeFeedbackStore store)
    {
        store = new FakeFeedbackStore();
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("deckflow.gg");
        return new FeedbackController(store, new FakeVersionService())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new FakeTempDataProvider()),
        };
    }

    private static async Task<string> RenderFeedbackViewAsync(FeedbackSubmission model, ModelStateDictionary modelState)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ObjectPoolProvider, DefaultObjectPoolProvider>();
        services.AddSingleton<DiagnosticListener>(_ => new DiagnosticListener("DeckFlow.Web.Tests"));
        services.AddSingleton<DiagnosticSource>(provider => provider.GetRequiredService<DiagnosticListener>());
        services.AddSingleton<IWebHostEnvironment>(CreateHostingEnvironment());
        services.AddSingleton<IHostEnvironment>(provider => provider.GetRequiredService<IWebHostEnvironment>());
        services.AddLogging();
        services.AddDataProtection();
        services.AddControllersWithViews().AddApplicationPart(typeof(FeedbackController).Assembly);

        using var serviceProvider = services.BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = serviceProvider };
        httpContext.Request.Path = "/feedback";
        var routeData = new RouteData(new RouteValueDictionary(new Dictionary<string, object?> { ["controller"] = "Feedback" }));
        routeData.Routers.Add(new FeedbackRouter());
        var actionContext = new ActionContext(httpContext, routeData, new ActionDescriptor());
        var viewResult = serviceProvider.GetRequiredService<IRazorViewEngine>().FindView(actionContext, "Index", isMainPage: false);
        Assert.True(viewResult.Success, "Feedback view was not found.");
        var viewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), modelState) { Model = model };
        await using var writer = new StringWriter();
        var viewContext = new ViewContext(actionContext, viewResult.View!, viewData, new TempDataDictionary(httpContext, new FakeTempDataProvider()), writer, new HtmlHelperOptions());

        await viewResult.View!.RenderAsync(viewContext);
        return writer.ToString();
    }

    private static IWebHostEnvironment CreateHostingEnvironment() => new TestWebHostEnvironment
    {
        ApplicationName = typeof(FeedbackController).Assembly.GetName().Name ?? "DeckFlow.Web",
        ContentRootPath = AppContext.BaseDirectory,
        ContentRootFileProvider = new NullFileProvider(),
        EnvironmentName = Environments.Development,
        WebRootPath = AppContext.BaseDirectory,
        WebRootFileProvider = new NullFileProvider(),
    };

    private sealed class FakeFeedbackStore : IFeedbackStore
    {
        public FeedbackSubmission? LastSubmission { get; private set; }
        public FeedbackRequestContext? LastContext { get; private set; }

        public Task<long> AddAsync(FeedbackSubmission submission, FeedbackRequestContext context, CancellationToken cancellationToken = default)
        {
            LastSubmission = submission;
            LastContext = context;
            return Task.FromResult(1L);
        }

        public Task<FeedbackItem?> GetAsync(long id, CancellationToken ct = default) => Task.FromResult<FeedbackItem?>(null);
        public Task<IReadOnlyList<FeedbackItem>> ListAsync(FeedbackListQuery query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<FeedbackItem>>(Array.Empty<FeedbackItem>());
        public Task<int> CountAsync(FeedbackStatus? status, FeedbackType? type, CancellationToken ct = default) => Task.FromResult(0);
        public Task<IReadOnlyDictionary<FeedbackStatus, int>> CountsByStatusAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<FeedbackStatus, int>>(new Dictionary<FeedbackStatus, int>());
        public Task UpdateStatusAsync(long id, FeedbackStatus status, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteAsync(long id, CancellationToken ct = default) => Task.CompletedTask;
        public string HashIp(string? ip) => ip ?? string.Empty;
    }

    private sealed class FakeVersionService : IVersionService
    {
        public string GetVersion() => "test-version";
    }

    private sealed class FakeTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
        public string ContentRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = null!;
        public string WebRootPath { get; set; } = string.Empty;
    }

    private sealed class FeedbackRouter : IRouter
    {
        public VirtualPathData? GetVirtualPath(VirtualPathContext context) => new(this, "/feedback");

        public Task RouteAsync(RouteContext context) => Task.CompletedTask;
    }
}
