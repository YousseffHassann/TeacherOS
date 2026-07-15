using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Ai;
using TeacherOS.Application.Common;
using TeacherOS.Application.Notifications;
using TeacherOS.Infrastructure.Ai;
using TeacherOS.Infrastructure.Auth;
using TeacherOS.Infrastructure.Documents;
using TeacherOS.Infrastructure.Execution;
using TeacherOS.Infrastructure.Notifications;
using TeacherOS.Infrastructure.Licensing;
using TeacherOS.Infrastructure.Persistence;
using TeacherOS.Infrastructure.QrCodes;
using TeacherOS.Infrastructure.Storage;
using TeacherOS.Infrastructure.Telegram;
using TeacherOS.Infrastructure.WhatsApp;
using TeacherOS.Infrastructure.Tenancy;

namespace TeacherOS.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Persistence
        services.AddScoped<AuditSaveChangesInterceptor>();
        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            options.UseSqlServer(
                configuration.GetConnectionString("Default"),
                sql => sql.EnableRetryOnFailure());
            options.AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>());
        });
        services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        // Tenancy & time
        services.AddScoped<ITenantProvider, TenantProvider>();
        services.AddSingleton<IClock, SystemClock>();

        // Background jobs establish their own tenant/user scope through this (no HTTP principal).
        services.AddScoped<IExecutionContextOverride, ExecutionContextOverride>();

        // Document text extraction for the question-extraction pipeline (DOCX/plain text).
        services.AddSingleton<IDocumentTextExtractor, DocumentTextExtractor>();

        // Security services
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(o => !string.IsNullOrWhiteSpace(o.SigningKey) && o.SigningKey.Length >= 32,
                "Jwt:SigningKey must be configured and at least 32 characters.")
            .ValidateOnStart();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddSingleton<IPasswordHasherService, PasswordHasherService>();

        // Licensing (serial number) & QR codes
        services.Configure<LicenseOptions>(configuration.GetSection(LicenseOptions.SectionName));
        services.AddSingleton<ILicenseService, EcdsaLicenseService>();
        services.AddSingleton<IQrCodeImageGenerator, QrCoderImageGenerator>();

        // Protected content storage & streaming grants
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<IStreamTokenService, HmacStreamTokenService>();

        // Outbound channels (each off unless configured) — replace the in-app-only
        // dispatcher; in-app rows are persisted by the notification service regardless.
        services.Configure<SmtpOptions>(configuration.GetSection(SmtpOptions.SectionName));
        services.Configure<TelegramOptions>(configuration.GetSection(TelegramOptions.SectionName));
        services.Configure<AppOptions>(configuration.GetSection(AppOptions.SectionName));
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddSingleton<TelegramBotClient>();
        services.AddSingleton<ITelegramSender>(sp => sp.GetRequiredService<TelegramBotClient>());
        services.AddHostedService<TelegramLinkPollingService>();
        services.Configure<WhatsAppOptions>(configuration.GetSection(WhatsAppOptions.SectionName));
        services.AddSingleton<IWhatsAppSender, GreenApiWhatsAppSender>();
        services.AddScoped<SmtpNotificationDispatcher>();
        services.AddScoped<TelegramNotificationDispatcher>();
        services.AddScoped<WhatsAppNotificationDispatcher>();
        services.AddScoped<INotificationDispatcher, CompositeNotificationDispatcher>();

        // AI provider: picked explicitly, or inferred from the key in "Auto"
        // (sk-ant-… → Anthropic, AIza…/AQ.… → Gemini, other keys → OpenAI, none → stub).
        services.Configure<AiOptions>(configuration.GetSection(AiOptions.SectionName));
        services.AddSingleton<IAiCompletionProvider>(sp =>
        {
            var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value;
            return options.ResolveProvider() switch
            {
                "anthropic" => ActivatorUtilities.CreateInstance<AnthropicCompletionProvider>(sp),
                "openai" => ActivatorUtilities.CreateInstance<OpenAiCompletionProvider>(sp),
                "gemini" => ActivatorUtilities.CreateInstance<GeminiCompletionProvider>(sp),
                _ => new StubCompletionProvider()
            };
        });

        // OCR for scanned images/PDFs: the same vision-capable model transcribes them, so no
        // extra OCR service — falls back to the offline stub when no key is configured.
        services.AddSingleton<IOcrProvider>(sp =>
        {
            var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value;
            return options.ResolveProvider() == "stub"
                ? new StubOcrProvider()
                : ActivatorUtilities.CreateInstance<LlmVisionOcrProvider>(sp);
        });

        // Embeddings (question-bank semantic layer): OpenAI when a key resolves, else the
        // deterministic offline stub so dedup/search still work without a network.
        services.AddSingleton<IEmbeddingProvider>(sp =>
        {
            var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value;
            return string.IsNullOrWhiteSpace(options.ResolveEmbeddingApiKey())
                ? new StubEmbeddingProvider()
                : ActivatorUtilities.CreateInstance<OpenAiEmbeddingProvider>(sp);
        });

        return services;
    }
}
