// <copyright file="SocketCraftingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Crafting;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for seed spheres and sockets.</summary>
[TestFixture]
internal sealed class SocketCraftingTests : CraftingTestBase
{
    private const int Fire = 0;
    private const int Water = 1;
    private const int Ice = 2;
    private const int Wind = 3;
    private const int Lightning = 4;
    private const int Earth = 5;

    private readonly List<Model.IncreasableItemOption> _bonuses = [CreateBonus(5), CreateBonus(2)];

    /// <summary>CRAFT-SEEDSPHERE-001: the seed and the sphere decide the number, and the seed the level.</summary>
    /// <param name="seed">The number of the seed.</param>
    /// <param name="sphere">The number of the sphere.</param>
    /// <param name="number">The number of the seed sphere; <c>null</c> if there is none.</param>
    [TestCase(62, 73, 120)]
    [TestCase(60, 70, 100)]
    [TestCase(65, 74, 129)]
    [TestCase(62, 72, null)]
    [TestCase(66, 70, null)]
    [TestCase(60, 75, null)]
    public async Task SeedSphereAsync(short seed, short sphere, short? number)
    {
        this.Use<SeedSphereCrafting>();
        this.Settings.SuccessPercent = 85;
        var (seedKind, sphereKind) = (this.Kind(12, seed), this.Kind(12, sphere));
        this.Require(sphereKind, x => x.Reference = SeedSphereCrafting.SphereReference);
        this.Require(seedKind, x => (x.Reference, x.MaximumItemLevel) = (SeedSphereCrafting.SeedReference, 9));
        foreach (var known in new short[] { 100, 105, 120, 129 })
        {
            this.Known(12, known);
        }

        await this.OpenAsync(85).ConfigureAwait(false);
        await this.PutAsync(0, sphereKind).ConfigureAwait(false);
        await this.PutAsync(1, seedKind, 3).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(number is null ? new[] { "mix IncorrectMixItems" } : ["money 500", "mix Success 0 +3", "money 500"]));
        if (number is not null)
        {
            Assert.That((this.Left.Single().Definition!.Group, this.Left.Single().Definition!.Number), Is.EqualTo(((byte)12, number.Value)));
        }
    }

    /// <summary>CRAFT-MOUNT-SEED-001 and the other orders: three in the right order can give a bonus.</summary>
    /// <param name="group">The group of the item: 0 for a weapon, 6 and 8 for armor.</param>
    /// <param name="first">The element in the first socket.</param>
    /// <param name="second">The element in the second socket.</param>
    /// <param name="third">The element for the third socket.</param>
    /// <param name="draw">The draw; <c>null</c> if there is none.</param>
    /// <param name="bonus">The number of the bonus; 0 for none.</param>
    [TestCase(0, Fire, Lightning, Ice, 30, 2)]
    [TestCase(0, Fire, Lightning, Ice, 31, 0)]
    [TestCase(0, Lightning, Ice, Fire, 30, 5)]
    [TestCase(0, Fire, Ice, Lightning, null, 0)]
    [TestCase(0, Water, Earth, Wind, null, 0)]
    [TestCase(8, Water, Earth, Wind, 30, 2)]
    [TestCase(6, Earth, Wind, Water, 30, 5)]
    [TestCase(8, Fire, Lightning, Ice, null, 0)]
    public async Task MountAsync(byte group, int first, int second, int third, int? draw, int bonus)
    {
        var item = await this.PrepareMountAsync(group, draw is null ? [] : [draw.Value], (0, first), (1, second)).ConfigureAwait(false);
        await this.PutAsync(1, this.Kind(12, (short)(100 + (6 * 2) + third)), 1).ConfigureAwait(false);
        Assert.That(await this.MixAsync(socket: 2).ConfigureAwait(false), Is.EqualTo(new[] { "money 0", "mix Success 0 +0", "money 0" }));
        var mounted = item.ItemOptions.Single(x => x.Index == 2);
        Assert.That((mounted.Level, mounted.ItemOption!.SubOptionType, mounted.ItemOption.Number), Is.EqualTo((3, third, 1)));
        Assert.That(item.ItemOptions.SingleOrDefault(x => x.ItemOption!.OptionType!.Id == ItemOptionTypes.SocketBonusOption.Id)?.ItemOption!.Number ?? 0, Is.EqualTo(bonus));
        Assert.That((this.Left.Single(), item.ItemOptions.Count, this.Random.Draws.Count), Is.EqualTo((item, bonus > 0 ? 4 : 3, draw is null ? 0 : 1)));
    }

    /// <summary>A new bonus takes the place of the old one.</summary>
    [Test]
    public async Task NewBonusAsync()
    {
        var item = await this.PrepareMountAsync(0, [30], (0, Fire), (1, Lightning)).ConfigureAwait(false);
        item.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = this._bonuses[0] });
        await this.PutAsync(1, this.Kind(12, 100 + (6 * 2) + Ice), 1).ConfigureAwait(false);
        await this.MixAsync(socket: 2).ConfigureAwait(false);
        Assert.That(item.ItemOptions.Select(x => x.ItemOption).Where(x => x!.OptionType!.Id == ItemOptionTypes.SocketBonusOption.Id).Select(x => x!.Number), Is.EqualTo(new[] { 2 }));
    }

    /// <summary>A socket must exist and be empty, and the item must be able to have the option. Otherwise nothing is paid.</summary>
    /// <param name="socket">The socket.</param>
    /// <param name="number">The number of the seed sphere.</param>
    /// <param name="level">The level of the seed sphere.</param>
    [TestCase(0, 100, 1)]
    [TestCase(3, 100, 1)]
    [TestCase(255, 100, 1)]
    [TestCase(1, 100, 7)]
    [TestCase(1, 130, 1)]
    [TestCase(1, 99, 1)]
    public async Task CannotMountAsync(byte socket, short number, byte level)
    {
        var item = await this.PrepareMountAsync(0, [], (0, Fire)).ConfigureAwait(false);
        await this.PutAsync(1, this.Kind(12, number), level).ConfigureAwait(false);
        Assert.That(await this.MixAsync(socket: socket).ConfigureAwait(false), Is.EqualTo(new[] { "mix IncorrectMixItems" }));
        Assert.That((this.Left.Count, item.ItemOptions.Count, this.Player.Money), Is.EqualTo((2, 1, 1_000_000)));
    }

    /// <summary>An item without sockets doesn't fit the recipe.</summary>
    [Test]
    public async Task WithoutSocketsAsync()
    {
        var item = await this.PrepareMountAsync(0, []).ConfigureAwait(false);
        item.SocketCount = 0;
        await this.PutAsync(1, this.Kind(12, 100), 1).ConfigureAwait(false);
        Assert.That(await this.PreviewAsync().ConfigureAwait(false), Is.EqualTo("preview - 0% 0"));
    }

    /// <summary>The seed sphere is destroyed. The bonus stays only if the first three sockets still have their order.</summary>
    /// <param name="socket">The socket.</param>
    /// <param name="hasBonus">Whether the bonus stays.</param>
    [TestCase(1, false)]
    [TestCase(3, true)]
    public async Task RemoveAsync(byte socket, bool hasBonus)
    {
        var item = await this.PrepareRemoveAsync(4, (0, Fire), (1, Lightning), (2, Ice), (3, Fire)).ConfigureAwait(false);
        item.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = this._bonuses[0] });
        this.Money = 1_000_000;
        Assert.That(await this.MixAsync(socket: socket).ConfigureAwait(false), Is.EqualTo(new[] { "money 0", "mix Success 0 +0", "money 0" }));
        Assert.That(item.ItemOptions.Where(x => x.ItemOption!.OptionType!.Id == ItemOptionTypes.SocketOption.Id).Select(x => x.Index), Is.EqualTo(Enumerable.Range(0, 4).Where(x => x != socket)));
        Assert.That((item.ItemOptions.Any(x => x.ItemOption == this._bonuses[0]), item.SocketCount), Is.EqualTo((hasBonus, 4)));
    }

    /// <summary>SOCKET-VALIDATE-MIX-001: an empty or unknown socket costs nothing.</summary>
    /// <param name="socket">The socket.</param>
    [TestCase(1)]
    [TestCase(3)]
    [TestCase(255)]
    public async Task NothingToRemoveAsync(byte socket)
    {
        await this.PrepareRemoveAsync(3, (0, Fire)).ConfigureAwait(false);
        this.Money = 5_000_000;
        Assert.That(await this.MixAsync(socket: socket).ConfigureAwait(false), Is.EqualTo(new[] { "mix IncorrectMixItems" }));
        Assert.That(this.Player.Money, Is.EqualTo(5_000_000));
    }

    private static Model.IncreasableItemOption CreateBonus(int number)
    {
        var result = ModelBuilder.Option(ItemOptionTypes.SocketBonusOption);
        result.Number = number;
        return result;
    }

    private async Task<Model.Item> PrepareMountAsync(byte group, double[] script, params (int Socket, int Element)[] elements)
    {
        this.Use<MountSeedSphereCrafting>();
        this.Settings.Money = 1_000_000;
        this.Require(null, x => (x.Reference, x.SuccessResult) = (MountSeedSphereCrafting.SocketItemReference, MixResult.StaysAsIs));
        this.Require(null, x => (x.Reference, x.MaximumItemLevel) = (MountSeedSphereCrafting.SeedSphereReference, 9));
        await this.OpenAsync(script).ConfigureAwait(false);
        this.Money = 1_000_000;
        return await this.PutSocketItemAsync(group, 3, elements).ConfigureAwait(false);
    }

    private async Task<Model.Item> PrepareRemoveAsync(int sockets, params (int Socket, int Element)[] elements)
    {
        this.Use<RemoveSeedSphereCrafting>();
        this.Settings.Money = 1_000_000;
        this.Require(null, x => (x.Reference, x.SuccessResult) = (RemoveSeedSphereCrafting.SocketItemReference, MixResult.StaysAsIs));
        return await this.PutSocketItemAsync(0, sockets, elements).ConfigureAwait(false);
    }

    private async Task<Model.Item> PutSocketItemAsync(byte group, int sockets, params (int Socket, int Element)[] elements)
    {
        var kind = this.Kind(group, 26, group switch { 0 => 0, 6 => 1, _ => 3 });
        var options = Enumerable.Range(0, 12).Select(x =>
        {
            var option = ModelBuilder.Option(ItemOptionTypes.SocketOption);
            (option.SubOptionType, option.Number) = (x / 2, x % 2);
            return option;
        }).ToArray();
        kind.PossibleItemOptions.Add(ModelBuilder.Options(options));
        kind.PossibleItemOptions.Add(ModelBuilder.Options([.. this._bonuses]));
        var item = await this.PutAsync(0, kind).ConfigureAwait(false);
        item.SocketCount = sockets;
        foreach (var (socket, element) in elements)
        {
            item.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = options[2 * element], Index = socket, Level = 1 });
        }

        return item;
    }
}
