using System.Security.Cryptography;
using System.Text.Json;

// TeacherOS license tool.
//   keygen                                        -> prints a new ECDSA P-256 key pair
//   issue --private-key <b64> --customer <name>
//         [--months 3] [--from yyyy-MM-dd]        -> prints a signed serial number
//   inspect --serial <serial>                     -> decodes a serial's payload
//
// Serial format: TOS1.<base64url(payload-json)>.<base64url(ecdsa-p1363-signature)>
// The API validates with the PUBLIC key only (License:PublicKey in appsettings).

const string SerialPrefix = "TOS1";
const string ProductName = "TeacherOS";
var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = false };

return args.FirstOrDefault() switch
{
    "keygen" => KeyGen(),
    "issue" => Issue(args),
    "inspect" => Inspect(args),
    _ => Usage()
};

int KeyGen()
{
    using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    Console.WriteLine("PrivateKey (keep secret, used only by this tool):");
    Console.WriteLine(Convert.ToBase64String(ecdsa.ExportPkcs8PrivateKey()));
    Console.WriteLine();
    Console.WriteLine("PublicKey (put in appsettings License:PublicKey):");
    Console.WriteLine(Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo()));
    return 0;
}

int Issue(string[] arguments)
{
    var privateKey = GetOption(arguments, "--private-key");
    var customer = GetOption(arguments, "--customer");
    if (privateKey is null || customer is null) return Usage();

    var months = int.TryParse(GetOption(arguments, "--months"), out var m) ? m : 3;
    var issued = DateTime.TryParse(GetOption(arguments, "--from"), out var from)
        ? DateTime.SpecifyKind(from, DateTimeKind.Utc)
        : DateTime.UtcNow;

    var payload = new
    {
        product = ProductName,
        customer,
        issuedUtc = issued,
        expiresUtc = issued.AddMonths(months)
    };
    var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, jsonOptions);

    using var ecdsa = ECDsa.Create();
    ecdsa.ImportPkcs8PrivateKey(Convert.FromBase64String(privateKey), out _);
    var signature = ecdsa.SignData(payloadBytes, HashAlgorithmName.SHA256);

    var inv = System.Globalization.CultureInfo.InvariantCulture;
    Console.WriteLine($"Customer : {customer}");
    Console.WriteLine($"Issued   : {payload.issuedUtc.ToString("yyyy-MM-dd", inv)}");
    Console.WriteLine($"Expires  : {payload.expiresUtc.ToString("yyyy-MM-dd", inv)} ({months} months)");
    Console.WriteLine();
    Console.WriteLine("SerialNumber (put in appsettings License:SerialNumber):");
    Console.WriteLine($"{SerialPrefix}.{B64Url(payloadBytes)}.{B64Url(signature)}");
    return 0;
}

int Inspect(string[] arguments)
{
    var serial = GetOption(arguments, "--serial");
    var parts = serial?.Split('.');
    if (parts is not { Length: 3 } || parts[0] != SerialPrefix)
    {
        Console.Error.WriteLine("Serial is missing or malformed.");
        return 1;
    }
    var padded = parts[1].Replace('-', '+').Replace('_', '/');
    padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
    Console.WriteLine(JsonSerializer.Serialize(
        JsonDocument.Parse(Convert.FromBase64String(padded)).RootElement,
        new JsonSerializerOptions { WriteIndented = true }));
    return 0;
}

static string? GetOption(string[] arguments, string name)
{
    var index = Array.IndexOf(arguments, name);
    return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
}

static string B64Url(byte[] data) =>
    Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

static int Usage()
{
    Console.Error.WriteLine("""
        TeacherOS.LicenseGen
          keygen
          issue --private-key <base64> --customer <name> [--months 3] [--from yyyy-MM-dd]
          inspect --serial <serial>
        """);
    return 1;
}
