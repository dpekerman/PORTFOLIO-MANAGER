using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;

// Single-instance guard: if the trigger script's health-check briefly reports the backend as down
// (slow startup) and starts a redundant process, that second instance must fail fast rather than
// running two Portfolio Manager backends side by side. Named Mutex is belt-and-suspenders with
// Kestrel's own port-bind exclusivity. Only ever exits the process — never blocks or throws.
var singleInstanceMutex = new Mutex(true, "Global\\PortfolioManagerApi_SingleInstance", out var isFirstInstance);
if (!isFirstInstance)
{
    Console.WriteLine("Another PortfolioManager.Api instance is already running — exiting.");
    return;
}

var builder = WebApplication.CreateBuilder(args);

// ── Windows Event Log (diagnostic visibility for the hidden/detached automation process) ────
// The trigger script starts the published backend with -WindowStyle Hidden, so Console output is
// otherwise invisible. The Event Source is created once by setup-eod-automation-task.ps1 (already
// elevated for Scheduled Task registration) — if it doesn't exist yet, writing is silently skipped
// rather than throwing, so this never blocks startup on a machine where setup hasn't run yet.
if (OperatingSystem.IsWindows())
{
    try
    {
        if (System.Diagnostics.EventLog.SourceExists("PortfolioManagerApi"))
        {
            builder.Logging.AddEventLog(settings =>
            {
                if (!OperatingSystem.IsWindows()) return;
                settings.SourceName = "PortfolioManagerApi";
                settings.LogName = "Application";
            });
        }
    }
    catch
    {
        // Missing permission to query/create the source (e.g. first run before setup has ever
        // executed elevated) — non-critical, Console logging still works.
    }
}

// ── Controllers + Swagger ────────────────────────────────────────────────────
builder.Services.AddControllers()
    .AddJsonOptions(options =>
        // Serialize enums as strings ("Oversold"/"Overbought") so Angular TypeScript
        // string-union types match without manual mapping.
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "Portfolio Manager API", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        In = ParameterLocation.Header,
        Description = "Enter JWT token",
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        BearerFormat = "JWT",
        Scheme = "bearer"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });
});

// ── Database ─────────────────────────────────────────────────────────────────
builder.Services.AddSingleton<AuditSaveChangesInterceptor>();
builder.Services.AddDbContext<AppDbContext>((sp, opts) =>
    opts.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection"))
        .AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>()));
builder.Services.AddScoped<IAuditService, AuditService>();

// ── ASP.NET Core Identity ─────────────────────────────────────────────────────
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequiredLength = 10;
    options.User.RequireUniqueEmail = true;
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

// ── JWT Bearer Authentication ──────────────────────────────────────────────────
var jwtSecret = builder.Configuration["Jwt:Secret"]
    ?? throw new InvalidOperationException(
        "Jwt:Secret is not configured. Run: dotnet user-secrets set \"Jwt:Secret\" \"<64-char-random>\"");

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidAudience = builder.Configuration["Jwt:Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
        ClockSkew = TimeSpan.Zero
    };
});
builder.Services.AddAuthorization();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITokenService, TokenService>();

// ── Yahoo Finance HTTP Clients ───────────────────────────────────────────────
// YahooFinanceService makes absolute URL calls to both query1 and query2, so NO BaseAddress.
const string userAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

// Crumb service: singleton that caches the Yahoo Finance session crumb (~1 hour TTL)
builder.Services.AddSingleton<YahooCrumbService>();

builder.Services.AddHttpClient<IMarketDataProvider, YahooFinanceService>(client =>
{
    // No BaseAddress — service uses absolute URLs to query1 (chart/search) and query2 (v7/v10 + crumb)
    client.DefaultRequestHeaders.Add("User-Agent", userAgent);
    client.DefaultRequestHeaders.Add("Accept", "*/*");
    client.DefaultRequestHeaders.Add("Accept-Language", "en-US,en;q=0.9");
    client.Timeout = TimeSpan.FromSeconds(15);
});

// ── Application Services ──────────────────────────────────────────────────────
builder.Services.AddScoped<IPortfolioService, PortfolioService>();
builder.Services.AddScoped<PortfolioManager.Api.Services.Risk.IRiskService, PortfolioManager.Api.Services.Risk.RiskService>();
builder.Services.AddScoped<PortfolioManager.Api.Services.Risk.IStopSheetImportService, PortfolioManager.Api.Services.Risk.StopSheetImportService>();
builder.Services.AddScoped<PortfolioManager.Api.Services.Risk.ISwingTradingService, PortfolioManager.Api.Services.Risk.SwingTradingService>();
builder.Services.AddScoped<PortfolioManager.Api.Services.Risk.IOpenRiskReader, PortfolioManager.Api.Services.Risk.OpenRiskReader>();
builder.Services.AddScoped<IWatchlistService, WatchlistService>();
builder.Services.AddScoped<ICashService, CashService>();
builder.Services.AddHttpClient<PortfolioManager.Api.Services.Valuation.IBankOfCanadaFxProvider, PortfolioManager.Api.Services.Valuation.BankOfCanadaFxProvider>(client =>
    client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<PortfolioManager.Api.Services.Valuation.IFxPublicationCalendar, PortfolioManager.Api.Services.Valuation.BankOfCanadaPublicationCalendar>();
builder.Services.AddScoped<PortfolioManager.Api.Services.Valuation.IUsdCadRateSource, PortfolioManager.Api.Services.Valuation.UsdCadRateSource>();
builder.Services.AddScoped<ICashLedgerQueryService, CashLedgerQueryService>();
builder.Services.AddScoped<IUnlinkedTradeService, UnlinkedTradeService>();
builder.Services.AddSingleton<IMutationClock, MutationClock>();
builder.Services.AddScoped<IAllocationRiskService, AllocationRiskService>();
builder.Services.AddHttpClient<IOptionService, OptionService>(client =>
{
    client.BaseAddress = new Uri("https://query1.finance.yahoo.com/");
    client.DefaultRequestHeaders.Add("User-Agent", userAgent);
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddMemoryCache();          // used by ScannerController to cache scan results
builder.Services.AddScoped<IChannelAnalysisService, ChannelAnalysisService>();
builder.Services.AddScoped<ITechnicalChannelPersistenceService, TechnicalChannelPersistenceService>();
builder.Services.AddHttpClient<IRsiScannerService, RsiScannerService>(client =>
{
    client.BaseAddress = new Uri("https://query1.finance.yahoo.com/");
    client.DefaultRequestHeaders.Add("User-Agent", userAgent);
    // Full TSX scan: ~17 batches × 1.5s = ~25s. Give generous timeout.
    client.Timeout = TimeSpan.FromSeconds(120);
});
builder.Services.AddScoped<ValueScreenerService>();
builder.Services.AddScoped<IStagedSignalService, StagedSignalService>();
// Singleton: persists/reads Value Screener results from DB
builder.Services.AddSingleton<ValueScreenerPersistenceService>();
// Background service: runs Value Screener at configured time (default 5 PM ET weekdays)
builder.Services.AddHostedService<ValueScreenerSchedulerService>();

// ── Rate Limiting (fixed window per IP — 200 req/min) ───────────────────────
builder.Services.AddRateLimiter(options =>
{
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 200,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Tighter per-IP limiter for unauthenticated auth endpoints (login/setup) — slows down
    // credential-stuffing/brute-force attempts beyond what the account lockout alone covers.
    options.AddPolicy("auth", ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
});

// ── CORS — localhost:4200 always allowed; production origin from config ───────
var allowedOrigins = new List<string> { "http://localhost:4200" };
var prodOrigin = builder.Configuration["CorsOrigin"];
if (!string.IsNullOrWhiteSpace(prodOrigin))
    allowedOrigins.Add(prodOrigin);

builder.Services.AddCors(options =>
{
    options.AddPolicy("AngularDevPolicy", policy =>
        policy.WithOrigins([.. allowedOrigins])
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials());
});

// ── Scanner Runtime Config (singleton — EOD window overridable at runtime) ────
builder.Services.AddSingleton<ScannerRuntimeConfig>(sp =>
{
    var cfg = new ScannerRuntimeConfig();
    var section = builder.Configuration.GetSection("ScannerSettings");
    if (!string.IsNullOrWhiteSpace(section["EodWindowStart"]))
        cfg.EodWindowStart = section["EodWindowStart"]!;
    if (!string.IsNullOrWhiteSpace(section["EodWindowEnd"]))
        cfg.EodWindowEnd = section["EodWindowEnd"]!;
    if (bool.TryParse(section["EodWindowEnabled"], out var enabled))
        cfg.EodWindowEnabled = enabled;
    if (decimal.TryParse(section["EodOversoldRsiThreshold"], out var oversold) && oversold > 0)
        cfg.EodOversoldRsiThreshold = oversold;
    if (decimal.TryParse(section["EodOverboughtRsiThreshold"], out var overbought) && overbought > 0)
        cfg.EodOverboughtRsiThreshold = overbought;
    // Load persisted overrides (saved via PUT /api/scanner/eod-settings), takes priority over appsettings
    cfg.LoadFromFile();
    return cfg;
});

// ── Email Notification Services ───────────────────────────────────────────────
builder.Services.Configure<EmailSettings>(
    builder.Configuration.GetSection("EmailNotification"));
builder.Services.AddSingleton<NotificationRecipientsService>();
builder.Services.AddScoped<SectorIndustryService>();
builder.Services.AddScoped<IAccountTypeService, AccountTypeService>();
builder.Services.AddScoped<IAllocationRestoreService, AllocationRestoreService>();
builder.Services.AddExceptionHandler<PortfolioManager.Api.Middleware.AccountTypeExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddSingleton<SignalNotificationTracker>();
builder.Services.AddSingleton<ScoreAlertTracker>();
// Singleton: all dependencies (IOptions, NotificationRecipientsService, SignalNotificationTracker, ILogger) are singletons
builder.Services.AddSingleton<EmailNotificationService>();
// Singleton: persists EOD CONFIRM signals to eod-signal-history.json for next-morning review
builder.Services.AddSingleton<EodSignalPersistenceService>();
// Background service: runs RSI scans every ScanIntervalSeconds, fires emails on new CONFIRMED signals
// regardless of which page is open in the frontend
builder.Services.AddHostedService<RsiAlertBackgroundService>();

// Portfolio value history: persists EOD portfolio value daily at 4:30 PM ET
builder.Services.AddScoped<IPortfolioValueHistoryService, PortfolioValueHistoryService>();
builder.Services.AddHostedService<PortfolioValueEodBackgroundService>();

// One-click "Fix Missing Data" — replays EOD signals + snapshot + Value Screener for today
builder.Services.AddScoped<IMissedDataRecoveryService, MissedDataRecoveryService>();
builder.Services.AddScoped<IAwaitingDataRetryService, AwaitingDataRetryService>();
builder.Services.AddScoped<ISymbolDataIssueService, SymbolDataIssueService>();

// Daily full SQL backup at 15:00 ET (default) into D:\PORTFOLIO-MANAGER-SQL-BACKUP-ALL\DAYLY_BACKUP
builder.Services.AddSingleton<IDatabaseBackupService, DatabaseBackupService>();
builder.Services.AddHostedService<DatabaseBackupBackgroundService>();

// Portfolio beta calculation
builder.Services.AddScoped<IPortfolioBetaService, PortfolioBetaService>();

// RSI snapshot persistence and per-user preferences
builder.Services.AddScoped<IRsiSnapshotService, RsiSnapshotService>();
builder.Services.AddScoped<IUserPreferenceService, UserPreferenceService>();
builder.Services.AddScoped<IPortfolioSnapshotService, PortfolioSnapshotService>();
builder.Services.AddScoped<IWatchlistSnapshotService, WatchlistSnapshotService>();
builder.Services.AddScoped<IPortfolioPerformanceService, PortfolioPerformanceService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IDataRefreshService, DataRefreshService>();
builder.Services.AddScoped<IPortfolioActionsService, PortfolioActionsService>();
builder.Services.AddScoped<IDashboardEodSummaryService, DashboardEodSummaryService>();
builder.Services.AddScoped<IAnalyticsService, AnalyticsService>();
builder.Services.AddScoped<IPerformanceAnalyticsService, PerformanceAnalyticsService>();
builder.Services.AddScoped<ITransactionContextCaptureService, TransactionContextCaptureService>();
builder.Services.AddScoped<ICloseDecisionEffectivenessService, CloseDecisionEffectivenessService>();
builder.Services.AddScoped<IFinalActionAtTradeBackfillService, FinalActionAtTradeBackfillService>();
builder.Services.AddScoped<IPortfolioActionScoreService, PortfolioActionScoreService>();
builder.Services.AddScoped<ITechnicalSnapshotService, TechnicalSnapshotService>();
builder.Services.AddScoped<ISecurityAnalysisResolver, SecurityAnalysisResolver>();
builder.Services.AddScoped<IMarketLeadershipService, MarketLeadershipService>();
builder.Services.AddScoped<IPerformanceSummaryService, PerformanceSummaryService>();
builder.Services.AddScoped<IPeriodChangeService, PeriodChangeService>();
builder.Services.AddScoped<ISignalsAuditService, SignalsAuditService>();
builder.Services.AddScoped<ITechnicalEventProducer, TechnicalEventProducer>();
// Backlog #6: read-only RSI divergence shadow (file output only). RsiDivergence:ShadowEnabled defaults to false.
builder.Services.AddSingleton(builder.Configuration.GetSection("RsiDivergence").Get<RsiDivergenceShadowOptions>() ?? new RsiDivergenceShadowOptions());
builder.Services.AddSingleton<IRsiDivergenceShadowRunner, RsiDivergenceShadowRunner>();
builder.Services.AddScoped<IRsiDivergenceEventProducer, RsiDivergenceEventProducer>();
builder.Services.AddScoped<IRsiDivergencePostSettlePublisher, RsiDivergencePostSettlePublisher>();
builder.Services.AddSingleton<RsiDivergencePostSettleState>();
builder.Services.AddHostedService<RsiDivergencePostSettleSchedulerService>();
builder.Services.AddScoped<IRsiDivergenceEvidenceService, RsiDivergenceEvidenceService>();
builder.Services.AddScoped<IOpenDecisionsService, OpenDecisionsService>();
builder.Services.AddScoped<ITradingDecisionsService, TradingDecisionsService>();
builder.Services.AddScoped<ITradingDecisionPlanService, TradingDecisionPlanService>();
builder.Services.AddScoped<ITradingDecisionTechnicalEvidenceService, TradingDecisionTechnicalEvidenceService>();
builder.Services.AddSingleton(sp =>
{
    var options = builder.Configuration.GetSection("TradingDecisionMonitoring")
        .Get<TradingDecisionMonitorOptions>() ?? new TradingDecisionMonitorOptions();
    try
    {
        options.LoadFromFile();
    }
    catch (Exception ex)
    {
        sp.GetRequiredService<ILogger<TradingDecisionMonitorOptions>>().LogCritical(
            ex, "[TradingDecisionMonitoring] Could not load persisted runtime settings.");
        throw;
    }
    options.DeliveryMode = TradingDecisionNotificationModes.Shadow;
    options.LiveDeliveryEnabled = false;
    return options;
});
builder.Services.AddScoped<ITradingDecisionIntradayQuoteValidator, TradingDecisionIntradayQuoteValidator>();
builder.Services.AddScoped<ITradingDecisionEmailSender, TradingDecisionEmailSender>();
builder.Services.AddScoped<ITradingDecisionNotificationOutbox, TradingDecisionNotificationOutbox>();
builder.Services.AddScoped<ITradingDecisionMonitorService, TradingDecisionMonitorService>();
builder.Services.AddScoped<PortfolioManager.Api.Services.FinalAction.IFinalActionService, PortfolioManager.Api.Services.FinalAction.FinalActionService>();
builder.Services.AddScoped<PortfolioManager.Api.Services.Opportunities.IOpportunityService, PortfolioManager.Api.Services.Opportunities.OpportunityService>();
builder.Services.AddSingleton<PortfolioManager.Api.Services.Opportunities.OpportunityScheduleConfig>(_ =>
{
    var cfg = new PortfolioManager.Api.Services.Opportunities.OpportunityScheduleConfig();
    cfg.LoadFromFile();
    return cfg;
});
builder.Services.AddHostedService<PortfolioManager.Api.Services.Opportunities.OpportunityRefreshSchedulerService>();

// ── EOD Automation Pipeline ──────────────────────────────────────────────────
// Machine wake/keep-awake settings — deliberately separate from ScannerRuntimeConfig's EOD Window
// and ValueScreenerScheduleConfig's schedule (business-time rules); this is machine availability only.
builder.Services.AddSingleton<AutomationRuntimeConfig>(sp =>
{
    var cfg = new AutomationRuntimeConfig();
    cfg.LoadFromFile();
    if (!cfg.Enabled)
        sp.GetRequiredService<ILogger<AutomationRuntimeConfig>>().LogWarning(
            "[Automation] EOD automation is DISABLED (settings file: {Dir}). Scheduled runs will be skipped until it is enabled in Configuration -> Automation.",
            RuntimeStatePaths.StateDirectory);
    return cfg;
});
builder.Services.AddSingleton<ISystemAwakeService, SystemAwakeService>();
#pragma warning disable CA1416 // DPAPI/AutomationSecretStore is Windows-only by design (this app runs on Windows only)
builder.Services.AddSingleton<IAutomationSecretStore, AutomationSecretStore>();
#pragma warning restore CA1416
builder.Services.AddScoped<ITradingSessionGuard, TradingSessionGuard>();
builder.Services.AddScoped<IEodAutomationOrchestratorService, EodAutomationOrchestratorService>();
builder.Services.AddScoped<IAutomationRunNotificationService, AutomationRunNotificationService>();
builder.Services.AddScoped<PortfolioManager.Api.Services.SwingAlerts.ISwingAlertMailer, PortfolioManager.Api.Services.SwingAlerts.SwingAlertMailer>();
builder.Services.AddScoped<PortfolioManager.Api.Services.SwingAlerts.IAutomationOwnerResolver, PortfolioManager.Api.Services.SwingAlerts.AutomationOwnerResolver>();
builder.Services.AddScoped<PortfolioManager.Api.Services.SwingAlerts.ISwingPriceAlertService, PortfolioManager.Api.Services.SwingAlerts.SwingPriceAlertService>();
builder.Services.AddScoped<PortfolioManager.Api.Services.SwingAlerts.ISwingAlertCheckRunner, PortfolioManager.Api.Services.SwingAlerts.SwingAlertCheckRunner>();
// Singleton: enforces single-flight execution + runs the orchestrator in its own DI scope,
// decoupled from any HTTP request's lifetime.
builder.Services.AddSingleton<IAutomationRunCoordinator, AutomationRunCoordinator>();
builder.Services.AddHostedService<AutomationRunOrphanRecoveryService>();
// Watchdog: emails an alert if no Scheduled/FixMissingData run has succeeded for today by
// MissedRunAlertTimeEt (default 17:30 ET) — catches a fully silent trigger miss (see 2026-09-15).
builder.Services.AddHostedService<AutomationMissedRunWatchdogService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    using var safetyScope = app.Services.CreateScope();
    var safetyDb = safetyScope.ServiceProvider.GetRequiredService<AppDbContext>();
    var pending = await safetyDb.Database.GetPendingMigrationsAsync();
    if (pending.Contains("20261028213913_CorrectPm033EpisodeIntegrity"))
    {
        app.Logger.LogCritical("PM-033 corrective migration is pending. Startup refused; review and apply the migration explicitly before restarting.");
        throw new InvalidOperationException("PM-033 migration approval is required. Automatic development migration is blocked.");
    }
}

// ── Middleware Pipeline ───────────────────────────────────────────────────────
// Auto-apply EF migrations on every startup (ensures DailySignals and all tables exist)
try
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await StartupMigrations.ApplyAsync(db, app.Logger);
    await scope.ServiceProvider.GetRequiredService<IAccountTypeService>().InitializeAsync(CancellationToken.None);
}
catch (Exception ex)
{
    var startupLog = app.Services.GetRequiredService<ILogger<Program>>();
    startupLog.LogError(ex, "EF migration failed on startup — some tables may be missing.");
}

// ── Seed roles (Admin, Trader, Viewer) ────────────────────────────────────────
try
{
    using var roleScope = app.Services.CreateScope();
    var roleManager = roleScope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    foreach (var role in new[] { "Admin", "Trader", "Viewer" })
    {
        if (!await roleManager.RoleExistsAsync(role))
            await roleManager.CreateAsync(new IdentityRole(role));
    }
}
catch (Exception ex)
{
    var startupLog = app.Services.GetRequiredService<ILogger<Program>>();
    startupLog.LogError(ex, "Role seeding failed.");
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseExceptionHandler();
app.UseRateLimiter();
app.UseCors("AngularDevPolicy");

// Baseline security headers (safe no-op for the known Angular origin/API-only responses).
app.Use(async (context, next) =>
{
    context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
    context.Response.Headers.Append("X-Frame-Options", "DENY");
    context.Response.Headers.Append("Referrer-Policy", "strict-origin-when-cross-origin");
    await next();
});

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

// Trivial, unauthenticated liveness probe — used only by the local automation trigger script to
// know when it's safe to POST /api/automation/trigger after starting a detached backend process.
app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

app.Run();
