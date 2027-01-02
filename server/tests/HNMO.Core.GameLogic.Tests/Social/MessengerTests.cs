// <copyright file="MessengerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Social;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for friends and letters.</summary>
[TestFixture]
internal class MessengerTests : ActionTestBase
{
    [SetUp]
    public async Task SetUpAsync()
    {
        await this.StoreAsync("Friend", false).ConfigureAwait(false);
        await this.StoreAsync("Bot", true).ConfigureAwait(false);
        (this.World.Configuration.LetterSendPrice, this.World.Configuration.MaximumLetters) = (200, 2);
    }

    /// <summary>The client gets a new friend, but only once. A name without a character is told, and a bot isn't asked.</summary>
    [Test]
    public async Task AddFriendAsync()
    {
        var action = new AddFriendAction();
        this.World.Servers.Answers["FriendRequestAsync"] = _ => true;
        await action.AddFriendAsync(this.Player, "Friend").ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.World.Servers.TakeLog()), Is.EqualTo((new[] { "friend Friend" }, new[] { "FriendRequestAsync A Friend" })));
        this.World.Servers.Answers["FriendRequestAsync"] = _ => false;
        await action.AddFriendAsync(this.Player, "Friend").ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.World.Servers.TakeLog()), Is.EqualTo((new[] { "BlueNormal: The friend request couldn't be sent. Please try again." }, new[] { "FriendRequestAsync A Friend" })));
        await action.AddFriendAsync(this.Player, "Bot").ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.World.Servers.TakeLog()), Is.EqualTo((Array.Empty<string>(), Array.Empty<string>())));
        await action.AddFriendAsync(this.Player, "Nobody").ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.World.Servers.TakeLog()), Is.EqualTo((new[] { "BlueNormal: There is no character Nobody." }, Array.Empty<string>())));
    }

    /// <summary>After a yes the client shows the friend. An answer to nobody does nothing.</summary>
    [Test]
    public async Task AnswerAsync()
    {
        var action = new AddResponseAction();
        await action.ProceedResponseAsync(this.Player, string.Empty, true).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.World.Servers.TakeLog()), Is.EqualTo((Array.Empty<string>(), Array.Empty<string>())));
        await action.ProceedResponseAsync(this.Player, "Friend", true).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.World.Servers.TakeLog()), Is.EqualTo((new[] { "friend Friend" }, new[] { "FriendResponseAsync A Friend True" })));
        await action.ProceedResponseAsync(this.Player, "Friend", false).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.World.Servers.TakeLog()), Is.EqualTo((Array.Empty<string>(), new[] { "FriendResponseAsync A Friend False" })));
    }

    /// <summary>The other things which players do with friends.</summary>
    [Test]
    public async Task FriendsAsync()
    {
        Assert.That(this.Player.OnlineAsFriend, Is.True);
        this.World.Servers.Answers["DeleteFriendAsync"] = _ => false;
        await new DeleteFriendAction().DeleteFriendAsync(this.Player, "Friend").ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "BlueNormal: The friend couldn't be removed. Please try again." }));
        Assert.That(this.World.Servers.TakeLog(), Is.EqualTo(new[] { "DeleteFriendAsync A Friend" }));
        this.World.Servers.Answers["DeleteFriendAsync"] = _ => true;
        await new DeleteFriendAction().DeleteFriendAsync(this.Player, "Friend").ConfigureAwait(false);
        await new ChangeOnlineStateAction().SetOnlineStateAsync(this.Player, false).ConfigureAwait(false);
        Assert.That(this.Player.OnlineAsFriend, Is.False);
        await new ChangeOnlineStateAction().SetOnlineStateAsync(this.Player, true).ConfigureAwait(false);
        Assert.That(this.Player.OnlineAsFriend, Is.True);
        await new ChatRequestAction().RequestChatAsync(this.Player, "Friend").ConfigureAwait(false);
        await new ChatRequestAction().InviteFriendToChatAsync(this.Player, "Friend", 9, 70000).ConfigureAwait(false);
        this.World.Servers.Answers["InviteFriendToChatRoomAsync"] = _ => true;
        await new ChatRequestAction().InviteFriendToChatAsync(this.Player, "Friend", 9, 70001).ConfigureAwait(false);
        var id = this.Player.SelectedCharacter!.Id;
        Assert.That(this.World.Servers.TakeLog(), Is.EqualTo(new[]
        {
            "DeleteFriendAsync A Friend", $"SetPlayerVisibilityStateAsync 3 {id} A False", $"SetPlayerVisibilityStateAsync 3 {id} A True", "CreateChatRoomAsync A Friend",
            "InviteFriendToChatRoomAsync A Friend 9", "InviteFriendToChatRoomAsync A Friend 9",
        }));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "no friend Friend", "invited False 70000", "invited True 70001" }));
    }

    /// <summary>Without a character nothing happens.</summary>
    [Test]
    public async Task WithoutCharacterAsync()
    {
        var (player, views) = await this.World.LogInAsync().ConfigureAwait(false);
        await new AddFriendAction().AddFriendAsync(player, "Friend").ConfigureAwait(false);
        await new AddResponseAction().ProceedResponseAsync(player, "Friend", true).ConfigureAwait(false);
        await new DeleteFriendAction().DeleteFriendAsync(player, "Friend").ConfigureAwait(false);
        await new ChangeOnlineStateAction().SetOnlineStateAsync(player, false).ConfigureAwait(false);
        await new ChatRequestAction().RequestChatAsync(player, "Friend").ConfigureAwait(false);
        await new ChatRequestAction().InviteFriendToChatAsync(player, "Friend", 9, 1).ConfigureAwait(false);
        await new LetterSendAction().SendLetterAsync(player, "Friend", "text", "title", 1, 2, 3).ConfigureAwait(false);
        await new LetterReadRequestAction().ReadRequestAsync(player, 0).ConfigureAwait(false);
        await new LetterDeleteAction().DeleteLetterAsync(player, new Model.LetterHeader()).ConfigureAwait(false);
        Assert.That((views.TakeLog(), this.World.Servers.TakeLog()), Is.EqualTo((Array.Empty<string>(), Array.Empty<string>())));
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>A letter costs its price, is stored with a picture of the sender, and the receiver hears of it.</summary>
    [Test]
    public async Task SendAsync()
    {
        var (option, sameKind, hidden) = (ModelBuilder.Option(ItemOptionTypes.Excellent), ModelBuilder.Option(ItemOptionTypes.Excellent), ModelBuilder.Option(ItemOptionTypes.Luck));
        (option.OptionType!.IsVisible, sameKind.OptionType!.IsVisible) = (true, true);
        var definition = this.Kind(2);
        var helmet = ModelBuilder.Item(definition, 7, (option, 1), (sameKind, 2), (hidden, 1));
        helmet.Durability = 1;
        Assert.That(await this.Player.Inventory!.AddItemAsync(2, helmet).ConfigureAwait(false), Is.True);
        await this.AddAsync(Bag).ConfigureAwait(false);
        this.Player.SelectedCharacter!.Pose = CharacterPose.Sitting;
        this.Player.SelectedCharacter.CharacterStatus = CharacterStatus.GameMaster;
        var forwarded = new List<LetterHeader>();
        this.World.Servers.Answers["ForwardLetterAsync"] = args =>
        {
            forwarded.Add((LetterHeader)args[0]!);
            return null;
        };
        await this.SendAsync("Friend").ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.Player.Money), Is.EqualTo((new[] { "money 300", "letter 70000 Success" }, 300)));
        var letter = forwarded.Single();
        Assert.That((letter.SenderName, letter.ReceiverName, letter.Subject, letter.ReadFlag, letter.LetterDate), Is.EqualTo(("A", "Friend", "title", false, this.World.Clock.UtcNow)));
        using var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration);
        var body = (await context.GetLetterBodyByHeaderIdAsync(letter.Id).ConfigureAwait(false))!;
        Assert.That((body.Header, body.Message, body.Rotation, body.Animation), Is.EqualTo((letter, "text", (byte)5, (byte)6)));
        var picture = body.SenderAppearance!;
        Assert.That((picture.CharacterClass, picture.Pose, picture.CharacterStatus, picture.FullAncientSetEquipped), Is.EqualTo(((DataModel.Configuration.CharacterClass)this.World.Class, CharacterPose.Sitting, CharacterStatus.GameMaster, false)));
        var item = picture.EquippedItems.Single();
        Assert.That((item.ItemSlot, item.Definition, item.Level, item.VisibleOptions.Single()), Is.EqualTo(((byte)2, (ItemDefinition)definition, (byte)7, option.OptionType)));
    }

    /// <summary>The picture shows a full ancient set only with all of its pieces, whatever else is worn.</summary>
    [TestCase(1, 1, true)]
    [TestCase(1, 0, false)]
    [TestCase(0, 0, false)]
    public async Task AncientSetAsync(int discriminator, int pieces, bool expected)
    {
        var set = new Model.ItemSetGroup { Id = Guid.NewGuid() };
        for (byte slot = 2; slot < 5; slot++)
        {
            var item = ModelBuilder.Item(this.Kind(slot));
            item.Durability = 1;
            if (slot < 4)
            {
                var piece = new Model.ItemOfItemSet { Id = Guid.NewGuid(), AncientSetDiscriminator = discriminator, ItemSetGroup = set, ItemDefinition = item.Definition };
                set.Items.Add(piece);
                if (slot == 2 || pieces == 1 || discriminator == 0)
                {
                    item.ItemSetGroups.Add(piece);
                }
            }

            Assert.That(await this.Player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        }

        await this.SendAsync("Friend").ConfigureAwait(false);
        using var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration);
        var body = (await context.GetAsync<LetterBody>().ConfigureAwait(false)).Single();
        Assert.That(body.SenderAppearance!.FullAncientSetEquipped, Is.EqualTo(expected));
    }

    /// <summary>The money must be there, the receiver must exist, and have a place for the letter.</summary>
    [Test]
    public async Task CantSendAsync()
    {
        this.Money = 199;
        await this.SendAsync("Nobody").ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "BlueNormal: You don't have enough Zen to send a letter.", "letter 70000 NotEnoughMoney" }));
        this.Money = 700;
        await this.SendAsync("Nobody").ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "letter 70000 ReceiverNotExists" }));
        await this.SendAsync("Friend").ConfigureAwait(false);
        await this.SendAsync("Friend").ConfigureAwait(false);
        this.Views.TakeLog();
        await this.SendAsync("Friend").ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.Player.Money), Is.EqualTo((new[] { "letter 70000 MailboxFull" }, 300)));
        Assert.That(this.World.Servers.TakeLog().Where(x => x.StartsWith("ForwardLetterAsync", StringComparison.Ordinal)), Has.Exactly(2).Items);
        this.World.Configuration.MaximumLetters = 0;
        await this.SendAsync("Friend").ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.Player.Money), Is.EqualTo((new[] { "money 100", "letter 70000 Success" }, 100)));
    }

    /// <summary>What is too long isn't sent, and costs nothing.</summary>
    [Test]
    public async Task TooLongAsync()
    {
        var action = new LetterSendAction();
        await action.SendLetterAsync(this.Player, "Friend", new('x', 1001), "title", 5, 6, 1).ConfigureAwait(false);
        await action.SendLetterAsync(this.Player, "Friend", "text", new('x', 61), 5, 6, 2).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.Player.Money), Is.EqualTo((new[] { "BlueNormal: This letter isn't valid.", "letter 1 TryAgain", "BlueNormal: This letter isn't valid.", "letter 2 TryAgain" }, 500)));
        await action.SendLetterAsync(this.Player, "Friend", new('x', 1000), new('x', 60), 5, 6, 3).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "money 300", "letter 3 Success" }));
    }

    /// <summary>During a trade a letter can't be paid.</summary>
    [Test]
    public async Task TradeAsync()
    {
        this.Player.BackupInventory = new(this.Player.Inventory!);
        await this.SendAsync("Friend").ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.Player.Money), Is.EqualTo((new[] { "BlueNormal: The letter couldn't be sent.", "letter 70000 TryAgain" }, 500)));
        this.Player.BackupInventory = null;
    }

    /// <summary>BUG-ACTIONS-05: the money is taken before the letter is saved. If that fails, it's given back.</summary>
    [Test]
    public async Task FailedSaveAsync()
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        var money = 0;
        provider.Saving = () => money = this.Player.Money;
        provider.IsFailing = true;
        await this.SendAsync("Friend").ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), money, this.Player.Money), Is.EqualTo((new[] { "money 300", "money 500", "BlueNormal: The letter couldn't be sent.", "letter 70000 TryAgain" }, 300, 500)));
        Assert.That(this.World.Servers.TakeLog(), Is.Empty);
        this.World.Logger.Errors.Clear();
        provider.IsFailing = false;
    }

    /// <summary>If the store refuses the letter, nothing is saved, and the money comes back.</summary>
    [Test]
    public async Task RefusedLetterAsync()
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        provider.IsRefusingLetters = true;
        provider.Log.Clear();
        await this.SendAsync("Friend").ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.Player.Money), Is.EqualTo((new[] { "money 300", "money 500", "BlueNormal: The letter couldn't be sent.", "letter 70000 TryAgain" }, 500)));
        Assert.That(provider.Log, Does.Not.Contain("SaveChangesAsync"));
        Assert.That(this.World.Servers.TakeLog(), Is.Empty);
    }

    /// <summary>An opened letter counts as read. MESSENGER-BOUNDS-001: a place without a letter does nothing.</summary>
    [Test]
    public async Task ReadAsync()
    {
        var action = new LetterReadRequestAction();
        await action.ReadRequestAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
        var letters = await this.ReceiveAsync(2).ConfigureAwait(false);
        await action.ReadRequestAsync(this.Player, 1).ConfigureAwait(false);
        await action.ReadRequestAsync(this.Player, 2).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), letters[0].ReadFlag, letters[1].ReadFlag), Is.EqualTo((new[] { "letter from S: text 1" }, false, true)));
    }

    /// <summary>A letter without content can't be opened.</summary>
    [Test]
    public async Task ReadWithoutContentAsync()
    {
        var letter = new Model.LetterHeader { Id = Guid.NewGuid() };
        this.Player.SelectedCharacter!.Letters.Add(letter);
        await new LetterReadRequestAction().ReadRequestAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), letter.ReadFlag, this.World.Logger.Errors.Count), Is.EqualTo((Array.Empty<string>(), false, 1)));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>A deleted letter is gone with its content. MESSENGER-BOUNDS-001: a letter of somebody else does nothing.</summary>
    [Test]
    public async Task DeleteAsync()
    {
        var letters = await this.ReceiveAsync(3).ConfigureAwait(false);
        var action = new LetterDeleteAction();
        await action.DeleteLetterAsync(this.Player, new Model.LetterHeader { Id = Guid.NewGuid() }).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
        await action.DeleteLetterAsync(this.Player, letters[1]).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.Player.SelectedCharacter!.Letters), Is.EqualTo((new[] { "no letter 1" }, new[] { letters[0], letters[2] })));
        using var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration);
        Assert.That(await context.GetLetterBodyByHeaderIdAsync(letters[1].Id).ConfigureAwait(false), Is.Null);
        Assert.That(await context.GetLetterBodyByHeaderIdAsync(letters[0].Id).ConfigureAwait(false), Is.Not.Null);
        Assert.That(await context.GetLetterCountAsync("A").ConfigureAwait(false), Is.EqualTo(2));
    }

    private ValueTask SendAsync(string receiver) => new LetterSendAction().SendLetterAsync(this.Player, receiver, "text", "title", 5, 6, 70000);

    private async Task<List<LetterHeader>> ReceiveAsync(int count)
    {
        var context = this.Player.PersistenceContext;
        var result = new List<LetterHeader>();
        for (var i = 0; i < count; i++)
        {
            var letter = context.CreateNew<LetterHeader>();
            (letter.SenderName, letter.ReceiverName) = ("S", "A");
            var body = context.CreateNew<LetterBody>();
            (body.Header, body.Message) = (letter, $"text {i}");
            this.Player.SelectedCharacter!.Letters.Add(letter);
            result.Add(letter);
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
        return result;
    }

    private async Task StoreAsync(string name, bool isBot)
    {
        using var context = this.World.PersistenceContextProvider.CreateNewContext();
        var account = context.CreateNew<Account>();
        (account.LoginName, account.IsBot) = (name, isBot);
        var character = context.CreateNew<Character>();
        (character.Name, character.CharacterClass) = (name, this.World.Class);
        account.Characters.Add(character);
        await context.SaveChangesAsync().ConfigureAwait(false);
    }
}
