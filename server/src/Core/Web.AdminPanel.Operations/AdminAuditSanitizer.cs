// <copyright file="AdminAuditSanitizer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using HNMO.Core.PlugIns;

/// <summary>Redacts secrets and sensitive fields before persisting audit logs (§3.4).</summary>
internal static class AdminAuditSanitizer
{
    private static readonly string[] SecretMarkers =
    [
        "password",
        "secret",
        "token",
        "securitycode",
        "keyhash",
        "authorization",
        "cookie",
        "credential",
        "recoverycode",
        "apikey",
        "privatekey",
    ];

    private static readonly JsonSerializerOptions SerializerOptions = CreateOptions();

    /// <summary>Serializes <paramref name="value"/> with <c>[Secret]</c> properties omitted and secret keys redacted.</summary>
    /// <param name="value">The value to serialize.</param>
    /// <returns>The sanitized JSON string.</returns>
    public static string Serialize(object? value)
    {
        if (value is null)
        {
            return "null";
        }

        var node = JsonSerializer.SerializeToNode(value, SerializerOptions);
        if (node is not null)
        {
            RedactNode(node);
        }

        return node?.ToJsonString(SerializerOptions) ?? "null";
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(typeInfo =>
        {
            if (typeInfo.Kind != JsonTypeInfoKind.Object)
            {
                return;
            }

            foreach (var prop in typeInfo.Properties)
            {
                if (prop.AttributeProvider is MemberInfo member
                    && member.IsDefined(typeof(SecretAttribute), inherit: true))
                {
                    prop.ShouldSerialize = static (_, _) => false;
                }
            }
        });

        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = resolver,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private static void RedactNode(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            foreach (var key in obj.Select(kvp => kvp.Key).ToList())
            {
                var child = obj[key];
                if (ShouldRedact(key, child))
                {
                    obj[key] = "[redacted]";
                }
                else if (child is not null)
                {
                    RedactNode(child);
                }
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is not null)
                {
                    RedactNode(item);
                }
            }
        }
    }

    private static bool ShouldRedact(string name, JsonNode? value)
    {
        var matchesMarker = SecretMarkers.Any(m => name.Contains(m, StringComparison.OrdinalIgnoreCase));
        if (!matchesMarker)
        {
            return false;
        }

        if (value is not JsonValue scalar)
        {
            return true;
        }

        if (scalar.TryGetValue<string>(out _))
        {
            return true;
        }

        return SecretMarkers.Any(m => string.Equals(name, m, StringComparison.OrdinalIgnoreCase));
    }
}
