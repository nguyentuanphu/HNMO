// <copyright file="PartyPetAndDuelHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Pet;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.Tests.Duels;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the packets about parties, pets and duels.</summary>
[TestFixture]
internal class PartyPetAndDuelHandlerTests : HandlerTestBase
{
    private readonly DuelActions _duels = new();

    /// <summary>The client invites a player whom it sees.</summary>
    /// <param name="packet">The packet; "0304" is the player.</param>
    /// <param name="isAsked">Whether the player is asked.</param>
    [TestCase("C1 40 0304", true)]
    [TestCase("C1 40 03", false)]
    [TestCase("C1 40 0305", false)]
    public async Task InviteAsync(string packet, bool isAsked)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var other = await this.OtherAsync().ConfigureAwait(false);
        await this.SendAsync(With(packet, other)).ConfigureAwait(false);
        Assert.That(other.LastPartyRequester, Is.EqualTo(isAsked ? this.Player : null));
    }

    /// <summary>The client answers an invitation.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="isAnswered">Whether that's an answer.</param>
    /// <param name="isMember">Whether the player is in the party then.</param>
    [TestCase("C1 41 01 0002", true, true)]
    [TestCase("C1 41 01", true, true)]
    [TestCase("C1 41 00", true, false)]
    [TestCase("C1 41", false, false)]
    public async Task AnswerInvitationAsync(string packet, bool isAnswered, bool isMember)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var other = await this.OtherAsync().ConfigureAwait(false);
        await new PartyRequestAction().HandlePartyRequestAsync(other, this.Player).ConfigureAwait(false);
        await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That((this.Player.LastPartyRequester is null, this.Player.Party is not null), Is.EqualTo((isAnswered, isMember)));
    }

    /// <summary>The client asks for the list, and removes a member.</summary>
    [Test]
    public async Task ListAndKickAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var (second, third) = (await this.OtherAsync().ConfigureAwait(false), await this.OtherAsync(x => x.Name = "Third").ConfigureAwait(false));
        var party = this.World.PartyManager.CreateParty(this.Player, second)!;
        party.Add(third);
        await this.WaitAsync().ConfigureAwait(false);
        this.Connection.TakePackets();
        Assert.That((await this.SendAsync("C1 42").ConfigureAwait(false)).Select(CodeOf), Is.EqualTo(new[] { "42" }));
        await this.SendAsync("C1 43").ConfigureAwait(false);
        Assert.That(party.PartyList, Has.Count.EqualTo(3));
        await this.SendAsync("C1 43 01").ConfigureAwait(false);
        Assert.That((second.Party, third.Party), Is.EqualTo(((Party?)null, party)));
    }

    /// <summary>VP-PET-01: the order is the rest of a division by 120.</summary>
    /// <param name="packet">The packet; "0304" is the target.</param>
    /// <param name="expected">The order which the pet gets.</param>
    [TestCase("C1 A7 00 00 0304", PetBehaviour.Idle)]
    [TestCase("C1 A7 00 01 0304", PetBehaviour.AttackRandom)]
    [TestCase("C1 A7 00 02 0304", PetBehaviour.AttackWithOwner)]
    [TestCase("C1 A7 00 7A 0304", PetBehaviour.AttackWithOwner)]
    [TestCase("C1 A7 00 03 0304", PetBehaviour.AttackTarget)]
    [TestCase("C1 A7 00 F3 0304", PetBehaviour.AttackTarget)]
    [TestCase("C1 A7 00 04 0304", null)]
    [TestCase("C1 A7 00 01 03", null)]
    public async Task PetOrderAsync(string packet, PetBehaviour? expected)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.PutPetAsync(1).ConfigureAwait(false);
        var pet = new Pet();
        this.Player.PetCommandManager = pet;
        var other = await this.OtherAsync().ConfigureAwait(false);
        await this.SendAsync(With(packet, other)).ConfigureAwait(false);
        Assert.That(pet.Orders, Is.EqualTo(expected is { } order ? [(order, other)] : Array.Empty<(PetBehaviour, IAttackable?)>()));
    }

    /// <summary>The client asks for the level of a pet, and says where it sees the pet.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="isShown">Whether there is a pet.</param>
    [TestCase("C1 A9 00 00 14", true)]
    [TestCase("C1 A9 00 FE 14", true)]
    [TestCase("C1 A9 00 00 15", false)]
    [TestCase("C1 A9 00 01 14", false)]
    [TestCase("C1 A9 00 07 14", false)]
    [TestCase("C1 A9 00 00", false)]
    public async Task PetInfoAsync(string packet, bool isShown)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.PutPetAsync(20).ConfigureAwait(false);
        var shown = await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That(shown.Select(CodeOf), Is.EqualTo(isShown ? ["A9"] : Array.Empty<string>()));
        if (isShown)
        {
            Assert.That((shown[0][4], shown[0][5]), Is.EqualTo((Hex(packet)[3], (byte)20)));
        }
    }

    /// <summary>The client asks a player for a duel. The number and the name have to fit.</summary>
    /// <param name="packet">The packet; "0304" is the player.</param>
    /// <param name="name">The name in the packet.</param>
    /// <param name="isAsked">Whether the player is asked.</param>
    [TestCase("C3 AA 01 0304", "Seller", true)]
    [TestCase("C3 AA 01 0304", "Other", false)]
    [TestCase("C3 AA 01 0305", "Seller", false)]
    [TestCase("C3 AA 01 0304", null, false)]
    public async Task AskForDuelAsync(string packet, string? name, bool isAsked)
    {
        this.PrepareDuels();
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var other = await this.OtherAsync(MakeReady).ConfigureAwait(false);
        await this.SendAsync(With(packet, other) + (name is null ? string.Empty : Text(name, 10))).ConfigureAwait(false);
        Assert.That((other.DuelRoom?.State, other.DuelRoom?.Requester), Is.EqualTo(isAsked ? (DuelState.DuelRequested, this.Player) : ((DuelState?)null, (Player?)null)));
        Assert.That(this.Player.DuelRoom, Is.EqualTo(other.DuelRoom));
        this.CheckWarnings(isAsked || name is null ? 0 : 1);
        await EndDuelsAsync(other).ConfigureAwait(false);
    }

    /// <summary>The client answers the question for a duel, and ends the duel later.</summary>
    /// <param name="packet">The packet; "0304" is the player.</param>
    /// <param name="name">The name in the packet.</param>
    /// <param name="expected">The state of the duel.</param>
    [TestCase("C3 AA 02 01 0304", "Seller", DuelState.DuelAccepted)]
    [TestCase("C3 AA 02 00 0304", "Seller", DuelState.DuelRefused)]
    [TestCase("C3 AA 02 01 0304", "Other", DuelState.DuelRequested)]
    [TestCase("C3 AA 02 01 0305", "Seller", DuelState.DuelRequested)]
    [TestCase("C3 AA 02 01 0304", "Selle", DuelState.DuelRequested)]
    public async Task AnswerDuelAsync(string packet, string name, DuelState expected)
    {
        this.PrepareDuels();
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var other = await this.OtherAsync(MakeReady).ConfigureAwait(false);
        await this._duels.HandleDuelRequestAsync(other, this.Player).ConfigureAwait(false);
        var room = other.DuelRoom!;
        await this.SendAsync(With("C3 AA 02 01 0304", other)).ConfigureAwait(false);
        this.CheckWarnings(0);
        await this.SendAsync(With(packet, other) + Text(name, 10)).ConfigureAwait(false);
        Assert.That(room.State, Is.EqualTo(expected));
        this.CheckWarnings(expected == DuelState.DuelRequested ? 1 : 0);
        await this.SendAsync("C3 AA 03").ConfigureAwait(false);
        Assert.That(room.State, Is.EqualTo(expected == DuelState.DuelRefused ? expected : DuelState.DuelCancelled));
        await EndDuelsAsync(other).ConfigureAwait(false);
    }

    /// <summary>The client watches a duel and leaves it.</summary>
    [Test]
    public async Task WatchDuelAsync()
    {
        this.PrepareDuels();
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var (first, second) = (await this.OtherAsync(MakeReady).ConfigureAwait(false), await this.OtherAsync(x =>
        {
            x.Name = "Second";
            MakeReady(x);
        }).ConfigureAwait(false));
        await this._duels.HandleDuelRequestAsync(first, second).ConfigureAwait(false);
        await this._duels.HandleDuelResponseAsync(second, first, true).ConfigureAwait(false);
        var room = first.DuelRoom!;
        await this.SendAsync("C3 AA 07").ConfigureAwait(false);
        await this.SendAsync("C3 AA 07 00").ConfigureAwait(false);
        Assert.That(this.Player.DuelRoom, Is.Null);
        await this.SendAsync("C3 AA 07 01").ConfigureAwait(false);
        Assert.That((room.Index, this.Player.DuelRoom), Is.EqualTo((1, room)));
        await this.SendAsync("C3 AA 09").ConfigureAwait(false);
        Assert.That(this.Player.DuelRoom, Is.Null);
        await this._duels.HandleStopDuelRequestAsync(first).ConfigureAwait(false);
        await EndDuelsAsync(first, second).ConfigureAwait(false);
    }

    private static string With(string packet, IIdentifiable target)
        => packet.Replace("0304", $"{target.Id:X4}", StringComparison.Ordinal).Replace("0305", $"{target.Id + 9:X4}", StringComparison.Ordinal);

    private static void MakeReady(DataModel.Entities.Character character)
    {
        character.Attributes.Add(new Model.StatAttribute(GameLogic.Tests.Bridge.ModelBuilder.Stored(Stats.Level), 30) { Id = Guid.NewGuid() });
        character.Attributes.Add(new Model.StatAttribute(GameLogic.Tests.Bridge.ModelBuilder.Stored(Stats.MaximumHealth), 100) { Id = Guid.NewGuid() });
    }

    private static async Task EndDuelsAsync(params Player[] others)
    {
        foreach (var other in others)
        {
            await other.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void CheckWarnings(int count)
    {
        Assert.That(this.Problems, Has.Count.EqualTo(count));
        this.Problems.Clear();
    }

    private void PrepareDuels()
    {
        this.World.DuelRules = new TestDuelRules();
        this.SetStat(Stats.Level, 30);
        var areas = this.World.Configuration.DuelConfiguration = new Model.DuelConfiguration
        {
            Id = Guid.NewGuid(),
            MaximumScore = 3,
            MinimumCharacterLevel = 30,
            MaximumSpectatorsPerDuelRoom = 1,
            Exit = PlayerWorld.Gate(this.World.FirstMap, 20, 20, 20, 20),
        };
        areas.DuelAreas.Add(new Model.DuelArea
        {
            Id = Guid.NewGuid(),
            Index = 1,
            FirstPlayerGate = PlayerWorld.Gate(this.World.SecondMap, 100, 100, 100, 100),
            SecondPlayerGate = PlayerWorld.Gate(this.World.SecondMap, 102, 100, 102, 100),
            SpectatorsGate = PlayerWorld.Gate(this.World.SecondMap, 104, 100, 104, 100),
        });
    }

    private async Task PutPetAsync(byte slot)
    {
        var definition = this.Items.Define(13, 5);
        definition.PetExperienceFormula = "level";
        await this.Player.Inventory!.AddItemAsync(slot, new Model.Item { Id = Guid.NewGuid(), Definition = definition, Durability = 100, Level = 2 }).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        this.Connection.TakePackets();
    }

    private sealed class Pet : IPetCommandManager
    {
        public List<(PetBehaviour Behaviour, IAttackable? Target)> Orders { get; } = [];

        public PetBehaviour Behaviour => PetBehaviour.Idle;

        public IAttackable? Target => null;

        public ValueTask SetBehaviourAsync(PetBehaviour newBehaviour, IAttackable? target)
        {
            this.Orders.Add((newBehaviour, target));
            return default;
        }

        public void Start()
        {
        }

        public void Stop()
        {
        }
    }
}
