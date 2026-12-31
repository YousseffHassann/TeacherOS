namespace TeacherOS.Api.Infrastructure;

/// <summary>
/// Fail-fast checks that stop the app from booting in Production with development
/// secrets. Crashing at startup with a clear message beats running exposed.
/// </summary>
public static class ProductionGuards
{
    public const string DevSigningKeyMarker = "CHANGE-ME-IN-PRODUCTION";
    public const string DevSqlPassword = "TeacherOS!Passw0rd";
    public const string DevMasterKeyId = "dev";

    public static void Enforce(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!environment.IsProduction()) return;

        var problems = new List<string>();

        var signingKey = configuration["Jwt:SigningKey"] ?? "";
        if (signingKey.Contains(DevSigningKeyMarker, StringComparison.OrdinalIgnoreCase))
            problems.Add("Jwt:SigningKey is the development default. Set Jwt__SigningKey to a random 64+ char secret.");

        var connectionString = configuration.GetConnectionString("Default") ?? "";
        if (connectionString.Contains(DevSqlPassword, StringComparison.Ordinal))
            problems.Add("The SQL connection string uses the development SA password. Set ConnectionStrings__Default with production credentials.");

        // Platform billing: an enabled online checkout with missing merchant secrets would
        // 500 at the first renewal attempt — refuse to boot instead.
        if (configuration.GetValue<bool>("PlatformBilling:PaymobEnabled")
            && (string.IsNullOrWhiteSpace(configuration["PlatformBilling:PaymobSecretKey"])
                || string.IsNullOrWhiteSpace(configuration["PlatformBilling:PaymobHmacSecret"])
                || string.IsNullOrWhiteSpace(configuration["PlatformBilling:PaymobPublicKey"])))
            problems.Add("PlatformBilling:PaymobEnabled is true but the platform Paymob credentials are incomplete. Set PlatformBilling__PaymobSecretKey, PlatformBilling__PaymobPublicKey and PlatformBilling__PaymobHmacSecret (and PlatformBilling__PaymobIntegrationIds__0).");

        // NexusWa pilot: half a configuration is worse than none — a base URL without a
        // key (or vice versa) means every flagged center's sends fail at first use.
        // Deliberately NOT requiring NexusWa:WebhookSecret: a send-only pilot is legal,
        // and the webhook endpoint fails closed (rejects everything) while it is empty.
        var nexusWaBaseUrl = configuration["NexusWa:BaseUrl"] ?? "";
        var nexusWaApiKey = configuration["NexusWa:ApiKey"] ?? "";
        if (string.IsNullOrWhiteSpace(nexusWaBaseUrl) != string.IsNullOrWhiteSpace(nexusWaApiKey))
            problems.Add("NexusWa is half-configured: set both NexusWa__BaseUrl and NexusWa__ApiKey, or neither (pilot off).");

        // Web Push: one VAPID key without the other is a typo, not a choice — and it would
        // surface only as notifications that silently never arrive.
        if (string.IsNullOrWhiteSpace(configuration["WebPush:PublicKey"])
            != string.IsNullOrWhiteSpace(configuration["WebPush:PrivateKey"]))
            problems.Add("WebPush is half-configured: set both WebPush__PublicKey and WebPush__PrivateKey, or neither (web push off).");

        // Protected live lessons: a partly filled Cloudflare Stream section would pass for
        // "off" and leave the admin wondering why the option never appears for any center.
        var streamSettings = TeacherOS.Infrastructure.LiveStream.CloudflareStreamOptions.Keys
            .Select(key => configuration[$"{TeacherOS.Infrastructure.LiveStream.CloudflareStreamOptions.SectionName}:{key}"])
            .ToList();
        if (streamSettings.Any(string.IsNullOrWhiteSpace) && !streamSettings.All(string.IsNullOrWhiteSpace))
            problems.Add("LiveStream:Cloudflare is half-configured: set all of AccountId, ApiToken, CustomerCode, SigningKeyId and SigningKeyPem (LiveStream__Cloudflare__…), or none (protected live lessons off).");

        // Lesson videos in R2: a partly filled section would pass for "off" and quietly keep
        // sending 3 GB videos to the web host's small disk.
        var r2Settings = TeacherOS.Infrastructure.Storage.R2StorageOptions.Keys
            .Select(key => configuration[$"{TeacherOS.Infrastructure.Storage.R2StorageOptions.SectionName}:{key}"])
            .ToList();
        if (r2Settings.Any(string.IsNullOrWhiteSpace) && !r2Settings.All(string.IsNullOrWhiteSpace))
            problems.Add("Storage:R2 is half-configured: set all of AccountId, AccessKeyId, SecretAccessKey and Bucket (Storage__R2__…), or none (lesson videos stay on local disk).");

        var adminPassword = configuration["Seed:AdminPassword"];
        if (adminPassword == "Admin123!")
            problems.Add("Seed:AdminPassword is the development default. Set Seed__AdminPassword before first boot.");

        // Online payments encrypt each center's Paymob and Kashier keys with an AES-256-GCM master
        // key from Payments:KeyProtection. In Production that must be a real key supplied by the
        // environment — not the dev key shipped in appsettings — or a DB/backup leak exposes
        // charge-creating secrets.
        if ((configuration.GetValue<bool>("Payments:Paymob:Enabled")
                || configuration.GetValue<bool>("Payments:Kashier:Enabled"))
            && (string.IsNullOrWhiteSpace(configuration["Payments:KeyProtection:ActiveKeyId"])
                || configuration["Payments:KeyProtection:ActiveKeyId"] == DevMasterKeyId))
            problems.Add("Payments:Paymob:Enabled or Payments:Kashier:Enabled is true but Payments:KeyProtection:ActiveKeyId is unset or still 'dev'. Provision a production master key (Payments__KeyProtection__Keys__<id>=<base64 32 bytes>) and point Payments__KeyProtection__ActiveKeyId at it, or tenant payment secrets are recoverable from a database backup.");

        if (problems.Count > 0)
            throw new InvalidOperationException(
                "Refusing to start in Production with development secrets:\n - " + string.Join("\n - ", problems));
    }
}
