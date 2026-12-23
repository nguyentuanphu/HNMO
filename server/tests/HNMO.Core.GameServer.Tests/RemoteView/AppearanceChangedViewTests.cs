// <copyright file="AppearanceChangedViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.RemoteView;

/// <summary>Tests what the client gets to know when others put something on or take it off.</summary>
[TestFixture]
internal class AppearanceChangedViewTests : ItemViewTestBase
{
    /// <summary>The slot and how it glows are always there, also when the item was taken off and is in another slot.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="level">The level of the item.</param>
    /// <param name="glow">How it glows.</param>
    /// <param name="length">The length of the item.</param>
    [TestCase("6.3", 0, 0, 12)]
    [TestCase("6.3", 2, 0, 12)]
    [TestCase("6.3", 3, 1, 12)]
    [TestCase("6.3", 15, 7, 12)]
    [TestCase("0.97", 11, 5, 4)]
    [TestCase("0.75", 9, 4, 3)]
    public async Task ItemAsync(string version, int level, int glow, int length)
    {
        var other = await this.OtherAsync().ConfigureAwait(false);
        this.Player.ClientVersion = Version(version);
        var sword = this.Sword(40);
        sword.Level = (byte)level;
        var start = $"C1 {length + 5:X2} 25 {other.Id >> 8:X2} {other.Id & 0xFF:X2} ";
        var second = $"{(5 << 4) | glow:X2}";
        var serializer = this.Player.ViewPlugIns.GetPlugIn<IItemSerializer>()!;
        var bytes = new byte[serializer.NeededSpace];
        bytes = bytes[..serializer.SerializeItem(bytes, sword)];
        bytes[1] = Hex(second)[0];
        Assert.That(bytes, Has.Length.EqualTo(length));
        Assert.That(await this.ShowOneAsync<IAppearanceChangedPlugIn>(x => x.AppearanceChangedAsync(other, sword, 5, true)).ConfigureAwait(false), Is.EqualTo(Hex(start + Convert.ToHexString(bytes))));
        var off = await this.ShowOneAsync<IAppearanceChangedPlugIn>(x => x.AppearanceChangedAsync(other, sword, 5, false)).ConfigureAwait(false);
        Assert.That(off, Is.EqualTo(Hex(start + "FF" + second + string.Concat(Enumerable.Repeat("FF", length - 2)))));
    }

    /// <summary>Extended clients get the parts of the item, and only the group changes when it's taken off.</summary>
    [Test]
    public async Task ExtendedAsync()
    {
        var other = await this.OtherAsync().ConfigureAwait(false);
        var id = $"{other.Id & 0xFF:X2} {other.Id >> 8:X2}";
        foreach (var version in new[] { "106.3", "106.3 VI" })
        {
            this.Player.ClientVersion = Version(version);
            var item = this.Items.Item(13, 0x0125, 11);
            item.ItemSlot = 40;
            Assert.That(await ShowAsync(true).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0E 25 00 {id} 08 0D 25 01 0B 00 00 00")));
            TestItems.AddBits(item, ItemOptionTypes.Excellent, 0b100001);
            TestItems.AddBits(item, ItemOptionTypes.Wing, 0b000010);
            TestItems.Add(item, ItemOptionTypes.GoldFenrir);
            TestItems.AddAncient(item, 2);
            Assert.That(await ShowAsync(true).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0E 25 00 {id} 08 0D 25 01 0B 27 02 00")));
            Assert.That(await ShowAsync(false).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0E 25 00 {id} 08 FF 25 01 0B 27 02 00")));

            Task<byte[]> ShowAsync(bool isEquipped) => this.ShowOneAsync<IAppearanceChangedPlugIn>(x => x.AppearanceChangedAsync(other, item, 8, isEquipped));
        }
    }

    /// <summary>The kind of a Fenrir.</summary>
    [Test]
    public async Task FenrirAsync()
    {
        this.Player.ClientVersion = Extended;
        foreach (var (type, bit) in new[] { (ItemOptionTypes.BlackFenrir, 1), (ItemOptionTypes.BlueFenrir, 2), (ItemOptionTypes.GoldFenrir, 4) })
        {
            var item = this.Items.Item(13, 37);
            TestItems.Add(item, type);
            Assert.That((await this.ShowOneAsync<IAppearanceChangedPlugIn>(x => x.AppearanceChangedAsync(this.Player, item, 8, true)).ConfigureAwait(false))[11], Is.EqualTo(bit));
        }
    }

    /// <summary>The set is complete if the player still wears all of it.</summary>
    /// <param name="slot">The slot of the item.</param>
    /// <param name="expected">Whether the set is complete.</param>
    [TestCase(5, 1)]
    [TestCase(40, 0)]
    public async Task CompleteSetAsync(int slot, int expected)
    {
        var other = await this.OtherAsync().ConfigureAwait(false);
        var item = this.Sword((byte)slot, other.SelectedCharacter!.Inventory);
        TestItems.AddAncient(item, 1);
        this.Player.ClientVersion = Extended;
        var packet = await this.ShowOneAsync<IAppearanceChangedPlugIn>(x => x.AppearanceChangedAsync(other, item, 5, true)).ConfigureAwait(false);
        Assert.That(packet[12..], Is.EqualTo((byte[])[1, (byte)expected]));
    }
}
