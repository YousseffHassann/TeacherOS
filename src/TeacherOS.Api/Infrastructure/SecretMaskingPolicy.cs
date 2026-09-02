using System.Reflection;
using Serilog.Core;
using Serilog.Events;

namespace TeacherOS.Api.Infrastructure;

/// <summary>
/// Serilog destructuring policy that masks the VALUE of any property whose name is on a
/// sensitive allow-list, whenever one of our own objects is logged structurally
/// (<c>log.Information("{@X}", x)</c>). Defense-in-depth only: services must still avoid logging
/// secret-bearing objects, raw callback bodies, or Authorization headers at all.
/// </summary>
public sealed class SecretMaskingPolicy : IDestructuringPolicy
{
    private const string Mask = "***";

    private static readonly HashSet<string> Sensitive = new(StringComparer.OrdinalIgnoreCase)
    {
        "SecretKey", "HmacSecret", "ApiKey", "ApiKeys", "ApiToken", "Password", "Hmac", "WebhookSecret",
        "ClientSecret", "SecretKeyEncrypted", "HmacSecretEncrypted", "ApiKeyEncrypted",
        "PreviousHmacSecretEncrypted", "PaymobSecretKey", "PaymobHmacSecret", "PaymobApiKey",
        "SigningKey", "TokenHash", "PasswordHash"
    };

    public bool TryDestructure(object value, ILogEventPropertyValueFactory propertyValueFactory, out LogEventPropertyValue result)
    {
        var type = value.GetType();

        // Only touch our own types so framework/third-party logging is unaffected.
        if (type.Namespace is null || !type.Namespace.StartsWith("TeacherOS", StringComparison.Ordinal))
        {
            result = null!;
            return false;
        }

        var properties = type
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0);

        var logProperties = new List<LogEventProperty>();
        foreach (var property in properties)
        {
            var propertyValue = Sensitive.Contains(property.Name)
                ? propertyValueFactory.CreatePropertyValue(Mask)
                : propertyValueFactory.CreatePropertyValue(SafeGet(property, value), destructureObjects: true);
            logProperties.Add(new LogEventProperty(property.Name, propertyValue));
        }

        result = new StructureValue(logProperties, type.Name);
        return true;
    }

    private static object? SafeGet(PropertyInfo property, object target)
    {
        try { return property.GetValue(target); }
        catch { return "<unreadable>"; }
    }
}
