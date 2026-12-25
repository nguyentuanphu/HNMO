// <copyright file="TestTarget.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.NPC;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Map;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Somebody whom monsters can attack, and who writes down what happens.</summary>
internal sealed class TestTarget : ObservableObject, IBucketMapObserver, IAttackable, IAttacker, ISupportIdUpdate, IOutlaw,
    ICustomPlugInContainer<IViewPlugIn>, IObjectMovedPlugIn, IShowAnimationPlugIn, IShowSkillAnimationPlugIn
{
    private readonly TestCombatant _combatant;

    public TestTarget(byte x, byte y, CombatantKind kind = CombatantKind.Player)
    {
        this._combatant = new(kind);
        this.Position = new Point(x, y);
        this.MagicEffectList = new(this, new AttributeSystem([], [], []), new ManualClock(), new TestLogger());
    }

    public ConcurrentQueue<string> Log { get; } = [];

    public ConcurrentQueue<(HitResult Hit, ICombatant Attacker)> Hits { get; } = [];

    public ushort Id { get; set; }

    public GameMap? CurrentMap { get; set; }

    public Point Position { get; set; }

    public int InfoRange => 12;

    public IList<Bucket<ILocateable>> ObservingBuckets { get; } = [];

    public ICustomPlugInContainer<IViewPlugIn> ViewPlugIns => this;

    public MagicEffectsList MagicEffectList { get; }

    public bool IsTeleporting { get; set; }

    public bool IsInvisible { get; set; }

    public bool IsAlive { get; set; } = true;

    public bool IsInSafezone { get; set; }

    public bool IsOutlaw { get; set; }

    /// <summary>Gets or sets what happens at a hit.</summary>
    public Func<ValueTask>? OnHit { get; set; }

    public DeathInformation? LastDeath => null;

    public CombatantKind Kind => this._combatant.Kind;

    public ICombatAttributes Attributes => this._combatant.Attributes;

    public ICombatant? Owner { get; init; }

    public bool HasEffect(short number) => false;

    public void Heal(uint amount)
    {
    }

    public ValueTask TakeHitAsync(HitResult hit, ICombatant attacker)
    {
        this.Hits.Enqueue((hit, attacker));
        return this.OnHit?.Invoke() ?? default;
    }

    public T? GetPlugIn<T>()
        where T : class, IViewPlugIn => this as T;

    public ValueTask ObjectMovedAsync(ILocateable movedObject, MoveType moveType) => this.Write($"{moveType} {movedObject.Position.X}/{movedObject.Position.Y}");

    public ValueTask ShowAnimationAsync(IIdentifiable animatingObj, byte animation, IIdentifiable? targetObj, Direction direction) => this.Write($"animation {animation}");

    public ValueTask ShowMonsterAttackAnimationAsync(IIdentifiable animatingObj, IIdentifiable? targetObj, Direction direction)
        => this.Write($"attack {(targetObj == this ? "me" : "other")} {direction}");

    public ValueTask ShowSkillAnimationAsync(IAttacker attacker, IAttackable? target, Skill skill, bool effectApplied)
        => this.ShowSkillAnimationAsync(attacker, target, skill.Number, effectApplied);

    public ValueTask ShowSkillAnimationAsync(IAttacker attacker, IAttackable? target, short skillNumber, bool effectApplied)
        => this.Write($"skill {skillNumber} {(target is null ? "nobody" : target == this ? "me" : "other")}");

    public ValueTask ShowComboAnimationAsync(IAttacker attacker, IAttackable? target) => this.Write("combo");

    public ValueTask ShowNovaStartAsync(IAttacker attacker) => this.Write("nova");

    private ValueTask Write(string line)
    {
        this.Log.Enqueue(line);
        return default;
    }
}
