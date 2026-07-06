using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Serilog;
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
        .Enrich.FromLogContext());

    // Behind a reverse proxy (nginx/traefik), honor the original scheme/IP.
    builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders =
            Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor |
            Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();
    });

    // Layers
    builder.Services.AddApplication();
    builder.Services.AddInfrastructure(builder.Configuration);

    // Caller identity (adapter over HttpContext)
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<ICurrentUser, CurrentUserService>();

    // MVC + JSON
    builder.Services.AddControllers().AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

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
        });
    builder.Services.AddAuthorization();

    // OpenAPI + CORS for the SPA
    builder.Services.AddOpenApi();
    var spaOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
        ?? ["http://localhost:4200"];
    builder.Services.AddCors(options => options.AddPolicy("spa", policy => policy
        .WithOrigins(spaOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()));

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
    app.UseExceptionHandler();

    if (!app.Environment.IsDevelopment())
        app.UseHsts();

    // Baseline security headers on every response (API responses render nothing,
    // so a deny-all CSP is safe; Swagger is Development-only and unaffected there).
    app.Use(async (context, next) =>
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        if (!context.Request.Path.StartsWithSegments("/swagger"))
            headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
        await next();
    });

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

    // License gate sits in front of authentication: an expired serial blocks the API
    // itself, not just authorized areas. Docs/health/license-status stay reachable.
    app.UseMiddleware<LicenseEnforcementMiddleware>();

    app.UseAuthentication();
    app.UseAuthorization();
    app.UseRateLimiter();

    // API docs are a development tool — never exposed in production.
    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", "TeacherOS API v1");
            options.RoutePrefix = "swagger";
        });
    }

    app.MapControllers();
    app.MapHealthChecks("/health");

    // Migrate + seed (demo data only outside Production)
    try
    {
        await DbSeeder.SeedAsync(app.Services, seedDemoData: !app.Environment.IsProduction());
    }
    catch (Exception ex)
    {
        Log.Error(ex, "Database migration/seeding failed. Is SQL Server running? (docker compose up -d)");
    }

    var license = app.Services.GetRequiredService<ILicenseService>().GetStatus();
    if (license.IsValid)
        Log.Information("License valid for {Customer} until {Expiry:yyyy-MM-dd} ({Days} days left)",
            license.Customer, license.ExpiresAtUtc, license.DaysRemaining);
    else
        Log.Warning("LICENSE INVALID: {Reason} — API requests will be rejected with 403", license.FailureReason);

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
