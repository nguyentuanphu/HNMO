// <copyright file="FeaturePolicyMap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections.Frozen;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Limits;

/// <summary>
/// Maps licensed commercial Hub feature identifiers to their gated <see cref="PlugInManager"/> plug-in GUIDs.
/// Unmapped plug-ins default to allowed.
/// </summary>
public static class FeaturePolicyMap
{
    private static readonly FrozenDictionary<Guid, string> PlugInToFeatureMap = new Dictionary<Guid, string>
    {
        [Guid.Parse("C4F1A7D2-3B8E-4E59-9A16-7D2E5B3C8F41")] = "payments-vip:bank-topups",

        [Guid.Parse("8F5E4988-DB22-4313-BDBD-09A680AD92F8")] = "payments-vip:cashshop",
        [Guid.Parse("F93615F5-7924-4CA3-833F-A9040991C4B2")] = "payments-vip:cashshop",
        [Guid.Parse("29A6D015-A94B-4F96-A638-6134DDC9ED0C")] = "payments-vip:cashshop",
        [Guid.Parse("B53546ED-BF6D-43EE-9F51-E8663B4E663D")] = "payments-vip:cashshop",
        [Guid.Parse("1F7F1A32-63DE-429D-96A5-2EEB1B0F2B5B")] = "payments-vip:cashshop",
        [Guid.Parse("17CF1AEA-92FE-468E-ABBA-A08A4710BC99")] = "payments-vip:cashshop",
        [Guid.Parse("AAFBDBF5-82EE-48B3-8A73-882926519409")] = "payments-vip:cashshop",
        [Guid.Parse("5C8E3A61-0B7F-4D92-A4E6-19F2C7B83D05")] = "payments-vip:cashshop",

        [Guid.Parse("FF970BE2-DF92-4371-9FE0-C16E9DCA7AB9")] = "payments-vip:market",
        [Guid.Parse("C9DF78E0-AC93-42A0-AD0C-2A83165A6522")] = "payments-vip:market",

        [Guid.Parse("A1C4E7F2-3B8D-4A09-8E5C-2D6F0B3A7E14")] = "ultimate-autoplay:offlevel",
        [Guid.Parse("E3D4C5B6-A789-4012-B345-C67890D1E2F3")] = "studio-content:item-defs",
        [Guid.Parse("E2F4A891-5B7C-4D32-9E10-7A3B2C8D5F19")] = "studio-content:custom-ranks",
        [Guid.Parse("1D4E7A93-8C52-4F6B-A019-5E2B8D3C7A40")] = "studio-content:vault-chaos",
        [Guid.Parse("8B2CD316-C4B0-452F-8C7D-CE696356D437")] = "studio-content:npcs",

        [Guid.Parse("8C2F4E71-3B6A-4D95-A0E8-6F1D2C7B9A34")] = "studio-content:rules-balance",
        [Guid.Parse("59E5B45F-0A3D-4BAF-8B6C-9E1D2F3A4B5C")] = "studio-content:rules-balance",

        [Guid.Parse("A95A8D2F-A0C3-442E-995C-005B5C1B42D2")] = "enterprise-security:anti-cheat",

        [Guid.Parse("2C779F5E-379E-4CE0-BFCC-CA6455D757B3")] = "enterprise-security:connection-limits",
        [Guid.Parse("7CCAB352-EB98-48E4-A6D1-751F3E45EBFD")] = "enterprise-security:connection-limits",

        [Guid.Parse("5B7E2C1A-9D43-4F6E-8A21-3C0F7D9B4E62")] = "whitelabel-classic:whitelabel-client",
    }.ToFrozenDictionary();

    /// <summary>Gets all mapped plug-in GUIDs and their Hub feature identifiers.</summary>
    public static IReadOnlyDictionary<Guid, string> Mappings => PlugInToFeatureMap;

    /// <summary>Gets the Hub feature identifier required for <paramref name="plugInId"/>, or <c>null</c> if unmapped.</summary>
    /// <param name="plugInId">The plug-in GUID.</param>
    /// <returns>The feature key, or <c>null</c>.</returns>
    public static string? GetFeatureId(Guid plugInId)
        => PlugInToFeatureMap.GetValueOrDefault(plugInId);

    /// <summary>Evaluates whether <paramref name="plugInId"/> is allowed under <paramref name="gate"/>.</summary>
    /// <param name="plugInId">The plug-in GUID.</param>
    /// <param name="gate">The optional Hub feature gate.</param>
    /// <returns><c>true</c> if unmapped, <paramref name="gate"/> is <c>null</c>, or <paramref name="gate"/> allows the feature.</returns>
    public static bool IsPlugInAllowed(Guid plugInId, IHubFeatureGate? gate)
        => gate is null || !PlugInToFeatureMap.TryGetValue(plugInId, out var featureId) || gate.IsAllowed(featureId);

    /// <summary>Binds <paramref name="plugInManager"/> to <paramref name="gate"/>.</summary>
    /// <param name="plugInManager">The plug-in manager.</param>
    /// <param name="gate">The Hub feature gate.</param>
    /// <returns>A subscription that clears the policy gate when disposed without retaining <paramref name="plugInManager"/>.</returns>
    public static IDisposable Bind(PlugInManager plugInManager, IHubFeatureGate? gate)
    {
        ArgumentNullException.ThrowIfNull(plugInManager);
        plugInManager.SetRuntimePolicyGate(id => IsPlugInAllowed(id, gate));
        plugInManager.ApplyRuntimePolicy();
        return new PolicySubscription(plugInManager);
    }

    private sealed class PolicySubscription(PlugInManager manager) : IDisposable
    {
        private WeakReference<PlugInManager>? _managerRef = new(manager);

        public void Dispose()
        {
            var managerRef = Interlocked.Exchange(ref this._managerRef, null);
            if (managerRef is not null && managerRef.TryGetTarget(out var target))
            {
                target.SetRuntimePolicyGate(null);
                target.ApplyRuntimePolicy();
            }
        }
    }
}
