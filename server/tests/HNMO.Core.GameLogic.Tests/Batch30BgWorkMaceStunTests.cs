// <copyright file="Batch30BgWorkMaceStunTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Regression tests for Batch #30: BackgroundWork execution-context isolation and Mace Mastery vs skill-hit stun separation.</summary>
[TestFixture]
internal sealed class Batch30BgWorkMaceStunTests : ActionTestBase
{
    /// <summary>BackgroundWork.StartAsync does not inherit caller AsyncLocal values, including before the first await.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BackgroundWorkStartAsyncIsolatesExecutionContextBeforeFirstAwaitAsync()
    {
        var ambient = new AsyncLocal<string?>();
        ambient.Value = "caller-context";
        string? observedSync = "unset";
        string? observedAfterAwait = "unset";

        var bgType = typeof(Player).Assembly.GetType("HNMO.GameLogic.BackgroundWork");
        var startAsync = bgType?.GetMethod("StartAsync", BindingFlags.Public | BindingFlags.Static);
        Assert.That(startAsync, Is.Not.Null);

        Func<Task> work = async () =>
        {
            observedSync = ambient.Value;
            await Task.Yield();
            observedAfterAwait = ambient.Value;
        };
        var task = (Task)startAsync!.Invoke(null, [work])!;
        await task.ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(observedSync, Is.Null);
            Assert.That(observedAfterAwait, Is.Null);
            Assert.That(ambient.Value, Is.EqualTo("caller-context"));
        });
    }

    /// <summary>SkillEffects applies MaceMasteryStunChance on both skill and normal hits when a mace is equipped, leaving MasteryStunChance solely for explicit skills.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SkillEffectsKeepsMaceStunAndMasteryStunStrictlySeparateAsync()
    {
        this.World.HasStoredStates = false;
        this.World.Random = new AlwaysLowRandom();
        var (attacker, _) = await this.EnterAsync("Attacker30").ConfigureAwait(false);
        var (noMaceAttacker, _) = await this.EnterAsync("NoMace30").ConfigureAwait(false);
        var (targetA, _) = await this.EnterAsync("Target30A").ConfigureAwait(false);
        var (targetB, _) = await this.EnterAsync("Target30B").ConfigureAwait(false);
        var (targetC, _) = await this.EnterAsync("Target30C").ConfigureAwait(false);
        await using var da = attacker.ConfigureAwait(false);
        await using var dn = noMaceAttacker.ConfigureAwait(false);
        await using var dtA = targetA.ConfigureAwait(false);
        await using var dtB = targetB.ConfigureAwait(false);
        await using var dtC = targetC.ConfigureAwait(false);

        var effects = new SkillEffects(attacker.Attributes!, this.World.Clock, new AlwaysLowRandom());
        var noMaceEffects = new SkillEffects(noMaceAttacker.Attributes!, this.World.Clock, new AlwaysLowRandom());
        var hit = new HitInfo(50, 0, default);
        var plainSkill = new AttackSkill(DamageType.Physical, 10);

        // 1. Skill hit with IsMaceEquipped + MaceMasteryStunChance DOES stun.
        attacker.Attributes!.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.IsMaceEquipped);
        attacker.Attributes.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.MaceMasteryStunChance);
        await effects.ApplyAsync(plainSkill, attacker, targetA, hit).ConfigureAwait(false);
        Assert.That(targetA.HasEffect(MasterSkillProcs.StunEffectNumber), Is.True);

        // 2. Normal mace hit DOES stun with MaceMasteryStunChance.
        attacker.Attributes.AddElement(new SimpleElement(1000f, AggregateType.AddRaw), Stats.AttackRatePvp);
        attacker.Attributes.AddElement(new SimpleElement(100f, AggregateType.AddRaw), Stats.MinimumPhysBaseDmg);
        attacker.Attributes.AddElement(new SimpleElement(100f, AggregateType.AddRaw), Stats.MaximumPhysBaseDmg);
        attacker.Attributes.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.AttackDamageIncrease);
        targetB.Attributes!.AddElement(new SimpleElement(10000f, AggregateType.AddRaw), Stats.MaximumHealth);
        targetB.Attributes[Stats.CurrentHealth] = 10000f;
        targetB.Attributes.AddElement(new SimpleElement(0.5f, AggregateType.AddRaw), Stats.DamageReceiveDecrement);
        var normalHit = await attacker.AttackAsync(targetB, null).ConfigureAwait(false);
        Assert.That(normalHit?.Hit.TotalDamage, Is.GreaterThan(0));
        Assert.That(targetB.HasEffect(MasterSkillProcs.StunEffectNumber), Is.True);

        // 3. MasteryStunChance alone (no mace stun) does NOT stun via generic TryApplyAttributeProcsAsync on a plain skill hit.
        noMaceAttacker.Attributes!.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.MasteryStunChance);
        await noMaceEffects.ApplyAsync(plainSkill, noMaceAttacker, targetC, hit).ConfigureAwait(false);
        Assert.That(targetC.HasEffect(MasterSkillProcs.StunEffectNumber), Is.False);
    }

    private sealed class AlwaysLowRandom : RandomSourceBase
    {
        public override int NextInt(int min, int max) => min;

        public override double NextDouble() => 0.0;
    }
}
