using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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
using TeacherOS.Infrastructure.LiveStream;
using TeacherOS.Infrastructure.Notifications;
using TeacherOS.Infrastructure.Persistence;
using TeacherOS.Infrastructure.QrCodes;
using TeacherOS.Infrastructure.Storage;
using TeacherOS.Infrastructure.Storage.Terabox;
using TeacherOS.Infrastructure.Telegram;
using TeacherOS.Infrastructure.WebPush;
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

        // Online payments (Paymob, Kashier) — each center's own merchant secrets are encrypted at rest with
        // AES-256-GCM under a master key taken from configuration/environment
        // (Payments:KeyProtection). The keyed envelope survives redeploys and supports master-key
        // rotation; Production requires a non-dev key (enforced by ProductionGuards).
        services.Configure<SecretProtectionOptions>(configuration.GetSection(SecretProtectionOptions.SectionName));
        services.AddSingleton<ISecretProtector, AesGcmSecretProtector>();
        services.Configure<PaymobOptions>(configuration.GetSection(PaymobOptions.SectionName));
        services.Configure<Application.Payments.KashierOptions>(
            configuration.GetSection(Application.Payments.KashierOptions.SectionName));

        // Gateway adapters (typed HttpClients) + per-tenant credential resolution + webhook trust
        // boundary. Each call uses the tenant's OWN decrypted creds — never global config.
        services.AddHttpClient<IPaymentGateway, PaymobPaymentGateway>(c => c.Timeout = TimeSpan.FromSeconds(30));
        services.AddHttpClient<IKashierGateway, KashierPaymentGateway>(c => c.Timeout = TimeSpan.FromSeconds(30));
        services.AddScoped<IPaymentGatewayCredentialProvider, TenantGatewayCredentialProvider>();
        services.AddScoped<GatewayPaymentSettlement>();
        services.AddScoped<Application.Payments.IPaymobWebhookService, PaymobWebhookService>();
        services.AddScoped<Application.Payments.IKashierWebhookService, KashierWebhookService>();

        // Platform-subscription billing (the platform's own Paymob account, from configuration)
        services.Configure<Application.Billing.PlatformBillingOptions>(
            configuration.GetSection(Application.Billing.PlatformBillingOptions.SectionName));
        services.AddScoped<Application.Billing.IPlatformBillingWebhookService, PlatformBillingWebhookService>();

        // Tenancy & time
        services.AddScoped<ITenantProvider, TenantProvider>();
        services.AddSingleton<IClock, SystemClock>();

        // Background jobs establish their own tenant/user scope through this (no HTTP principal).
        services.AddScoped<IExecutionContextOverride, ExecutionContextOverride>();

        // Document text extraction for the question-extraction pipeline (DOCX/plain text).
        services.AddSingleton<IDocumentTextExtractor, DocumentTextExtractor>();
        // Stateless parser — a singleton, like the text extractor beside it.
        services.AddSingleton<ISpreadsheetReader, ClosedXmlSpreadsheetReader>();

        // Security services
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(o => !string.IsNullOrWhiteSpace(o.SigningKey) && o.SigningKey.Length >= 32,
                "Jwt:SigningKey must be configured and at least 32 characters.")
            .ValidateOnStart();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddSingleton<IPasswordHasherService, PasswordHasherService>();

        // QR codes
        services.AddSingleton<IQrCodeImageGenerator, QrCoderImageGenerator>();

        // Protected content storage & streaming grants
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<IStreamTokenService, HmacStreamTokenService>();
        // Lesson videos: the platform's own private Cloudflare R2 bucket, else its TeraBox
        // drive. With neither configured, videos stay on local disk like every other file.
        services.Configure<R2StorageOptions>(configuration.GetSection(R2StorageOptions.SectionName));
        services.AddSingleton<R2ObjectStorage>();
        services.Configure<TeraboxOptions>(configuration.GetSection(TeraboxOptions.SectionName));
        // The client follows redirects itself (the session cookie must not reach a download
        // CDN) and sends the cookie by hand, so the handler does neither.
        services.AddHttpClient(TeraboxClient.HttpClientName, c => c.Timeout = TimeSpan.FromMinutes(3))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddSingleton<ITeraboxClient, TeraboxClient>();
        services.AddSingleton<TeraboxObjectStorage>();
        services.AddSingleton<IObjectStorage>(sp => new ObjectStorageRouter(
            sp.GetRequiredService<R2ObjectStorage>(), sp.GetRequiredService<TeraboxObjectStorage>()));
        services.Configure<DocumentConversionOptions>(configuration.GetSection(DocumentConversionOptions.SectionName));
        // Pick the Office→PDF backend by what's configured, so a host that can't run LibreOffice
        // (e.g. shared IIS) can still convert: CloudConvert's hosted API (just an outbound call),
        // then a self-hosted Gotenberg service, else spawn local LibreOffice.
        var conversionConfig = configuration.GetSection(DocumentConversionOptions.SectionName);
        if (!string.IsNullOrWhiteSpace(conversionConfig[nameof(DocumentConversionOptions.CloudConvertApiKey)]))
            services.AddSingleton<IDocumentPdfConverter, CloudConvertDocumentPdfConverter>();
        else if (!string.IsNullOrWhiteSpace(conversionConfig[nameof(DocumentConversionOptions.ServiceUrl)]))
            services.AddSingleton<IDocumentPdfConverter, GotenbergDocumentPdfConverter>();
        else
            services.AddSingleton<IDocumentPdfConverter, LibreOfficeDocumentPdfConverter>();

        // Protected live lessons: the platform's own Cloudflare Stream account. Unconfigured,
        // the gateway reports itself off and live lessons run on YouTube links alone.
        services.Configure<CloudflareStreamOptions>(configuration.GetSection(CloudflareStreamOptions.SectionName));
        services.AddSingleton<ILiveStreamGateway, CloudflareStreamGateway>();

        // Outbound channels (each off unless configured) — replace the in-app-only
        // dispatcher; in-app rows are persisted by the notification service regardless.
        services.Configure<SmtpOptions>(configuration.GetSection(SmtpOptions.SectionName));
        services.Configure<TelegramOptions>(configuration.GetSection(TelegramOptions.SectionName));
        services.Configure<AppOptions>(configuration.GetSection(AppOptions.SectionName));
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddSingleton<TelegramBotClient>();
        services.AddSingleton<ITelegramSender>(sp => sp.GetRequiredService<TelegramBotClient>());
        services.AddHostedService<TelegramLinkPollingService>();
        // Linked-number WhatsApp gateway: WaPilot. (Green-API, its predecessor, has been
        // removed — a center still holding Green-API credentials must re-link in Account
        // settings, since the two issued different instance ids and tokens.)
        services.Configure<WhatsAppOptions>(configuration.GetSection(WhatsAppOptions.SectionName));
        services.AddSingleton<IWhatsAppSender, WaPilotWhatsAppSender>();
        // NexusWa pilot gateway: a parallel implementation behind the per-center
        // Tenant.WhatsAppGateway flag (null/WaPilot = the classic sender above, byte for
        // byte). Nothing is shared with the WaPilot registration — its own
        // options section, its own client, its own per-center column — so turning the
        // flag off restores exactly the old behaviour.
        services.Configure<NexusWaOptions>(configuration.GetSection(NexusWaOptions.SectionName));
        services.AddSingleton<NexusWaClient>();
        services.AddSingleton<INexusWaGateway>(sp => sp.GetRequiredService<NexusWaClient>());
        services.AddSingleton<IWhatsAppOptOutStore, NexusWaOptOutStore>();
        services.AddSingleton<NexusWaWhatsAppSender>();
        services.AddSingleton<IWhatsAppSenderResolver, WhatsAppSenderResolver>();
        services.AddScoped<INexusWaWebhookService, NexusWaWebhookService>();
        // Web Push to browsers and installed home-screen apps. Off until a VAPID key pair is
        // configured (WebPush:PublicKey/PrivateKey); no vendor account behind it.
        services.Configure<WebPushOptions>(configuration.GetSection(WebPushOptions.SectionName));
        services.AddSingleton<IWebPushSender, WebPushSender>();
        services.AddSingleton<BackgroundWebPush>();
        services.AddScoped<WebPushDelivery>();
        services.AddScoped<WebPushNotificationDispatcher>();
        services.AddScoped<IChatPushNotifier, WebPushChatNotifier>();
        services.AddScoped<SmtpNotificationDispatcher>();
        services.AddScoped<TelegramNotificationDispatcher>();
        services.AddScoped<WhatsAppNotificationDispatcher>();
        services.AddScoped<INotificationDispatcher, CompositeNotificationDispatcher>();

        // AI provider: picked explicitly, or inferred from the key in "Auto"
        // (sk-ant-… → Anthropic, AIza…/AQ.… → Gemini, other keys → OpenAI, none → stub).
        services.Configure<AiOptions>(configuration.GetSection(AiOptions.SectionName));
        services.AddSingleton<IAiCompletionProvider>(sp =>
            BuildCompletion(sp, sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value));

        // Assistant chat (multi-turn + tool calling + streaming). Every real provider is adapted
        // onto Microsoft.Extensions.AI's IChatClient: Anthropic natively, OpenAI-compatible hosts
        // (incl. Gemini via Google's OpenAI endpoint, Groq/OpenRouter via BaseUrl) through the
        // OpenAI client. Logging + OpenTelemetry wrap every call; no key → offline stub. The chain
        // (ApiKeys + Fallbacks) rotates like completions: a spent key rolls to the next candidate.
        services.AddSingleton<IAiChatProvider>(sp =>
        {
            var o = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value;
            var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
            var candidates = new List<(string, IAiChatProvider)>();
            foreach (var (label, entry) in ExpandChain(o))
            {
                var inner = AiChatClientFactory.Build(entry);
                if (inner is null) continue;
                var client = inner
                    .AsBuilder()
                    .UseLogging(loggerFactory)
                    .UseOpenTelemetry(loggerFactory, "TeacherOS.Assistant")
                    .Build();
                candidates.Add((label, new ChatClientChatProvider(client, entry.Model)));
            }

            return candidates.Count switch
            {
                0 => new StubChatProvider(),
                1 => candidates[0].Item2,
                _ => new FailoverChatProvider(candidates, sp.GetRequiredService<IClock>(),
                         sp.GetRequiredService<ILogger<FailoverChatProvider>>())
            };
        });

        // The question-bank document pipeline (extraction + embeddings + OCR) can run on a
        // dedicated provider via the QuestionBankAi section — e.g. Gemini, which unlike Groq
        // offers larger free limits and an embeddings API. Absent that section it reuses the
        // shared Ai provider / options.
        var qbOptions = QuestionBankOptions(configuration);
        // "Configured" means ANY candidate in the chain is real — a section holding only
        // fallback keys (its primary key still pending) must not be silently ignored.
        var qbConfigured = qbOptions is not null
            && ExpandChain(qbOptions).Any(c => c.Options.ResolveProvider() != "stub");
        services.AddKeyedSingleton<IAiCompletionProvider>(AiProviderKeys.QuestionBank, (sp, _) =>
            // "Offline" is a choice, not a missing key: don't fall through to the shared provider.
            qbOptions?.IsForcedOffline == true ? new StubCompletionProvider()
            : qbConfigured
                ? BuildCompletion(sp, qbOptions!)
                : sp.GetRequiredService<IAiCompletionProvider>());

        // OCR for scanned images/PDFs: a vision-capable model transcribes them. A single provider
        // (no rotation): the first real candidate in the chain — the primary whenever its key is
        // set, as before — falling back to the shared Ai provider like extraction does. Without
        // one, scans are refused with a clear message.
        services.AddSingleton<IOcrProvider>(sp =>
        {
            var options = qbConfigured || qbOptions?.IsForcedOffline == true
                ? qbOptions!
                : sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value;
            var real = ExpandChain(options)
                .FirstOrDefault(c => c.Options.ResolveProvider() != "stub").Options;
            return real is null
                ? new UnavailableOcrProvider()
                : ActivatorUtilities.CreateInstance<LlmVisionOcrProvider>(sp, Microsoft.Extensions.Options.Options.Create(real));
        });

        // Embeddings: Groq has NO embeddings API, so route strictly by key shape — Google →
        // Gemini embeddings, genuine OpenAI key → OpenAI embeddings, everything else (incl.
        // Groq gsk_) → the deterministic offline stub. Prefers the QuestionBankAi config.
        services.AddSingleton<IEmbeddingProvider>(sp =>
            BuildEmbedding(sp, qbOptions ?? sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value));

        return services;
    }

    private static AiOptions? QuestionBankOptions(IConfiguration configuration)
    {
        var section = configuration.GetSection("QuestionBankAi");
        return section.Exists() ? section.Get<AiOptions>() : null;
    }

    /// <summary>
    /// Flattens a config into its ordered failover chain of concrete single-key configs: the
    /// primary entry (one candidate per key when ApiKeys holds several), then each Fallbacks
    /// entry expanded the same way. The one place multi-key entries become rotation candidates —
    /// the providers themselves stay single-key.
    /// </summary>
    private static List<(string Label, AiOptions Options)> ExpandChain(AiOptions o)
    {
        var chain = new List<(string, AiOptions)>();
        Add("primary", o);
        var fallbacks = o.Fallbacks ?? [];
        for (var i = 0; i < fallbacks.Count; i++) Add($"fallback{i + 1}", fallbacks[i]);
        return chain;

        void Add(string label, AiOptions entry)
        {
            var expanded = entry.ExpandApiKeys();
            for (var k = 0; k < expanded.Count; k++)
                chain.Add((expanded.Count == 1 ? label : $"{label}-key{k + 1}", expanded[k]));
        }
    }

    private static IAiCompletionProvider BuildCompletion(IServiceProvider sp, AiOptions o)
    {
        // Primary keys first, then each configured fallback (skipping unconfigured/stub ones — a
        // stub would return canned text and mask real fallbacks behind it). With more than one
        // real candidate the calls are wrapped so a spent quota or an outage rolls over to the
        // next key/vendor instead of failing.
        var candidates = new List<(string, IAiCompletionProvider)>();
        foreach (var (label, entry) in ExpandChain(o))
            if (entry.ResolveProvider() != "stub")
                candidates.Add((label, BuildSingleCompletion(sp, entry)));

        return candidates.Count switch
        {
            0 => new StubCompletionProvider(),
            1 => candidates[0].Item2,
            _ => new FailoverCompletionProvider(candidates, sp.GetRequiredService<IClock>(),
                     sp.GetRequiredService<ILogger<FailoverCompletionProvider>>())
        };
    }

    private static IAiCompletionProvider BuildSingleCompletion(IServiceProvider sp, AiOptions o) =>
        o.ResolveProvider() switch
        {
            "anthropic" => ActivatorUtilities.CreateInstance<AnthropicCompletionProvider>(sp, Microsoft.Extensions.Options.Options.Create(o)),
            "openai" => new OpenAiCompletionProvider(Microsoft.Extensions.Options.Options.Create(o)),
            "gemini" => new GeminiCompletionProvider(Microsoft.Extensions.Options.Options.Create(o)),
            _ => new StubCompletionProvider()
        };

    private static IEmbeddingProvider BuildEmbedding(IServiceProvider sp, AiOptions o)
    {
        // Only embedding-capable providers count — a stub can't add real coverage, and would
        // otherwise "succeed" with offline vectors and hide a genuine fallback behind it.
        var candidates = new List<(string, IEmbeddingProvider)>();
        foreach (var (label, entry) in ExpandChain(o))
        {
            var provider = BuildSingleEmbedding(entry);
            if (provider is not StubEmbeddingProvider) candidates.Add((label, provider));
        }

        return candidates.Count switch
        {
            0 => new StubEmbeddingProvider(), // everything is stub — stay offline (behavior unchanged)
            1 => candidates[0].Item2,
            _ => new FailoverEmbeddingProvider(candidates, sp.GetRequiredService<IClock>(),
                     sp.GetRequiredService<ILogger<FailoverEmbeddingProvider>>())
        };
    }

    private static IEmbeddingProvider BuildSingleEmbedding(AiOptions o)
    {
        if (o.IsForcedOffline) return new StubEmbeddingProvider();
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
