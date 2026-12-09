using System.Reflection;
using System.Net.Http;
using System.Threading.RateLimiting;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi;
using Polly.Registry;
using Serilog;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Parsing;
using DeckFlow.Web.Configuration;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Infrastructure;
using DeckFlow.Web.Security;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Analytics;
using DeckFlow.Web.Services.Bracket;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.Edhrec;
using DeckFlow.Web.Services.Harvest;
using DeckFlow.Web.Services.PromptBuilders.Bracket;
using DeckFlow.Web.Services.Http;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Modular;
using Microsoft.Extensions.Options;

namespace DeckFlow.Web;

/// <summary>
/// Configures and starts the DeckFlow web application.
/// </summary>
public partial class Program
{
    /// <summary>
    /// Bootstraps the ASP.NET Core MVC app with Serilog and service registrations.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    public static async Task Main(string[] args)
    {
        try
        {
            var app = BuildApp(args);
            app.Logger.LogInformation("Manabase analysis processor count: {ProcessorCount}", Environment.ProcessorCount);

            static bool IsAutoBrowserDisabled()
            {
                var raw = Environment.GetEnvironmentVariable("DECKFLOW_DISABLE_AUTO_BROWSER");

                return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase);
            }

            if (app.Environment.IsDevelopment()
                && !IsAutoBrowserDisabled())
            {
                app.Lifetime.ApplicationStarted.Register(() =>
                {
                    var launchUrl = app.Urls
                        .OrderByDescending(url => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        .FirstOrDefault();

                    if (string.IsNullOrWhiteSpace(launchUrl))
                    {
                        return;
                    }

                    try
                    {
                        DevelopmentBrowserLauncher.OpenNewWindow(launchUrl);
                    }
                    catch (Exception exception)
                    {
                        Log.Warning(exception, "Failed to auto-open browser for {LaunchUrl}.", launchUrl);
                    }
                });
            }

            await ValidateDatabaseConnectionsAsync(app.Environment, app.Logger);
            app.Logger.LogInformation("Ensuring content site-index schema during startup.");
            await app.Services.GetRequiredService<DeckFlow.Core.Content.IContentSiteIndexStore>().EnsureSchemaAsync();
            // Why (WR-09): both branches' EnsureSchemaAsync issue CREATE TABLE IF NOT EXISTS;
            // under DECKFLOW_DATABASE_PROVIDER=Postgres these land on the same logical database,
            // and running them concurrently is a known race (duplicate key value violates unique
            // constraint "pg_type_typname_nsp_index") that would abort startup per CR-05. There is
            // no benefit to running them concurrently, so the loads are sequenced instead. (Phase
            // 114 note: creator-style's DI graph now registers unconditionally — see
            // AddDeckFlowCreatorStyle below — so LoadCreatorStyleSeedAsync always resolves
            // ICreatorStyleSeedLoader and always performs its file-read/deserialize pass over the
            // still-empty creator-style-profiles.json / creator-deck-cache.json seeds; it is no
            // longer a no-op gated by a feature flag.)
            await app.Services.GetRequiredService<IContentKbSeedLoader>().LoadIfPresentAsync();
            await LoadCreatorStyleSeedAsync(app.Services);
            app.Logger.LogInformation("Content site-index schema ensured and seed load completed during startup.");

            // D-08: one-time deterministic body_sha256 backfill, third step after schema-ensure
            // (the column must exist) and seed load (freshly-seeded rows get hashed too). Idempotent
            // null-only pass — safe to run on every startup.
            app.Logger.LogInformation("Running Content KB body-hash backfill during startup.");
            await app.Services.GetRequiredService<DeckFlow.Core.Content.ContentBodyHashBackfill>().RunAsync();
            app.Logger.LogInformation("Content KB body-hash backfill completed during startup.");

            // SYNC-17/D-02: seed_managed backfill runs AFTER the seed load above so membership
            // reflects the just-loaded seed. Idempotent null-only pass; skips entirely (zero
            // writes) when the seed was unavailable this run (T-91-07) - safe to run every startup.
            app.Logger.LogInformation("Running Content KB seed_managed backfill during startup.");
            await app.Services.GetRequiredService<DeckFlow.Core.Content.SeedManagedBackfill>().RunAsync();
            app.Logger.LogInformation("Content KB seed_managed backfill completed during startup.");

            app.Logger.LogInformation("Ensuring harvest store schemas during startup.");
            await app.Services.GetRequiredService<IHarvestRunStore>().EnsureSchemaAsync();
            await app.Services.GetRequiredService<IHarvestScheduleStore>().EnsureSchemaAsync();
            await app.Services.GetRequiredService<IHarvestUpdateScheduleStore>().EnsureSchemaAsync();
            await app.Services.GetRequiredService<IHarvestThrottleStore>().EnsureSchemaAsync();
            await app.Services.GetRequiredService<IHarvestMaintenanceRunStore>().EnsureSchemaAsync();
            app.Logger.LogInformation("Harvest store schemas ensured during startup.");
            await ApplyHarvestThrottleRateAsync(app.Services, app.Logger);

            app.Logger.LogInformation("Ensuring analytics store schema during startup.");
            await app.Services.GetRequiredService<IRequestMetricsStore>().EnsureSchemaAsync();
            app.Logger.LogInformation("Analytics store schema ensured during startup.");

            _ = Task.Run(async () =>
            {
                try
                {
                    app.Logger.LogInformation("Starting card category qualified backfill in background.");
                    await app.Services.GetRequiredService<CategoryKnowledgeRepository>()
                        .EnsureCardCategoryQualifiedBackfilledAsync(app.Lifetime.ApplicationStopping);
                    app.Logger.LogInformation("Card category qualified backfill completed in background.");
                }
                catch (Exception exception)
                {
                    app.Logger.LogWarning(exception, "Card category qualified backfill failed in background; summary lookup fallback remains active.");
                }
            });

            app.Logger.LogInformation("Warming Game Changer catalog into memory cache during startup.");
            app.Services.GetRequiredService<IGameChangerCatalogService>().GetCatalog();
            app.Logger.LogInformation("Game Changer catalog warm-loaded.");

            app.Logger.LogInformation("Warming cEDH land baseline into memory cache during startup.");
            app.Services.GetRequiredService<ICedhLandBaselineProvider>().EnsureLoaded();
            app.Logger.LogInformation("cEDH land baseline warm-loaded.");
            app.Services.GetRequiredService<IRoleFloorBaselineProvider>().EnsureLoaded();

            app.Services.GetRequiredService<IManabaseBaselineProvider>().EnsureLoaded();
            app.Services.GetRequiredService<ICommanderStapleProvider>().EnsureLoaded();

            // Resolve the IP-hash salt once at startup so the analytics middleware does not
            // perform DB I/O on the hot path. Uses CreateHarvestStateConnection for explicit
            // factory parity with RequestMetricsStore writes (Plan 01) and admin reads (Plan 04).
            try
            {
                var saltAccessor = app.Services.GetRequiredService<AnalyticsSaltAccessor>();
                var harvestConn = DeckFlowDatabaseConnectionFactory.CreateHarvestStateConnection(app.Environment);
                await using var saltConnection = harvestConn.CreateConnection();
                await saltConnection.OpenAsync();
                var salt = await IpHasher.ResolveSaltAsync(saltConnection);
                saltAccessor.SetSalt(salt);
                app.Logger.LogInformation("Analytics IP salt resolved.");
            }
            catch (Exception saltEx)
            {
                app.Logger.LogWarning(saltEx,
                    "Analytics IP salt resolution failed; ip_hash will be null until next startup.");
            }

            await app.RunAsync();
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "DeckFlow web host terminated during startup or run.");
            throw;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    /// <summary>
    /// Builds and fully configures the DeckFlow web host — every service registration plus the
    /// entire middleware/routing pipeline — without starting it.
    /// </summary>
    /// <remarks>
    /// Extracted (phase 114) as a testable seam: it adds no new package (avoids both
    /// <c>Microsoft.AspNetCore.Mvc.Testing</c> and <c>Microsoft.AspNetCore.TestHost</c>, neither of
    /// which this solution references — see
    /// <c>DeckFlow.Web.Tests/Extensions/ProgramRegistersAllExtensionGroupsTests.cs</c>) and lets a
    /// test build the real host via <see cref="BuildApp"/>, start it on an ephemeral loopback port,
    /// and drive real HTTP requests at it with a plain <see cref="System.Net.Http.HttpClient"/> —
    /// proving DI, middleware ordering, routing, and Razor rendering together, not each in
    /// isolation. The async startup schema-ensure/seed-load/cache-warm sequence in <see cref="Main"/>
    /// deliberately stays out of this method: it runs after the caller starts the host, not as part
    /// of building it.
    /// </remarks>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>The built, fully configured <see cref="WebApplication"/>. The caller starts it.</returns>
    internal static WebApplication BuildApp(string[] args)
    {
        var builder = CreateBuilder(args);
        var logPath = Path.Combine(builder.Environment.ContentRootPath, "logs", "web-.log");

        builder.Host.UseSerilog((context, services, configuration) =>
        {
            configuration
                .ReadFrom.Configuration(context.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext();

            // Render only captures stdout/stderr in the service logs, so keep console logging on
            // outside development as well as in development. The file sink remains available for
            // the local logs directory and persistent disk snapshots.
            configuration.WriteTo.Console();

            configuration.WriteTo.File(logPath, rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14);
        });

        // Add services to the container.
        builder.Services
            .AddControllersWithViews()
            // Why (phase 114): the default ApplicationPartManager seeds itself from
            // Assembly.GetEntryAssembly(), which is DeckFlow.Web.dll in production but the test
            // host process (e.g. "testhost") when BuildApp is invoked from a unit test — Task 3's
            // production-host fact does exactly that. Without an explicit application part, every
            // attribute-routed controller in this assembly silently 404s under a test host, even
            // though nothing is wrong with the routes themselves. Explicit and harmless in
            // production (Assembly.GetEntryAssembly() already includes this assembly there).
            .AddApplicationPart(typeof(Program).Assembly)
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            });
        builder.Services.Configure<RouteOptions>(options => options.LowercaseUrls = true);
        builder.Services.AddOptions<HarvestHealthOptions>()
            .Bind(builder.Configuration.GetSection(HarvestHealthOptions.SectionName))
            .ValidateDataAnnotations();
        HarvestRetentionOptions.AddTo(builder.Services, builder.Configuration);
        RenderDiskHeadroomProbe.AddTo(builder.Services);
        builder.Services.Configure<Microsoft.AspNetCore.Mvc.Razor.RazorViewEngineOptions>(options => options.ViewLocationExpanders.Add(new DeckFlow.Web.Controllers.DeckViewLocationExpander()));
        builder.Services.AddMemoryCache();

        // AI platform toggles. Gemini is hidden in the UI by default because the full
        // packet frequently exceeds Gemini's paste limit (truncates instructions, produces
        // degraded output). Flip DECKFLOW_GEMINI_ENABLED=true to expose it again.
        builder.Services.Configure<AiPlatformOptions>(options =>
        {
            var raw = Environment.GetEnvironmentVariable("DECKFLOW_GEMINI_ENABLED");
            options.GeminiEnabled = bool.TryParse(raw, out var enabled) && enabled;
        });

        // HTTP infrastructure: IHttpClientFactory-backed clients (D-01) + Polly v8 pipelines (D-03..05).
        // Tagger uses a typed client with cookie-disabled SocketsHttpHandler (D-06); other three are named.
        // Pipelines are registered into IResiliencePipelineRegistry<string> via AddResiliencePipeline<...>;
        // services resolve them via ResiliencePipelineProvider<string> (no keyed-services attribute - checker B2).
        builder.Services.AddDeckFlowHttpClients();
        // Why: the stub gate throws outside Development and must follow named-client registration.
        builder.Services.AddDeckFlowE2eScryfallStub(builder.Environment);

        // Polly v8 pipelines registered into IResiliencePipelineRegistry<string>. Services resolve
        // them via ResiliencePipelineProvider<string>.GetPipeline<RestResponse>(name) - D-05, B2.
        builder.Services.AddDeckFlowResiliencePipelines();

        builder.Services.AddDeckFlowScryfallServices();

        // Why (phase 114, WR-11 retired): the creator-style engine now has a controller wired to
        // it — AdminCreatorStyleController at /Admin/CreatorStyle, reachable only behind the
        // existing BasicAuth branch (Program.cs UseWhen("/Admin") below) — so the prior opt-in
        // DECKFLOW_CREATOR_STYLE_ENABLED gate, which existed solely because the engine had zero
        // HTTP exposure, no longer applies. Registration is unconditional, matching every other
        // AddDeckFlow* extension call in this method; the underlying registrations are lazy
        // factory delegates (no SQLite file is opened until something resolves a store), so the
        // 512MB Render-tier cost this gate used to guard against is unaffected.
        builder.Services.AddDeckFlowCreatorStyle(builder.Environment);

        builder.Services.AddSingleton<IHelpContentService, HelpContentService>();
        builder.Services.AddSingleton<IGameChangerCatalogService, GameChangerCatalogService>();
        builder.Services.AddSingleton<ICedhLandBaselineProvider, CedhLandBaselineProvider>();
        builder.Services.AddSingleton<IRoleFloorBaselineProvider, RoleFloorBaselineProvider>();
        builder.Services.AddSingleton<IManabaseBaselineProvider, ManabaseBaselineProvider>();
        builder.Services.AddSingleton<ICommanderStapleProvider, CommanderStapleProvider>();
        builder.Services.AddSingleton<IVersionService, VersionService>();
        builder.Services.AddSingleton<IFeedbackStore, FeedbackStore>();
        // Why: foundation-only store registration for Phase 1; no consumer until Phase 3/4.
        builder.Services.AddSingleton<IManabaseBaselineStore, ManabaseBaselineStore>();
        builder.Services.AddDeckFlowContentKbStores(
            DeckFlowDatabaseConnectionFactory.CreateContentSiteIndexConnection(builder.Environment));
        builder.Services.AddSingleton<ContentKbArtifactPathResolver>();
        builder.Services.AddSingleton<IContentKbSeedLoader, ContentKbSeedLoader>();
        builder.Services.AddSingleton<DeckFlow.Core.Content.IContentArtifactBodyResolver, ContentKbArtifactBodyResolver>();
        builder.Services.AddSingleton<DeckFlow.Core.Content.ContentBodyHashBackfill>();
        builder.Services.AddSingleton<DeckFlow.Core.Content.ISeedKeyMembershipSource, WebSeedKeyMembershipSource>();
        builder.Services.AddSingleton<DeckFlow.Core.Content.SeedManagedBackfill>();
        builder.Services.AddSingleton<DeckFlow.Core.Content.PublishStateDeriver>();
        builder.Services.AddSingleton<IAdminBruteForceTrackerStore, AdminBruteForceTrackerStore>();
        builder.Services.AddDeckFlowFeatureFlags();
        builder.Services.AddDeckFlowTools();
        builder.Services.AddDeckFlowHarvest(builder.Environment);
        builder.Services.AddDeckFlowAnalytics(builder.Environment);

        // Honor X-Forwarded-* headers from the reverse proxy so request.Scheme reflects
        // the browser's https scheme, not the http hop from proxy to app. Without this,
        // SameOriginRequestValidator sees scheme=http while Origin=https and rejects the request.
        //
        // Note (TD-04, Phase 03 SC #4, retrieved 2026-04-30): Render does not publish enumerable
        // inbound proxy CIDR ranges (verified at https://render.com/docs/inbound-ip-rules and
        // https://feedback.render.com/features/p/send-the-correct-xforwardedfor). Rather than
        // trust an arbitrary upstream's X-Forwarded-For value to gate the feedback rate limit,
        // the partition key (DeriveFeedbackPartitionKey, below) reads the immediate-peer IP
        // directly. The default loopback trust list (127.0.0.1, ::1) is preserved here for
        // Kestrel container-internal health checks; we do NOT clear it.
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
                | ForwardedHeaders.XForwardedProto
                | ForwardedHeaders.XForwardedHost;
            // Why: Render/Cloudflare proxy hops are not loopback, so the default KnownIPNetworks/KnownProxies
            // would cause ForwardedHeadersMiddleware to ignore X-Forwarded-Proto and leave Request.Scheme=http
            // (breaks https canonical/OG URLs + HTTPS redirect + same-origin CSRF). The container is only
            // reachable via Render's ingress, so trusting the forwarded headers here is safe.
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        var isDevelopment = builder.Environment.IsDevelopment();
        builder.Services.AddRateLimiter(options =>
        {
            options.AddPolicy("feedback-submit", CreateFeedbackPartition);
            options.AddPolicy(DeckModulesLookupRateLimit.PolicyName, httpContext => DeckModulesLookupRateLimit.CreatePartition(httpContext, isDevelopment));
            options.OnRejected = DeckModulesLookupRateLimit.WriteRejectionAsync;
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        });

        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "Deck Sync Workbench API",
                Version = "v1",
                Description = "Card and commander category suggestion endpoints used by the UI."
            });
            var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
            var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
            if (File.Exists(xmlPath))
            {
                options.IncludeXmlComments(xmlPath);
            }
        });
        builder.Services.AddDeckFlowPromptVariants();
        builder.Services.AddSingleton<ICategoryKnowledgeStore, CategoryKnowledgeStore>();
        builder.Services.AddDeckFlowPacketServices();
        builder.Services.AddSingleton<ArchidektCacheJobService>();
        builder.Services.AddSingleton<IArchidektCacheJobService>(sp => sp.GetRequiredService<ArchidektCacheJobService>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<ArchidektCacheJobService>());
        builder.Services.AddSingleton<EdhrecCardLookup>();
        builder.Services.AddSingleton<IEdhrecCardLookup>(sp => new CachingEdhrecCardLookup(sp.GetRequiredService<EdhrecCardLookup>()));
        builder.Services.AddScoped<ICategorySuggestionService, CategorySuggestionService>();
        builder.Services.AddScoped<ICommanderCategoryService, CommanderCategoryService>();
        builder.Services.AddScoped<IDeckSyncService, DeckSyncService>();
        builder.Services.AddScoped<IDeckHistoryPageService, DeckHistoryPageService>();
        builder.Services.AddScoped<DeckFlow.Web.Services.CutLab.ICutLabPageService, DeckFlow.Web.Services.CutLab.CutLabPageService>();
        builder.Services.AddScoped<ICutLabFloorResolver, CutLabFloorResolver>();
        builder.Services.AddDeckFlowCutLabServices();
        builder.Services.AddSingleton<IEdhrecCommanderThemeService, EdhrecCommanderThemeService>();
        builder.Services.AddScoped<ICutLabPlanAffinityFactory, CutLabPlanAffinityFactory>();
        builder.Services.AddScoped<DeckFlow.Web.Services.CutLab.ICutLabWhatifService, DeckFlow.Web.Services.CutLab.CutLabWhatifService>();
        builder.Services.AddScoped<DeckFlow.Web.Services.CutLab.ICutLabExportService, DeckFlow.Web.Services.CutLab.CutLabExportService>();
        builder.Services.AddScoped<IDeckModulesPageService, DeckModulesPageService>();
        builder.Services.AddDeckFlowDeckModulesAnalysisServices();
        builder.Services.AddDeckFlowDeckModulesLegalityServices();
        builder.Services.AddScoped<IDeckConvertService>(sp =>
            new DeckConvertService(
                sp.GetRequiredService<IScryfallRestClientFactory>(),
                sp.GetRequiredService<ResiliencePipelineProvider<string>>(),
                sp.GetRequiredService<IDeckEntryLoader>()));
        builder.Services.AddScoped<IDeckEntryLoader, DeckEntryLoader>();
        builder.Services.AddDeckFlowManabaseServices();
        builder.Services.AddScoped<IBracketClassificationService>(sp =>
            new BracketClassificationService(
                sp.GetRequiredService<IDeckEntryLoader>(),
                sp.GetRequiredService<ICommanderSpellbookService>(),
                sp.GetRequiredService<IGameChangerCatalogService>(),
                sp.GetRequiredService<BracketPromptVariantRegistry>(),
                sp.GetService<ILogger<BracketClassificationService>>()));
        builder.Services.AddSingleton<IMoxfieldDeckImporter, MoxfieldApiDeckImporter>();
        builder.Services.AddSingleton<IArchidektDeckImporter, ArchidektApiDeckImporter>();

        var app = builder.Build();

        // Must run before any middleware that reads request.Scheme/Host (HttpsRedirection,
        // security headers, SameOriginRequestValidator in controllers) so those see the
        // browser's original scheme/host, not the proxy hop.
        app.UseForwardedHeaders();

        // Configure the HTTP request pipeline.
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Deck/Error");
            app.UseHsts();
        }

        // UseExceptionHandler only covers thrown exceptions; a mistyped URL or a flag-gated
        // 404 would otherwise render the bare framework page. Excluded for API paths so
        // JSON callers keep getting an empty 404 body instead of an HTML document.
        app.UseWhen(
            context => !IsApiPath(context.Request.Path),
            branch => branch.UseStatusCodePagesWithReExecute("/Deck/Error", "?code={0}"));

        app.UseDeckFlowSecurityHeaders();

        app.UseHttpsRedirection();
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.Equals("/extension-install.html", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Redirect("/deckflow-bridge", permanent: true);
                return;
            }

            await next();
        });
        app.UseStaticFiles();
        app.UseRouting();
        app.UseAnalyticsMiddleware();   // D-12: after UseRouting (endpoint resolved), before MapControllers
        app.UseSerilogRequestLogging();
        app.UseClientAbortHandling();
        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI(c =>
            {
                c.SwaggerEndpoint("v1/swagger.json", "Deck Sync Workbench API v1");
                c.RoutePrefix = "swagger";
            });
        }

        app.UseAuthorization();

        app.UseRateLimiter();

        app.UseWhen(
            ctx => ctx.Request.Path.StartsWithSegments("/Admin"),
            branch => branch.UseMiddleware<BasicAuthMiddleware>("DeckFlow Admin"));

        app.MapControllers();
        app.MapDefaultControllerRoute();

        return app;
    }

    internal static WebApplicationBuilder CreateBuilder(string[] args)
    {
        // Why: JSON reload watchers each consume a host-shared inotify instance
        // (fs.inotify.max_user_instances). Exhaustion throws IOException inside CreateBuilder,
        // before Main's try; this caused Render update_failed deployment on 2026-08-16.
        const string reloadConfigOnChangeVariable = "DOTNET_hostBuilder__reloadConfigOnChange";
        var originalValue = Environment.GetEnvironmentVariable(reloadConfigOnChangeVariable);

        try
        {
            Environment.SetEnvironmentVariable(reloadConfigOnChangeVariable, "false");
            return WebApplication.CreateBuilder(args);
        }
        finally
        {
            Environment.SetEnvironmentVariable(reloadConfigOnChangeVariable, originalValue);
        }
    }

    /// <summary>
    /// Reads the Cloudflare-injected real client IP from the CF-Connecting-IP request header
    /// (Phase 5 BUG-02 fix). Cloudflare always sets this to the originating client IP — single
    /// value per real client, immune to the multi-proxy fan-out that broke Phase 4's
    /// Connection.RemoteIpAddress-based partitioning. Cannot be spoofed past Cloudflare's edge
    /// PROVIDED Render Inbound IP Rules gate the origin to Cloudflare CIDRs (see README "Admin
    /// throttle" operations note). Returns "unknown" and logs a warning when the header is
    /// missing — fail-closed, all unidentifiable traffic shares one partition.
    /// </summary>
    internal static string DeriveCloudflareClientIp(HttpContext context)
    {
        var raw = context.Request.Headers["CF-Connecting-IP"].ToString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            Log.Warning("CF-Connecting-IP missing on {Path} — falling back to 'unknown' partition. Verify Render Inbound IP Rules + Cloudflare proxy.", context.Request.Path.Value ?? "(empty)");
            return "unknown";
        }
        return raw.Trim();
    }

    /// <summary>
    /// Partition key for the feedback-submit rate limiter (TD-04 / Phase 03 SC #4 +
    /// Phase 05 SC #5 corrective). Wraps DeriveCloudflareClientIp so the partition derivation
    /// matches the admin-throttle partition derivation — single source of truth. Phase 03's
    /// "peer:" prefix becomes "feedback:" to make the namespace explicit and disjoint from
    /// "admin:".
    /// </summary>
    internal static string DeriveFeedbackPartitionKey(HttpContext context)
        => "feedback:" + ClientIpPartition.Normalize(DeriveCloudflareClientIp(context));

    /// <summary>Creates the feedback-submit rate limiter partition.</summary>
    internal static RateLimitPartition<string> CreateFeedbackPartition(HttpContext context)
    {
        // Why: the action rejects cross-origin submissions, so they must not consume a client's quota.
        if (!SameOriginRequestValidator.IsValid(context.Request))
        {
            return RateLimitPartition.GetNoLimiter("feedback:cross-origin");
        }

        return RateLimitPartition.GetFixedWindowLimiter(
            DeriveFeedbackPartitionKey(context),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromHours(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            });
    }

    /// <summary>
    /// Partition key for the admin basic-auth brute-force throttle (BUG-02). Same CF-Connecting-IP
    /// derivation as DeriveFeedbackPartitionKey but with "admin:" namespace prefix so admin and
    /// feedback buckets cannot collide.
    /// </summary>
    internal static string DeriveAdminPartitionKey(HttpContext context)
        => "admin:" + ClientIpPartition.Normalize(DeriveCloudflareClientIp(context));

    private static bool IsApiPath(PathString path)
        => path.StartsWithSegments("/api") || path.StartsWithSegments("/Admin/api");

    /// <summary>
    /// Loads the creator-style seed. <c>AddDeckFlowCreatorStyle</c> now registers unconditionally
    /// (phase 114 retired the prior <c>DECKFLOW_CREATOR_STYLE_ENABLED</c> opt-in gate — see
    /// <see cref="BuildApp"/>), so <see cref="ICreatorStyleSeedLoader"/> is resolvable on every
    /// startup in every environment. Deliberately uses <c>GetService</c>, not
    /// <c>GetRequiredService</c>: a caller that builds a minimal service provider without the
    /// creator-style graph (e.g. a targeted unit test) must not throw here
    /// (regression: exit-code-82 startup crash, 41cf7e31).
    /// </summary>
    internal static Task<int> LoadCreatorStyleSeedAsync(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var loader = services.GetService<ICreatorStyleSeedLoader>();
        return loader is null ? Task.FromResult(0) : loader.LoadIfPresentAsync();
    }

    /// <summary>Applies the persisted rate before hosted services or requests can use the static Core limiter.</summary>
    internal static async Task<int> ApplyHarvestThrottleRateAsync(IServiceProvider services, Microsoft.Extensions.Logging.ILogger logger, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(logger);
        var snapshot = await services.GetRequiredService<IHarvestThrottleStore>().GetAsync(cancellationToken);
        ArchidektThrottle.SetRatePerMinute(snapshot.MaxRequestsPerMinute);
        logger.LogInformation("Harvest.Throttle.RateApplied ratePerMinute={RatePerMinute}", snapshot.MaxRequestsPerMinute);
        return snapshot.MaxRequestsPerMinute;
    }

    internal static async Task AwaitStartupSeedTasksAsync(
        Task contentKbSeedTask,
        Task creatorStyleSeedTask,
        ILogger<Program> logger)
    {
        ArgumentNullException.ThrowIfNull(contentKbSeedTask);
        ArgumentNullException.ThrowIfNull(creatorStyleSeedTask);
        ArgumentNullException.ThrowIfNull(logger);

        try
        {
            await Task.WhenAll(contentKbSeedTask, creatorStyleSeedTask);
        }
        catch
        {
            LogFaultedSeedTask(contentKbSeedTask, nameof(contentKbSeedTask), logger);
            LogFaultedSeedTask(creatorStyleSeedTask, nameof(creatorStyleSeedTask), logger);
            throw;
        }
    }

    internal static void LogFaultedSeedTask(Task seedTask, string seedTaskName, ILogger<Program> logger)
    {
        ArgumentNullException.ThrowIfNull(seedTask);
        ArgumentException.ThrowIfNullOrWhiteSpace(seedTaskName);
        ArgumentNullException.ThrowIfNull(logger);

        if (!seedTask.IsFaulted)
        {
            return;
        }

        logger.LogError(
            seedTask.Exception?.InnerException ?? seedTask.Exception,
            "Startup seed task {SeedTask} faulted.",
            seedTaskName);
    }

    internal static async Task ValidateDatabaseConnectionsAsync(IWebHostEnvironment environment, Microsoft.Extensions.Logging.ILogger logger)
    {
        if (environment.IsDevelopment())
        {
            return;
        }

        logger.LogInformation("Validating database connections during startup.");

        var connections = new[]
        {
            DeckFlowDatabaseConnectionFactory.CreateFeedbackConnection(environment),
            DeckFlowDatabaseConnectionFactory.CreateCategoryKnowledgeConnection(environment)
        };

        foreach (var database in connections)
        {
            if (database.IsSqlite)
            {
                var path = database.ExtractSqlitePath();
                var parent = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(parent))
                {
                    Directory.CreateDirectory(parent);
                }
            }

            await using (var connection = await database.OpenConnectionAsync())
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT 1";
                await command.ExecuteScalarAsync();
            }
        }

        logger.LogInformation("Database connection validation completed successfully.");
    }
}
