// <copyright file="Live110WiringAndP2SecurityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Classic;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.Inspect;
using HNMO.GameLogic.ItemTrail;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.SeasonRules;
using HNMO.Integrity;
using HNMO.Security.Core;
using NUnit.Framework;

/// <summary>
/// Verifies 1.1.0 <see cref="HubFeatureGate"/> default-OFF registration for all 8 keys,
/// persisted <see cref="ClassicQuirksEvaluator"/> host config loading, and
/// <see cref="PlayerInspectService"/> P2 security fixes.
/// </summary>
[TestFixture]
public sealed class Live110WiringAndP2SecurityTests
{
    private static readonly string[] AllEight110Keys =
    [
        "classic_097d_quirks",
        "s6_s9_quirks_and_rules",
        "fun_lucky_dupe_mode",
        "public_item_trail",
        "inspect_equipment",
        "events_table_reminders",
        "dev-qa:bot-studio",
        "map-studio:enabled",
    ];

    private string _tempDir = null!;
    private string _settingsPath = null!;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-110-p2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._settingsPath = Path.Combine(this._tempDir, QuirksAndFunSettingsStore.DefaultFileName);
        QuirksAndFunSettingsStore.SettingsPathOverrideForTests = this._settingsPath;
        ClassicQuirksEvaluator.ResetOverrides();
    }

    [TearDown]
    public void TearDown()
    {
        ClassicQuirksEvaluator.ResetOverrides();
        QuirksAndFunSettingsStore.SettingsPathOverrideForTests = null;
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    [Test]
    public void HubFeatureGate_All8New110Keys_OnlyTheHostsChoicesOpenWhenHubOffOrUnentitled_AndTrueWhenEnabled()
    {
        var missingPolicy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Missing,
            false,
            false,
            [],
            [],
            [],
            0,
            null,
            null,
            "Missing");

        var freeTierPolicy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            true,
            false,
            [],
            [],
            [],
            1,
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddHours(1),
            "Free tier");

        var gateMissing = new HubFeatureGate(() => missingPolicy, subscribeToDeveloperHub: false);
        var gateFree = new HubFeatureGate(() => freeTierPolicy, subscribeToDeveloperHub: false);

        foreach (var key in AllEight110Keys)
        {
            // The everyday settings are the host's own choice (off in its settings by default); the others need the hub's word.
            var isHostsChoice = HostChoiceFeatures.Ids.Contains(key);
            Assert.That(gateMissing.IsFeatureAllowed(key), Is.EqualTo(isHostsChoice), $"{key} when Hub policy is missing.");
            Assert.That(gateFree.IsFeatureAllowed(key), Is.EqualTo(isHostsChoice), $"{key} when not explicitly enabled.");
        }

        var enabledPolicy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            true,
            true,
            [],
            AllEight110Keys,
            [],
            2,
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddHours(1),
            "All 1.1.0 enabled");

        var gateEnabled = new HubFeatureGate(() => enabledPolicy, subscribeToDeveloperHub: false);
        foreach (var key in AllEight110Keys)
        {
            Assert.That(gateEnabled.IsFeatureAllowed(key), Is.True, $"{key} must be true when explicitly enabled in valid Hub policy.");
        }
    }

    [Test]
    public void ClassicQuirksEvaluator_LoadsPersistedHostConfig_WithoutTestOverride()
    {
        var enabledPolicy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            true,
            true,
            [],
            [ClassicQuirksEvaluator.HubSwitchKey],
            [],
            1,
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddHours(1),
            "Valid");

        var policyReads = 0;
        ClassicQuirksEvaluator.PolicyProviderOverride = () =>
        {
            policyReads++;
            return enabledPolicy;
        };

        // Default persisted state (missing file) -> all toggles OFF, and the hub's policy isn't read: this runs at every hit.
        Assert.That(ClassicQuirksEvaluator.IsCurrentToggleActive(static c => c.ClassicLegacyManaShield, "classic"), Is.False);
        Assert.That(policyReads, Is.Zero);

        // Write persisted classicQuirks config as AdminPanel QuirksAndFunAdminService would.
        var json = JsonSerializer.Serialize(new
        {
            classicQuirks = new
            {
                classicLegacyManaShield = true,
            },
        });
        File.WriteAllText(this._settingsPath, json);
        QuirksAndFunSettingsStore.InvalidateCache();

        Assert.That(ClassicQuirksEvaluator.IsCurrentToggleActive(static c => c.ClassicLegacyManaShield, "classic"), Is.True);
        Assert.That(ClassicQuirksEvaluator.IsCurrentToggleActive(static c => c.ClassicLegacyManaShield, "s6"), Is.False);
    }

    [Test]
    public async Task PlayerInspectService_P2Fix_DerivesRealmServerSide_EnforcesPrivacyAndExcludesGmAsync()
    {
        var world = new FakeWorldProvider
        {
            Requester = new InspectPlayerSnapshot
            {
                RealmKey = "classic",
                AccountKey = "acc_req",
                CharacterName = "Requester",
                MapId = 0,
                PositionX = 120,
                PositionY = 120,
            },
            Target = new InspectPlayerSnapshot
            {
                RealmKey = "classic",
                AccountKey = "acc_tgt",
                CharacterName = "TargetHero",
                MapId = 0,
                PositionX = 122,
                PositionY = 122,
                MasterResetCount = 5,
                EquippedSlots = new Dictionary<int, InspectEquippedItem>
                {
                    [2] = new()
                    {
                        ItemGroup = 7,
                        ItemNumber = 1,
                        NameEn = "Dragon Helm",
                        NameVi = "Mũ Rồng",
                        UpgradeLevel = 11,
                        Has380Option = true,
                        HarmonyOption = "harm_1",
                        SocketOptions = ["sock_1"],
                    },
                },
            },
            GmTarget = new InspectPlayerSnapshot
            {
                RealmKey = "classic",
                AccountKey = "acc_gm",
                CharacterName = "GameMaster01",
                MapId = 0,
                PositionX = 121,
                PositionY = 121,
                IsGameMaster = true,
            },
        };

        var privacyStore = new InMemoryPlayerInspectPrivacyStore();
        var now = DateTimeOffset.UtcNow;
        var service = new PlayerInspectService(
            world,
            privacyStore,
            isFeatureEnabled: () => true,
            utcNow: () => now);

        // 1. Even if caller passes ?realm=s6, Classic filter applies because requester's server realm is "classic".
        var classicOutcome = await service.InspectAsync("s6", "acc_req", "Requester", "TargetHero", "en");
        Assert.Multiple(() =>
        {
            Assert.That(classicOutcome.StatusCode, Is.EqualTo(200));
            Assert.That(classicOutcome.Payload!.Character!.MasterResetCount, Is.EqualTo(0));
            Assert.That(classicOutcome.Payload.Slots[2].HarmonyOption, Is.Null);
            Assert.That(classicOutcome.Payload.Slots[2].Has380Option, Is.False);
            Assert.That(classicOutcome.Payload.Slots[2].SocketOptions, Is.Empty);
        });

        // 2. Rate limit cannot be bypassed by passing another ?realm=s9.
        var rateLimited = await service.InspectAsync("s9", "acc_req", "Requester", "TargetHero", "en");
        Assert.That(rateLimited.StatusCode, Is.EqualTo(429));

        // 3. Hide Equipment on server realm "classic" cannot be bypassed by passing ?realm=s6.
        now = now.AddSeconds(5);
        privacyStore.SetHideEquipment("classic", "acc_tgt", "TargetHero", hideEquipment: true, applyToAccount: false, now.UtcDateTime);
        var hiddenOutcome = await service.InspectAsync("s6", "acc_req", "Requester", "TargetHero", "en");
        Assert.Multiple(() =>
        {
            Assert.That(hiddenOutcome.StatusCode, Is.EqualTo(200));
            Assert.That(hiddenOutcome.Payload!.Status, Is.EqualTo("hidden_by_player"));
            Assert.That(hiddenOutcome.Payload.Slots, Is.Empty);
        });

        // 4. Game Master targets are excluded.
        now = now.AddSeconds(5);
        var gmOutcome = await service.InspectAsync("classic", "acc_req", "Requester", "GameMaster01", "en");
        Assert.That(gmOutcome.StatusCode, Is.EqualTo(404));
    }

    private sealed class FakeWorldProvider : IInspectWorldProvider
    {
        public InspectPlayerSnapshot? Requester { get; set; }

        public InspectPlayerSnapshot? Target { get; set; }

        public InspectPlayerSnapshot? GmTarget { get; set; }

        public ValueTask<InspectPlayerSnapshot?> FindOnlinePlayerAsync(string realmKey, string characterName, CancellationToken cancellationToken = default)
        {
            if (this.Requester is not null && string.Equals(this.Requester.CharacterName, characterName, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult<InspectPlayerSnapshot?>(this.Requester);
            }

            if (this.Target is not null && string.Equals(this.Target.CharacterName, characterName, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult<InspectPlayerSnapshot?>(this.Target);
            }

            if (this.GmTarget is not null && string.Equals(this.GmTarget.CharacterName, characterName, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult<InspectPlayerSnapshot?>(this.GmTarget);
            }

            return ValueTask.FromResult<InspectPlayerSnapshot?>(null);
        }

        public ValueTask<InspectPlayerSnapshot?> FindOnlinePlayerByAccountAsync(string realmKey, string accountKey, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(
                this.Requester is not null && string.Equals(this.Requester.AccountKey, accountKey, StringComparison.OrdinalIgnoreCase)
                    ? this.Requester
                    : null);
    }
}
