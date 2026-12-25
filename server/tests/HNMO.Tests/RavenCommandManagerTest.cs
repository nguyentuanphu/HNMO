// <copyright file="RavenCommandManagerTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.Pet;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.Pet;
using Moq;

/// <summary>
/// Tests for <see cref="RavenCommandManager"/>.
/// </summary>
[TestFixture]
public class RavenCommandManagerTest
{
    /// <summary>A dark raven at 0 durability stays idle instead of starting the requested attack behaviour.</summary>
    [Test]
    public async Task ZeroDurabilityForcesIdleBehaviourAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var pet = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Number = 5, Group = 13, Name = "Dark Raven" },
            Durability = 0,
        };

        using var manager = new RavenCommandManager(player, pet);
        await manager.SetBehaviourAsync(PetBehaviour.AttackRandom, null).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IPetBehaviourChangedViewPlugIn>()!)
            .Verify(v => v.PetBehaviourChangedAsync(pet, PetBehaviour.Idle, null), Times.Once);
    }

    /// <summary>A dark raven which lost its last durability during a fight doesn't attack anymore.</summary>
    /// <param name="durability">The durability of the raven.</param>
    /// <param name="expectedAttack">A value indicating whether the raven may attack.</param>
    [TestCase(0, false)]
    [TestCase(1, true)]
    public async Task RavenOnlyAttacksWithDurabilityAsync(double durability, bool expectedAttack)
    {
        var owner = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        using var manager = new RavenCommandManager(owner, CreateRaven(durability));
        var target = CreateTarget(owner, () => true);

        await InvokeAsync(manager, "AttackAsync", target.Object).ConfigureAwait(false);

        // A range attack goes on in the background, so the first hit may come a bit later.
        Assert.That(() => target.Invocations.Any(i => i.Method.Name == nameof(IAttackable.AttackByAsync)), Is.EqualTo(expectedAttack).After(expectedAttack ? 2000 : 200, 10));
    }

    /// <summary>The three hits of a range attack stop at a target which died: they would only wear down the raven.</summary>
    [Test]
    public async Task RangeAttackDoesntHitADeadTargetAsync()
    {
        var owner = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        using var manager = new RavenCommandManager(owner, CreateRaven(1));
        var isAlive = true;
        var target = CreateTarget(owner, () => isAlive);
        target.Setup(t => t.AttackByAsync(It.IsAny<IAttacker>(), null, false, 1.0, null))
            .Callback(() => isAlive = false)
            .Returns(ValueTask.FromResult<HitInfo?>(null));

        await InvokeAsync(manager, "RangeAttackAsync", target.Object).ConfigureAwait(false);

        target.Verify(t => t.AttackByAsync(It.IsAny<IAttacker>(), null, false, 1.0, null), Times.Once);
    }

    private static HNMO.Persistence.BasicModel.Item CreateRaven(double durability) => new()
    {
        Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Number = 5, Group = 13, Name = "Dark Raven" },
        Durability = durability,
    };

    private static Mock<IAttackable> CreateTarget(Player owner, Func<bool> isAlive)
    {
        var target = new Mock<IAttackable>();
        target.Setup(t => t.IsAlive).Returns(isAlive);
        target.Setup(t => t.CurrentMap).Returns(owner.CurrentMap);
        return target;
    }

    private static async ValueTask InvokeAsync(RavenCommandManager manager, string methodName, IAttackable target)
    {
        var method = typeof(RavenCommandManager).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!;
        await ((ValueTask)method.Invoke(manager, [target, CancellationToken.None])!).ConfigureAwait(false);
    }
}
