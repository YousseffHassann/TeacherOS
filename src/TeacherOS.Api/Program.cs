using System.Text;
using System.Text.Json.Serialization;
using Hangfire;
using Hangfire.SqlServer;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using TeacherOS.Api.Hubs;
using TeacherOS.Api.Infrastructure;
using TeacherOS.Application;
using TeacherOS.Application.Abstractions;
using TeacherOS.Infrastructure;
using TeacherOS.Infrastructure.Auth;
using TeacherOS.Infrastructure.Persistence;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    // Refuse to boot in Production with development secrets (fail-fast beats exposed).
    ProductionGuards.Enforce(builder.Configuration, builder.Environment);

    builder.Host.UseSerilog((context, config) => config
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext()
        // Defense-in-depth: mask secret-named properties if one of our objects is ever logged.
        .Destructure.With(new SecretMaskingPolicy()));

    // Behind a reverse proxy (nginx/traefik), honor the original scheme/IP.
    builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders =
            Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor |
            Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });

    // Validation messages follow the caller's Accept-Language (en default, ar supported).
    ValidationLocalization.Configure();
    builder.Services.AddRequestLocalization(options =>
    {
        options.SetDefaultCulture("en");
        options.AddSupportedCultures("en", "ar");
        options.AddSupportedUICultures("en", "ar");
        options.RequestCultureProviders =
            [new Microsoft.AspNetCore.Localization.AcceptLanguageHeaderRequestCultureProvider()];
    });

    // Layers
    builder.Services.AddApplication();
    builder.Services.AddInfrastructure(builder.Configuration);

    // Caller identity (adapter over HttpContext)
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<ICurrentUser, CurrentUserService>();

    // Platform-subscription gate support: a short-lived per-tenant cache so enforcement
    // costs a lookup, not a query, on every request.
    builder.Services.AddMemoryCache();
    builder.Services.AddSingleton<TeacherOS.Application.Billing.ISubscriptionStatusCache,
        MemorySubscriptionStatusCache>();

    // Question-extraction pipeline: background processing (Hangfire on the app database)
    // + realtime progress (SignalR). The pipeline is long-running (OCR + several AI calls),
    // so uploads return immediately and a background job does the work.
    var appConnection = builder.Configuration.GetConnectionString("Default");
    builder.Services.AddHangfire(config => config
        .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
        .UseSimpleAssemblyNameTypeSerializer()
        .UseRecommendedSerializerSettings()
        .UseSqlServerStorage(appConnection, new SqlServerStorageOptions
        {
            PrepareSchemaIfNecessary = true,
            SchemaName = "HangFire"
        }));
    builder.Services.AddHangfireServer();
    builder.Services.AddScoped<TeacherOS.Api.Jobs.DocumentIngestionJob>();
    builder.Services.AddScoped<TeacherOS.Api.Jobs.EssayGradingJob>();
    builder.Services.AddScoped<TeacherOS.Api.Jobs.PaymobReconciliationJob>();
    builder.Services.AddScoped<TeacherOS.Api.Jobs.KashierReconciliationJob>();
    builder.Services.AddScoped<TeacherOS.Api.Jobs.LiveSessionMaintenanceJob>();
    builder.Services.AddScoped<TeacherOS.Api.Jobs.WeeklyParentReportJob>();
    builder.Services.AddScoped<TeacherOS.Api.Jobs.AttendanceAutoEndJob>();
    // Match the REST API's JSON shape (camelCase + string enums) so hub payloads
    // deserialize into the same client models as the endpoints.
    builder.Services.AddSignalR().AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.PropertyNamingPolicy =
            System.Text.Json.JsonNamingPolicy.CamelCase;
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        options.PayloadSerializerOptions.Converters.Add(new UtcDateTimeConverter());
    });
    builder.Services.AddScoped<IDocumentProcessingNotifier, SignalRDocumentProcessingNotifier>();
    builder.Services.AddScoped<IAssistantProgressNotifier, SignalRAssistantProgressNotifier>();
    builder.Services.AddScoped<IChatRealtimeNotifier, SignalRChatRealtimeNotifier>();
    builder.Services.AddScoped<IArenaRealtimeNotifier, SignalRArenaRealtimeNotifier>();

    // MVC + JSON
    builder.Services.AddControllers().AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        options.JsonSerializerOptions.Converters.Add(new UtcDateTimeConverter());
    });

    // Error handling
    builder.Services.AddProblemDetails();
    builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

    // AuthN/AuthZ
    var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
        ?? throw new InvalidOperationException("Missing 'Jwt' configuration section.");
    builder.Services
        .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = jwt.Issuer,
                ValidateAudience = true,
                ValidAudience = jwt.Audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromMinutes(1),
                NameClaimType = AppClaimTypes.UserId,
                RoleClaimType = AppClaimTypes.Role
            };
            // Browsers can't set an Authorization header on a WebSocket, so the SignalR
            // client sends the JWT as ?access_token=… — accept it on hub routes only.
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    var accessToken = context.Request.Query["access_token"];
                    if (!string.IsNullOrEmpty(accessToken)
                        && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                        context.Token = accessToken;
                    return Task.CompletedTask;
                }
            };
        });
    builder.Services.AddAuthorization(AuthPolicies.Configure);

    // OpenAPI + CORS for the SPA
    builder.Services.AddOpenApi();
    var spaOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
        ?? ["http://localhost:4200"];
    builder.Services.AddCors(options => options.AddPolicy("spa", policy => policy
        .WithOrigins(spaOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        // Cross-origin SignalR (SPA on a different origin in dev) needs credentialed CORS;
        // valid here because the origins are an explicit allow-list, not AllowAnyOrigin.
        .AllowCredentials()));

    builder.Services.AddHealthChecks()
        .AddDbContextCheck<TeacherOS.Infrastructure.Persistence.AppDbContext>("database");

    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

        // AI endpoints are rate-limited per user (spec §16): 10 generations/minute.
        options.AddPolicy("ai", context =>
            System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirst(AppClaimTypes.UserId)?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "anon",
                _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));

        // Brute-force protection on credential endpoints: per source IP.
        options.AddPolicy("auth", context =>
            System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "anon",
                _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                {
                    PermitLimit = 15,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));
    });

    var app = builder.Build();

    app.UseForwardedHeaders();
    app.UseRequestLocalization();
    app.UseExceptionHandler();

    if (!app.Environment.IsDevelopment())
        app.UseHsts();

    // Baseline security headers on every response (API responses render nothing,
    // so a deny-all CSP is safe; Swagger is Development-only and unaffected there).
    // Exception: the protected media stream is embedded by the SPA (<iframe> for
    // documents), so only there frame-ancestors admits the SPA origins instead —
    // X-Frame-Options must be omitted on that route because DENY would still win.
    var streamCsp = $"default-src 'none'; frame-ancestors 'self' {string.Join(' ', spaOrigins)}";
    app.Use(async (context, next) =>
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";

        // API responses send no referrer anywhere. The app shell must send its origin (and
        // only its origin — never a path or query, so no link token can leak): an embedded
        // provider needs to know which site embeds it, and YouTube refuses to play without it
        // ("Error 153"). The iframe's own referrerpolicy attribute cannot grant this on its
        // own — WebKit, the engine of every iPhone browser, applies the page's policy to a
        // frame that a script adds, which is how the SPA builds its embeds.
        var isApi = context.Request.Path.StartsWithSegments("/api")
            || context.Request.Path.StartsWithSegments("/health");
        headers["Referrer-Policy"] = isApi ? "no-referrer" : "strict-origin-when-cross-origin";

        var isProtectedStream = context.Request.Path.StartsWithSegments("/api/v1/lessons/resources")
            && context.Request.Path.Value!.EndsWith("/stream", StringComparison.OrdinalIgnoreCase);
        if (isProtectedStream)
        {
            headers["Content-Security-Policy"] = streamCsp;
        }
        else
        {
            headers["X-Frame-Options"] = "DENY";
            // Deny-all CSP only on API surfaces: the bundled SPA in wwwroot must load
            // its own scripts and styles, and Swagger ships its own assets.
            if (isApi)
                headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
        }
        await next();
    });

    // Single-site hosting: `dotnet publish` + the deploy workflow place the Angular
    // build in wwwroot. In development wwwroot is absent and these are no-ops.
    // The explicit UseRouting below is load-bearing: without it, WebApplication
    // inserts routing at the top of the pipeline, the SPA fallback endpoint matches
    // asset URLs first, and StaticFiles skips any request that already has an endpoint.
    // pdf.js ships cmap tables (.bcmap) and standard font programs (.pfb) as binary assets
    // with no default MIME mapping. Without these registrations the static-file middleware
    // skips them and the SPA fallback returns index.html, so pdf.js gets HTML instead of the
    // asset and Arabic PDFs fail to render — even though the client is configured correctly.
    var staticContentTypes = new FileExtensionContentTypeProvider();
    staticContentTypes.Mappings[".bcmap"] = "application/octet-stream";
    staticContentTypes.Mappings[".pfb"] = "application/octet-stream";

    app.UseDefaultFiles();
    app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = staticContentTypes });
    app.UseRouting();

    // Request-completion logs carry who did it — audit-ready structured logs.
    // (Set via the diagnostic context because claims exist only after authentication.)
    app.UseSerilogRequestLogging(options =>
        options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
        {
            diagnosticContext.Set("UserId",
                httpContext.User.FindFirst(AppClaimTypes.UserId)?.Value ?? "anonymous");
            diagnosticContext.Set("TenantId",
                httpContext.User.FindFirst(AppClaimTypes.TenantId)?.Value ?? "none");
        });
    app.UseCors("spa");

    app.UseAuthentication();
    app.UseAuthorization();
    app.UseRateLimiter();

    // Subscription gate sits after authentication: the paying unit is the TENANT, resolved
    // from the caller's claims. Login, billing and the Paymob callbacks stay reachable so an
    // expired center can still sign in, see its state, and pay.
    app.UseMiddleware<SubscriptionEnforcementMiddleware>();

    // API docs are a development tool — never exposed in production.
    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", "Muthabr API v1");
            options.RoutePrefix = "swagger";
        });
    }

    app.MapControllers();
    app.MapHealthChecks("/health");
    app.MapHub<DocumentProcessingHub>("/hubs/document-processing");
    app.MapHub<AssistantHub>("/hubs/assistant");
    app.MapHub<ChatHub>("/hubs/chat");
    app.MapHub<ArenaHub>("/hubs/arena");

    // Job monitoring UI — development only (the dashboard has no auth wired here).
    if (app.Environment.IsDevelopment())
        app.MapHangfireDashboard("/hangfire");

    // SPA deep links (e.g. /lessons/123) fall back to index.html when the bundled
    // frontend is present; API, docs and health paths keep their real status codes.
    // The SPA's service worker makes the same decision in the browser, before a request
    // ever gets here: a prefix excluded below must also be excluded in
    // web/ngsw-config.json ("navigationUrls"), or the worker answers it with index.html.
    if (File.Exists(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "index.html")))
        app.MapFallbackToFile("{*path:regex(^(?!api/|swagger|openapi|health|hubs|hangfire).*$)}", "index.html");

    // Online-payment reconciliation: only scheduled when the feature is enabled.
    if (app.Configuration.GetValue<bool>("Payments:Paymob:Enabled"))
        RecurringJob.AddOrUpdate<TeacherOS.Api.Jobs.PaymobReconciliationJob>(
            "paymob-reconciliation", j => j.RunAsync(CancellationToken.None), "*/10 * * * *");

    // Migrate + seed (demo data only outside Production)
    try
    {
        await DbSeeder.SeedAsync(app.Services, seedDemoData: !app.Environment.IsProduction());
    }
    catch (Exception ex)
    {
        Log.Error(ex, "Database migration/seeding failed. Is SQL Server running? (docker compose up -d)");
    }

    // Live lessons: collect recordings that were not ready at the end, end abandoned sessions.
    // Scheduled only now because Hangfire needs the database the migration above creates on a
    // first boot — and never fatal: opening a lesson collects its recording too, so this job
    // adds promptness, not correctness.
    try
    {
        RecurringJob.AddOrUpdate<TeacherOS.Api.Jobs.LiveSessionMaintenanceJob>(
            "live-session-maintenance", j => j.RunAsync(CancellationToken.None), "*/2 * * * *");
    }
    catch (Exception ex)
    {
        Log.Error(ex, "Could not schedule live-session maintenance; recordings are still collected when their lesson is opened.");
    }

    // Kashier payments whose webhook never arrived. Scheduled even while Kashier is switched off:
    // that stops NEW payments, but a kiosk code handed out before can still be paid.
    try
    {
        RecurringJob.AddOrUpdate<TeacherOS.Api.Jobs.KashierReconciliationJob>(
            "kashier-reconciliation", j => j.RunAsync(CancellationToken.None), "*/10 * * * *");
    }
    catch (Exception ex)
    {
        Log.Error(ex, "Could not schedule Kashier reconciliation; payments are still credited by their webhooks.");
    }

    // Attendance: a sheet nobody ended closes on its own four hours after its session.
    try
    {
        RecurringJob.AddOrUpdate<TeacherOS.Api.Jobs.AttendanceAutoEndJob>(
            "attendance-auto-end", j => j.RunAsync(CancellationToken.None), "*/10 * * * *");
    }
    catch (Exception ex)
    {
        Log.Error(ex, "Could not schedule attendance auto-end; teachers can still end each lesson themselves.");
    }

    // Weekly parent reports: Friday 16:00 Cairo time, for centers that turned them on.
    try
    {
        TimeZoneInfo cairo;
        try { cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo"); }
        catch (TimeZoneNotFoundException) { cairo = TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time"); }
        RecurringJob.AddOrUpdate<TeacherOS.Api.Jobs.WeeklyParentReportJob>(
            "weekly-parent-reports", j => j.RunAsync(CancellationToken.None), "0 16 * * 5",
            new RecurringJobOptions { TimeZone = cairo });
    }
    catch (Exception ex)
    {
        Log.Error(ex, "Could not schedule weekly parent reports; teachers can still send them from the mastery map.");
    }

    // Verify the payment-secret encryption ring round-trips before it can silently orphan tenant
    // secrets. Runs after migration so the key table exists; fail fast only when payments are on.
    try
    {
        using var scope = app.Services.CreateScope();
        var protector = scope.ServiceProvider.GetRequiredService<ISecretProtector>();
        const string probe = "teacheros-secret-protector-selftest";
        if (protector.Unprotect(protector.Protect(probe)) != probe)
            throw new InvalidOperationException("Secret protector round-trip returned a different value.");
    }
    catch (Exception ex)
    {
        Log.Error(ex, "Payment secret-protector self-test failed; encrypted tenant secrets may be unreadable.");
        if (app.Configuration.GetValue<bool>("Payments:Paymob:Enabled")
            || app.Configuration.GetValue<bool>("Payments:Kashier:Enabled")) throw;
    }

    await app.RunAsync();
}
catch (Exception ex)
{
    Log.Fatal(ex, "TeacherOS API terminated unexpectedly");
}
finally
{
    await Log.CloseAndFlushAsync();
}
