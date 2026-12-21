// <copyright file="BuiltInVectorHandlers.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness.Vectors;

using System.Text.Json;

/// <summary>
/// Built-in synthetic vector handler registry used for harness self-checks.
/// Real area parity runs register area adapters against <see cref="VectorRunner"/>.
/// </summary>
public static class BuiltInVectorHandlers
{
    /// <summary>Handler key for the harness self-test identity handler.</summary>
    public const string IdentityHandlerName = "harness.identity";

    /// <summary>Registers built-in harness self-check handlers onto a runner.</summary>
    public static VectorRunner RegisterAll(VectorRunner runner)
    {
        return runner.Register(IdentityHandlerName, EvaluateIdentity, EvaluateIdentity);
    }

    private static JsonElement EvaluateIdentity(RealmId realm, JsonElement input)
    {
        var descriptor = RealmCatalog.Get(realm);
        var payload = new
        {
            realm = descriptor.Key,
            database = descriptor.DatabaseName,
            portOffset = descriptor.PortOffset,
            echo = input,
        };
        return JsonSerializer.SerializeToElement(payload);
    }
}
