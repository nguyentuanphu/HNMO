// <copyright file="ItemViewTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Lets tests look at what the views send to a client about items.</summary>
internal abstract class ItemViewTestBase : ViewTestBase
{
    /// <summary>A jewel as Season 6 gets it.</summary>
    protected const string SmallJewel = "0D 00 01 00 00 E0 00 FF FF FF FF FF ";

    /// <summary>A jewel as an extended client gets it.</summary>
    protected const string ExtendedJewel = "E0 0D 00 01 00 ";

    /// <summary>A sword as Season 6 gets it.</summary>
    protected const string SmallSword = "01 00 14 00 00 00 00 FF FF FF FF FF ";

    /// <summary>A sword as an extended client gets it.</summary>
    protected const string ExtendedSword = "00 01 00 14 00 ";

    /// <summary>Gets the items.</summary>
    protected TestItems Items { get; private set; } = null!;

    /// <summary>Makes the source of the items.</summary>
    [SetUp]
    public void MakeItems() => this.Items = new();

    /// <summary>Forgets the items.</summary>
    [TearDown]
    public void ForgetItems() => this.Items.Dispose();

    /// <summary>Gets the version with a short name.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The version.</returns>
    protected static ClientVersion Version(string name) => name switch
    {
        "6.3" => SeasonSix,
        "106.3" => Extended,
        "0.97" => Classic,
        "0.75" => Oldest,
        "106.3 VI" => new(106, 3, ClientLanguage.Vietnamese),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    /// <summary>Makes a jewel.</summary>
    /// <param name="slot">Its slot.</param>
    /// <param name="storage">Where it's put.</param>
    /// <returns>The jewel.</returns>
    protected Item Jewel(byte slot, ItemStorage? storage = null) => this.Make(slot, 14, 13, 1, storage);

    /// <summary>Makes a sword.</summary>
    /// <param name="slot">Its slot.</param>
    /// <param name="storage">Where it's put.</param>
    /// <returns>The sword.</returns>
    protected Item Sword(byte slot, ItemStorage? storage = null) => this.Make(slot, 0, 1, 20, storage);

    /// <summary>Makes an item.</summary>
    /// <param name="slot">Its slot.</param>
    /// <param name="group">Its group.</param>
    /// <param name="number">Its number.</param>
    /// <param name="durability">Its durability.</param>
    /// <param name="storage">Where it's put.</param>
    /// <returns>The item.</returns>
    protected Item Make(byte slot, int group, int number, double durability, ItemStorage? storage = null)
    {
        var item = this.Items.Item(group, number, 0, durability);
        (item.ItemSlot, item.Definition!.Width, item.Definition.Height) = (slot, 1, 1);
        storage?.Items.Add(item);
        return item;
    }

    /// <summary>Talks to a new NPC.</summary>
    /// <param name="window">Its window.</param>
    /// <param name="number">Its number.</param>
    /// <returns>What the client gets.</returns>
    protected async Task<List<byte[]>> TalkAsync(NpcWindow window, short number)
    {
        var definition = new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = window, Number = number, Designation = "Smith" };
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea(), definition, this.World.FirstMap) { Position = new Point(101, 110) };
        await new TalkNpcAction().TalkToNpcAsync(this.Player, npc).ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc, Is.EqualTo(npc));
        await this.WaitAsync().ConfigureAwait(false);
        return this.Connection.TakePackets();
    }

    /// <summary>Lets another player enter the world.</summary>
    /// <param name="change">Changes its character first.</param>
    /// <returns>The player.</returns>
    protected async Task<Player> OtherAsync(Action<Character>? change = null)
    {
        var character = this.World.Character(101, 110);
        character.Name = "Seller";
        change?.Invoke(character);
        var (player, _) = await this.World.EnterAsync(character).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        this.Connection.TakePackets();
        return player;
    }
}
