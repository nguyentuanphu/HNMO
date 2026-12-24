// <copyright file="PlayerStatePlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests that self-defense, shield and safe places depend on their plug-ins, and for the points about players.</summary>
[TestFixture]
internal sealed class PlayerStatePlugInTests : GameContextTestBase
{
    /// <summary>The self-defense lasts as long as the settings say, and doesn't exist without its plug-in.</summary>
    /// <param name="seconds">The time of the settings; <c>null</c> without a plug-in.</param>
    /// <returns>The task.</returns>
    [TestCase(null)]
    [TestCase(20)]
    [TestCase(90)]
    public async Task SelfDefenseAsync(int? seconds)
    {
        if (seconds is { } time)
        {
            var plugIn = this.World.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<SelfDefensePlugIn>().Single();
            Assert.That(((SelfDefensePlugInConfiguration)plugIn.CreateDefaultConfig()).SelfDefenseTimeOut, Is.EqualTo(TimeSpan.FromMinutes(1)));
            plugIn.Configuration = new() { SelfDefenseTimeOut = TimeSpan.FromSeconds(time) };
        }
        else
        {
            this.World.PlugInManager.DeactivatePlugIn<SelfDefensePlugIn>();
        }

        var (attacker, victim) = (await this.EnterAsync().ConfigureAwait(false), await this.EnterAsync("Victim").ConfigureAwait(false));
        await victim.TakeHitAsync(new HitResult(new HitInfo(1, 0, 0)), attacker).ConfigureAwait(false);
        Assert.That(this.Game.SelfDefense.IsActive(attacker, victim), Is.EqualTo(seconds is not null));
        this.World.Clock.Advance((seconds * 1000 ?? 1) - 1);
        Assert.That(this.Game.SelfDefense.IsActive(attacker, victim), Is.EqualTo(seconds is not null));
        this.World.Clock.Advance(1);
        Assert.That(this.Game.SelfDefense.IsActive(attacker, victim), Is.False);
    }

    /// <summary>Where a plug-in allows it, a kill has no penalty, and the victim gets no right of self-defense.</summary>
    /// <param name="isExempted">The answer of the plug-in.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ExemptionAsync(bool isExempted)
    {
        var plugIn = new Exemption { IsExempted = isExempted };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerKillPenaltyExemptionPlugIn>(plugIn);
        var (attacker, victim) = (await this.EnterAsync().ConfigureAwait(false), await this.EnterAsync("Victim").ConfigureAwait(false));
        await victim.TakeHitAsync(new HitResult(new HitInfo(1, 0, 0)), attacker).ConfigureAwait(false);
        Assert.That(this.Game.SelfDefense.IsActive(attacker, victim), Is.EqualTo(!isExempted));
        Assert.That(plugIn.Last, Is.EqualTo((attacker, victim)));
        await victim.TakeHitAsync(new HitResult(new HitInfo(5000, 0, 0)), attacker).ConfigureAwait(false);
        Assert.That(() => attacker.SelectedCharacter!.PlayerKillCount, Is.EqualTo(isExempted ? 0 : 1).After(1000, isExempted ? 1000 : 5));
    }

    /// <summary>The time without a disturbance of the shield only runs with its plug-in.</summary>
    /// <param name="isActive">Whether the plug-in is active.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ShieldAsync(bool isActive)
    {
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(60, Tests.Bridge.ModelBuilder.Stored(Stats.MaximumShield)) { Id = Guid.NewGuid() });
        if (!isActive)
        {
            this.World.PlugInManager.DeactivatePlugIn<ShieldRecoveryHiatusPlugIn>();
        }

        var player = await this.EnterAsync().ConfigureAwait(false);
        this.World.Clock.Advance(3000);
        await this.World.PlugInManager.GetPlugInPoint<IPeriodicTaskPlugIn>()!.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(player.Attributes![Stats.ShieldRecoveryHiatus], isActive ? Is.GreaterThanOrEqualTo(3) : Is.Zero);
    }

    /// <summary>A safe place only counts for the recovery with its plug-in; plug-ins hear of each move.</summary>
    /// <param name="isActive">Whether the plug-in is active.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SafezoneAsync(bool isActive)
    {
        if (!isActive)
        {
            this.World.PlugInManager.DeactivatePlugIn<UpdateIsInSafezoneAfterPlayerMoved>();
        }

        var plugIn = new Moves();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackableMovedPlugIn>(plugIn);
        var terrain = new byte[3 + (256 * 256)];
        terrain[3 + (100 * 256) + 100] = 1;
        ((Model.GameMapDefinition)this.World.FirstMap.Definition).TerrainData = terrain;
        var player = await this.EnterAsync().ConfigureAwait(false);
        Assert.That((player.IsInSafezone, player.Attributes![Stats.IsInSafezone]), Is.EqualTo((true, isActive ? 1f : 0f)));
        Assert.That(plugIn.Moved, Is.Not.Empty.And.All.SameAs(player));
    }

    /// <summary>A plug-in can prevent a change of the state; one which fails doesn't prevent it.</summary>
    /// <param name="isCancelled">Whether the plug-in cancels the change; otherwise it fails.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task StateChangingAsync(bool isCancelled)
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangingPlugIn>(new StateGuard { IsCancelled = isCancelled });
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false), Is.EqualTo(!isCancelled));
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(isCancelled ? PlayerState.EnteredWorld : PlayerState.NpcDialogOpened));
    }

    [Guid("0B0E2A52-5F9A-4E0B-9C07-8F52A2C1D901")]
    private sealed class Exemption : IPlayerKillPenaltyExemptionPlugIn
    {
        public bool IsExempted { get; init; }

        public (Player Killer, Player Victim) Last { get; private set; }

        public void CheckExemption(PlayerKillPenaltyExemptionArgs args) => (this.Last, args.IsExempted) = ((args.Killer, args.Victim), this.IsExempted);
    }

    [Guid("0B0E2A52-5F9A-4E0B-9C07-8F52A2C1D902")]
    private sealed class Moves : IAttackableMovedPlugIn
    {
        public List<IAttackable> Moved { get; } = [];

        public ValueTask AttackableMovedAsync(IAttackable attackable)
        {
            this.Moved.Add(attackable);
            return default;
        }
    }

    [Guid("0B0E2A52-5F9A-4E0B-9C07-8F52A2C1D903")]
    private sealed class StateGuard : IPlayerStateChangingPlugIn
    {
        public bool IsCancelled { get; init; }

        public void PlayerStateChanging(Player player, StateChangingEventArgs args)
            => args.Cancel = this.IsCancelled ? true : throw new InvalidOperationException("The plug-in fails.");
    }
}
