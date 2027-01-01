// <copyright file="Batch65CastleSiegeSkillSwitchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Tests for Topic 4 of Batch #65: the Castle Siege skill switch.</summary>
[TestFixture]
internal sealed class Batch65CastleSiegeSkillSwitchTests : ActionTestBase
{
    /// <summary>All seven governed skill numbers and master-tree upgrades replacing them are recognized.</summary>
    [Test]
    public void IdentifiesAllSevenSiegeSkillsAndMasterUpgrades()
    {
        short[] numbers = [44, 45, 46, 57, 73, 74, 269];
        Assert.Multiple(() =>
        {
            foreach (var n in numbers)
            {
                Assert.That(CastleSiegeSkillSwitch.IsSiegeSkill(new Skill { Number = n }), Is.True, $"Skill {n}");
            }

            var baseSkill = new Skill { Number = 74 };
            var masterSkill = new Skill
            {
                Number = 550,
                MasterDefinition = new MasterSkillDefinition { ReplacedSkill = baseSkill },
            };
            Assert.That(CastleSiegeSkillSwitch.IsSiegeSkill(masterSkill), Is.True);
            Assert.That(CastleSiegeSkillSwitch.IsSiegeSkill(new Skill { Number = 9 }), Is.False);
        });
    }

    /// <summary>Default off refuses governed skills on ordinary maps and inactive siege map, allows toggle on non-Classic, and forces off on Classic.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EnforcesDefaultOffToggleAndClassicOverrideWithNotificationsAsync()
    {
        this.World.Players.Add(this.Player);
        var notifications = new List<(string Name, bool Allow)>();
        CastleSiegeSkillSwitch.SetNotifier(this.World, (p, allow) =>
        {
            notifications.Add((p.Name, allow));
            return default;
        });

        await CastleSiegeSkillSwitch.NotifyPlayerAsync(this.Player).ConfigureAwait(false);
        Assert.That(notifications, Is.EqualTo(new[] { (this.Player.Name, false) }));

        var siegeSkill = new Skill { Number = 44 };
        var masterUpgrade = new Skill
        {
            Number = 601,
            MasterDefinition = new MasterSkillDefinition { ReplacedSkill = new Skill { Number = 269 } },
        };
        var normalSkill = new Skill { Number = 9 };

        Assert.Multiple(() =>
        {
            Assert.That(CastleSiegeSkillSwitch.GetEffectiveAllowOnOrdinaryMaps(this.World), Is.False);
            Assert.That(CastleSiegeSkillSwitch.CanUseSkill(this.Player, siegeSkill), Is.False);
            Assert.That(CastleSiegeSkillSwitch.CanUseSkill(this.Player, masterUpgrade), Is.False);
            Assert.That(CastleSiegeSkillSwitch.CanUseSkill(this.Player, normalSkill), Is.True);
        });

        // Turning on non-Classic enables ordinary-map usage and notifies connected players immediately.
        var enabled = await CastleSiegeSkillSwitch.SetAllowOnOrdinaryMapsAsync(this.World, true).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(enabled, Is.True);
            Assert.That(CastleSiegeSkillSwitch.CanUseSkill(this.Player, siegeSkill), Is.True);
            Assert.That(CastleSiegeSkillSwitch.CanUseSkill(this.Player, masterUpgrade), Is.True);
            Assert.That(notifications.Last(), Is.EqualTo((this.Player.Name, true)));
        });

        // Turning back off refuses on ordinary maps and notifies again.
        var disabled = await CastleSiegeSkillSwitch.SetAllowOnOrdinaryMapsAsync(this.World, false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(disabled, Is.False);
            Assert.That(CastleSiegeSkillSwitch.CanUseSkill(this.Player, siegeSkill), Is.False);
            Assert.That(notifications.Last(), Is.EqualTo((this.Player.Name, false)));
        });

        // Classic overrides the toggle to false even when host sets true.
        var classicRealm = this.World.Realm;
        this.World.Realm = RealmKind.Classic;
        try
        {
            var classicEffective = await CastleSiegeSkillSwitch.SetAllowOnOrdinaryMapsAsync(this.World, true).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(classicEffective, Is.False);
                Assert.That(CastleSiegeSkillSwitch.CanUseSkill(this.Player, siegeSkill), Is.False);
                Assert.That(notifications.Last(), Is.EqualTo((this.Player.Name, false)));
            });
        }
        finally
        {
            this.World.Realm = classicRealm;
            CastleSiegeSkillSwitch.SetNotifier(this.World, null);
        }
    }
}
