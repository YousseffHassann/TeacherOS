namespace TeacherOS.Api.Infrastructure;

/// <summary>
/// Fail-fast checks that stop the app from booting in Production with development
/// secrets. Crashing at startup with a clear message beats running exposed.
/// </summary>
public static class ProductionGuards
{
    public const string DevSigningKeyMarker = "CHANGE-ME-IN-PRODUCTION";
    public const string DevSqlPassword = "TeacherOS!Passw0rd";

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

        if (string.IsNullOrWhiteSpace(configuration["License:SerialNumber"]))
            problems.Add("License:SerialNumber is empty. Issue a serial with TeacherOS.LicenseGen and set License__SerialNumber.");

        var adminPassword = configuration["Seed:AdminPassword"];
        if (adminPassword == "Admin123!")
            problems.Add("Seed:AdminPassword is the development default. Set Seed__AdminPassword before first boot.");

        // Online payments store each center's Paymob secret + HMAC keys encrypted under the Data
        // Protection key ring. In Production that ring MUST be protected at rest (a KMS/cert), or a
        // DB/backup leak exposes charge-creating secrets. Refuse to enable payments without it.
        if (configuration.GetValue<bool>("Payments:Paymob:Enabled")
            && string.IsNullOrWhiteSpace(configuration["Payments:KeyProtection:CertPath"])
            && string.IsNullOrWhiteSpace(configuration["Payments:KeyProtection:CertThumbprint"]))
            problems.Add("Payments:Paymob:Enabled is true but no Data Protection key-ring protection is configured (Payments:KeyProtection:CertPath or CertThumbprint). Encrypted tenant payment secrets would be recoverable from a database backup.");

        if (problems.Count > 0)
            throw new InvalidOperationException(
                "Refusing to start in Production with development secrets:\n - " + string.Join("\n - ", problems));
    }
}
