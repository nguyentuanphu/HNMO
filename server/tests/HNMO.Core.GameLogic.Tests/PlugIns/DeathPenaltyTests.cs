// <copyright file="DeathPenaltyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.Skills;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the experience and the money which a death costs.</summary>
[TestFixture]
internal sealed class DeathPenaltyTests : SkillUseTestBase
{
    /// <summary>The default percentages.</summary>
    /// <param name="isMaster">Whether it's a master level.</param>
    /// <param name="level">The level.</param>
    /// <param name="percentages">The percentages of heroes and normal characters, and of the three stages of outlaws.</param>
    [TestCase(false, 10, 0, 0, 0, 0)]
    [TestCase(false, 11, 3, 5, 10, 20)]
    [TestCase(false, 150, 3, 5, 10, 20)]
    [TestCase(false, 151, 2, 5, 10, 20)]
    [TestCase(false, 220, 2, 5, 10, 20)]
    [TestCase(false, 221, 1, 5, 10, 20)]
    [TestCase(true, 0, 1, 5, 10, 20)]
    [TestCase(true, 200, 1, 5, 10, 20)]
    public void DefaultExperience(bool isMaster, int level, params int[] percentages)
    {
        var configuration = (PlayerLosesExperienceAfterDeathPlugInConfiguration)new PlayerLosesExperienceAfterDeathPlugIn().CreateDefaultConfig();
        Assert.That(
            Enum.GetValues<HeroState>().Select(x => configuration.GetPercentage(isMaster, level, x)),
            Is.EqualTo(new[] { percentages[0], percentages[0], percentages[0], percentages[0], percentages[1], percentages[2], percentages[3] }));
    }

    /// <summary>A hero can have its own percentage.</summary>
    [Test]
    public void HeroExperience()
    {
        var configuration = PlayerLosesExperienceAfterDeathPlugInConfiguration.CreateDefault();
        configuration.LossesPerLevel.First().Losses.Add(new() { State = HeroState.Hero, ExperienceLossPercentage = 0.5 });
        Assert.That((configuration.GetPercentage(false, 11, HeroState.Hero), configuration.GetPercentage(false, 11, HeroState.New)), Is.EqualTo((0.5, 3d)));
    }

    /// <summary>The default percentages of the money which the character carries. The vault is safe.</summary>
    /// <param name="isMaster">Whether it's a master class.</param>
    /// <param name="level">The level.</param>
    /// <param name="percentage">The percentage, if any.</param>
    [TestCase(false, 9, null)]
    [TestCase(false, 10, 1)]
    [TestCase(false, 149, 1)]
    [TestCase(false, 150, 2)]
    [TestCase(false, 219, 2)]
    [TestCase(false, 220, 3)]
    [TestCase(true, 0, 4)]
    public void DefaultMoney(bool isMaster, int level, int? percentage)
    {
        var configuration = (PlayerLosesMoneyAfterDeathPlugInConfiguration)new PlayerLosesMoneyAfterDeathPlugIn().CreateDefaultConfig();
        var loss = configuration.GetLoss(isMaster, level);
        Assert.That((loss?.InventoryMoneyLossPercentage, loss?.VaultMoneyLossPercentage), Is.EqualTo(((double?)percentage, percentage is null ? null : (double?)0)));
    }

    /// <summary>Only a monster takes something, and only without a protection. The client is told the new money.</summary>
    /// <param name="isMonster">Whether a monster kills the player; otherwise another player does.</param>
    /// <param name="protection">The protection.</param>
    /// <param name="isLost">Whether something is lost.</param>
    /// <returns>The task.</returns>
    [TestCase(true, 0f, true)]
    [TestCase(true, 1f, false)]
    [TestCase(false, 0f, false)]
    public async Task DieAsync(bool isMonster, float protection, bool isLost)
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackableGotKilledPlugIn>(new PlayerLosesExperienceAfterDeathPlugIn());
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackableGotKilledPlugIn>(new PlayerLosesMoneyAfterDeathPlugIn());
        var character = this.Player.SelectedCharacter!;
        this.SetLevel(151);
        character.Experience = this.World.Leveling.GetExperienceOfNextLevel(150) + 1_000_000;
        var expected = character.Experience - (isLost ? (this.World.Leveling.GetExperienceOfNextLevel(151) - this.World.Leveling.GetExperienceOfNextLevel(150)) * 2 / 100 : 0);
        this.Player.TryAddMoney(950);
        this.Player.Attributes!.AddElement(new SimpleElement(protection, AggregateType.AddRaw), Stats.DeathPenaltyProtection);
        ICombatant killer = isMonster ? await this.SpawnAsync(101, 100).ConfigureAwait(false) : (await this.EnterAsync("B", 101, 100).ConfigureAwait(false)).Player;
        this.Views.TakeLog();
        await this.Player.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), killer).ConfigureAwait(false);
        await this.UntilDeadAsync().ConfigureAwait(false);
        Assert.That((character.Experience, this.Player.Money), Is.EqualTo((expected, isLost ? 931 : 950)));
    }

    /// <summary>The vault can lose something too, and too much is never taken.</summary>
    /// <param name="percentage">The percentage of the vault.</param>
    /// <param name="left">What is left of 999.</param>
    /// <param name="isOpen">Whether the player has the vault open, and so is told the new money.</param>
    /// <returns>The task.</returns>
    [TestCase(10, 900, false)]
    [TestCase(10, 900, true)]
    [TestCase(150, 0, true)]
    [TestCase(-10, 999, true)]
    public async Task VaultAsync(double percentage, int left, bool isOpen)
    {
        var plugIn = new PlayerLosesMoneyAfterDeathPlugIn
        {
            Configuration = new() { LossesPerLevel = [new() { MinimumLevel = 1, InventoryMoneyLossPercentage = percentage, VaultMoneyLossPercentage = percentage }] },
        };
        this.Player.Account!.Vault = new Model.ItemStorage { Id = Guid.NewGuid(), Money = 999 };
        if (isOpen)
        {
            this.Player.OpenVault();
        }

        this.Player.TryAddMoney(999);
        await plugIn.AttackableGotKilledAsync(this.Player, await this.SpawnAsync(101, 100).ConfigureAwait(false)).ConfigureAwait(false);
        Assert.That((this.Player.Money, this.Player.Account.Vault.Money), Is.EqualTo((left, left)));
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Count(x => x.Contains("vault", StringComparison.OrdinalIgnoreCase)), Is.EqualTo(isOpen && percentage > 0 ? 1 : 0));
    }

    private void SetLevel(int level) => this.Player.Attributes!.AddElement(new SimpleElement(level - this.Player.Attributes[Stats.Level], AggregateType.AddRaw), Stats.Level);

    private async Task UntilDeadAsync()
    {
        Assert.That(() => this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead).After(2000, 5));
        await Task.Delay(50).ConfigureAwait(false);
    }
}
