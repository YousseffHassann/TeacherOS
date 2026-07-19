using Azure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TeacherOS.Application.Abstractions;
using TeacherOS.Infrastructure.Payments;
using TeacherOS.Infrastructure.Security;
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

        // Online payments (Paymob) — encryption at rest for each center's own merchant secrets.
        // The Data Protection key ring is PERSISTED TO THE DATABASE so it survives container
        // redeploys; an ephemeral ring would orphan every encrypted tenant secret. The ring itself
        // is PROTECTED AT REST by an Azure Key Vault key (envelope encryption) whenever a key id is
        // configured, so a DB/backup leak cannot decrypt tenant secrets. In local dev the key id is
        // absent and the ring is unprotected; Production with payments enabled requires it
        // (enforced by ProductionGuards).
        var dataProtection = services.AddDataProtection()
            .SetApplicationName("TeacherOS")
            .PersistKeysToDbContext<AppDbContext>();
        var keyVaultKeyId = configuration["Payments:KeyProtection:KeyVaultKeyId"];
        if (!string.IsNullOrWhiteSpace(keyVaultKeyId))
            dataProtection.ProtectKeysWithAzureKeyVault(new Uri(keyVaultKeyId), new DefaultAzureCredential());
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        services.Configure<PaymobOptions>(configuration.GetSection(PaymobOptions.SectionName));

        // Gateway adapter (typed HttpClient) + per-tenant credential resolution + webhook trust
        // boundary. Each call uses the tenant's OWN decrypted creds — never global config.
        services.AddHttpClient<IPaymentGateway, PaymobPaymentGateway>(c => c.Timeout = TimeSpan.FromSeconds(30));
        services.AddScoped<IPaymentGatewayCredentialProvider, TenantPaymobCredentialProvider>();
        services.AddScoped<Application.Payments.IPaymobWebhookService, PaymobWebhookService>();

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
            BuildCompletion(sp, sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value));

        // The question-bank document pipeline (extraction + embeddings + OCR) can run on a
        // dedicated provider via the QuestionBankAi section — e.g. Gemini, which unlike Groq
        // offers larger free limits and an embeddings API. Absent that section it reuses the
        // shared Ai provider / options.
        var qbOptions = QuestionBankOptions(configuration);
        services.AddKeyedSingleton<IAiCompletionProvider>(AiProviderKeys.QuestionBank, (sp, _) =>
            qbOptions is not null && qbOptions.ResolveProvider() != "stub"
                ? BuildCompletion(sp, qbOptions)
                : sp.GetRequiredService<IAiCompletionProvider>());

        // OCR for scanned images/PDFs: a vision-capable model transcribes them; runs on the
        // question-bank provider (Gemini is vision-capable) or the offline stub.
        services.AddSingleton<IOcrProvider>(sp =>
        {
            var options = qbOptions ?? sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value;
            return options.ResolveProvider() == "stub"
                ? new StubOcrProvider()
                : ActivatorUtilities.CreateInstance<LlmVisionOcrProvider>(sp, Microsoft.Extensions.Options.Options.Create(options));
        });

        // Embeddings: Groq has NO embeddings API, so route strictly by key shape — Google →
        // Gemini embeddings, genuine OpenAI key → OpenAI embeddings, everything else (incl.
        // Groq gsk_) → the deterministic offline stub. Prefers the QuestionBankAi config.
        services.AddSingleton<IEmbeddingProvider>(sp =>
            BuildEmbedding(qbOptions ?? sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value));

        return services;
    }

    private static AiOptions? QuestionBankOptions(IConfiguration configuration)
    {
        var section = configuration.GetSection("QuestionBankAi");
        return section.Exists() ? section.Get<AiOptions>() : null;
    }

    private static IAiCompletionProvider BuildCompletion(IServiceProvider sp, AiOptions o) =>
        o.ResolveProvider() switch
        {
            "anthropic" => ActivatorUtilities.CreateInstance<AnthropicCompletionProvider>(sp, Microsoft.Extensions.Options.Options.Create(o)),
            "openai" => new OpenAiCompletionProvider(Microsoft.Extensions.Options.Options.Create(o)),
            "gemini" => new GeminiCompletionProvider(Microsoft.Extensions.Options.Options.Create(o)),
            _ => new StubCompletionProvider()
        };

    private static IEmbeddingProvider BuildEmbedding(AiOptions o)
    {
        var opts = Microsoft.Extensions.Options.Options.Create(o);
        if (o.KeyLooksGoogle()) return new GeminiEmbeddingProvider(opts);
        // Genuine OpenAI keys ("sk-…" but not Anthropic's "sk-ant-…") or an explicit embedding
        // key can do OpenAI embeddings; a Groq "gsk_" key cannot, so it falls through to stub.
        var openAiCapable = !string.IsNullOrWhiteSpace(o.EmbeddingApiKey)
            || (o.ResolveApiKey() is { } k
                && k.StartsWith("sk-", StringComparison.Ordinal)
                && !k.StartsWith("sk-ant-", StringComparison.Ordinal));
        return openAiCapable ? new OpenAiEmbeddingProvider(opts) : new StubEmbeddingProvider();
    }
}
