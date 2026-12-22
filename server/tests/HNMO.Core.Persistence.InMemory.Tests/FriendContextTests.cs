// <copyright file="FriendContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory.Tests;

using HNMO.DataModel.Entities;

/// <summary>Tests the friends in memory (section 5.5 and the last part of INM-14).</summary>
[TestFixture]
internal class FriendContextTests
{
    private InMemoryPersistenceContextProvider _provider = null!;
    private IFriendServerContext _context = null!;
    private Guid _one;
    private Guid _two;

    /// <summary>Creates two characters.</summary>
    [SetUp]
    public void SetUp()
    {
        this._provider = new InMemoryPersistenceContextProvider();
        this._context = this._provider.CreateNewFriendServerContext();
        this._one = this.CreateCharacter("CharOne");
        this._two = this.CreateCharacter("CharTwo");
    }

    /// <summary>Removes the context.</summary>
    [TearDown]
    public void TearDown() => this._context.Dispose();

    /// <summary>INM-14: a request for a friendship.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm14RequestIsOpenAsync()
    {
        var friend = await this._context.CreateNewFriendAsync("CharOne", "CharTwo").ConfigureAwait(false);
        Assert.That((friend.CharacterId, friend.FriendId, friend.Accepted, friend.RequestOpen), Is.EqualTo((this._one, this._two, false, true)));
        Assert.That(await this._context.GetOpenFriendRequesterNamesAsync(this._two).ConfigureAwait(false), Is.EqualTo(new[] { "CharOne" }));
        Assert.That(await this._context.GetOpenFriendRequesterNamesAsync(this._one).ConfigureAwait(false), Is.Empty);

        friend.RequestOpen = false;
        Assert.That(await this._context.GetOpenFriendRequesterNamesAsync(this._two).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The names are compared exactly, and a friendship has a direction.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FriendIsFoundByTheExactNamesAsync()
    {
        var friend = await this._context.CreateNewFriendAsync("CharOne", "CharTwo").ConfigureAwait(false);
        Assert.That(await this._context.GetFriendByNamesAsync("CharOne", "CharTwo").ConfigureAwait(false), Is.SameAs(friend));
        Assert.That(await this._context.GetFriendByNamesAsync("CharTwo", "CharOne").ConfigureAwait(false), Is.Null);
        Assert.That(await this._context.GetFriendByNamesAsync("charone", "CharTwo").ConfigureAwait(false), Is.Null);
        Assert.That(await this._context.CharacterExistsAsync("CharOne").ConfigureAwait(false), Is.True);
        Assert.That(await this._context.CharacterExistsAsync("charone").ConfigureAwait(false), Is.False);
    }

    /// <summary>An unknown character has the empty identifier.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnknownCharacterHasNoIdentifierAsync()
    {
        var friend = await this._context.CreateNewFriendAsync("Nobody", "CharTwo").ConfigureAwait(false);
        Assert.That((friend.CharacterId, friend.FriendId), Is.EqualTo((Guid.Empty, this._two)));
        Assert.That((await this._context.CreateNewFriendAsync("CharOne", "Nobody").ConfigureAwait(false)).FriendId, Is.EqualTo(Guid.Empty));
        Assert.That(await this._context.GetFriendByNamesAsync("Nobody", "CharTwo").ConfigureAwait(false), Is.Null);
    }

    /// <summary>The list of the friends has both names.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FriendsHaveTheirNamesAsync()
    {
        var friend = await this._context.CreateNewFriendAsync("CharOne", "CharTwo").ConfigureAwait(false);
        friend.Accepted = true;
        friend.RequestOpen = false;
        await this._context.CreateNewFriendAsync("CharTwo", "CharOne").ConfigureAwait(false);
        var item = (await this._context.GetFriendsAsync(this._one).ConfigureAwait(false)).Single();
        Assert.That((item.Id, item.CharacterId, item.FriendId, item.CharacterName, item.FriendName), Is.EqualTo((friend.Id, this._one, this._two, "CharOne", "CharTwo")));
        Assert.That((item.Accepted, item.RequestOpen), Is.EqualTo((true, false)));
        Assert.That(await this._context.GetFriendNamesAsync(this._one).ConfigureAwait(false), Is.EqualTo(new[] { "CharTwo" }));
        Assert.That(await this._context.GetFriendNamesAsync(this._two).ConfigureAwait(false), Is.EqualTo(new[] { "CharOne" }));
    }

    /// <summary>Only the friendship in the given direction is deleted.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlyOneDirectionIsDeletedAsync()
    {
        await this._context.CreateNewFriendAsync("CharOne", "CharTwo").ConfigureAwait(false);
        var other = await this._context.CreateNewFriendAsync("CharTwo", "CharOne").ConfigureAwait(false);
        await this._context.DeleteAsync("CharOne", "CharTwo").ConfigureAwait(false);
        await this._context.DeleteAsync("CharOne", "Nobody").ConfigureAwait(false);
        Assert.That((await this._context.GetAsync<Interfaces.Friend>().ConfigureAwait(false)).Single(), Is.SameAs(other));
    }

    /// <summary>For an open request only the character who asks is needed (section 5.5). A list of friends needs both.</summary>
    /// <remarks>Unconfirmed: the lists of friends.</remarks>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingCharactersAsync()
    {
        await this._context.CreateNewFriendAsync("CharOne", "Nobody").ConfigureAwait(false);
        await this._context.CreateNewFriendAsync("Nobody", "CharTwo").ConfigureAwait(false);
        Assert.That(await this._context.GetOpenFriendRequesterNamesAsync(Guid.Empty).ConfigureAwait(false), Is.EqualTo(new[] { "CharOne" }));
        Assert.That(await this._context.GetOpenFriendRequesterNamesAsync(this._two).ConfigureAwait(false), Is.Empty);
        Assert.That(await this._context.GetFriendsAsync(this._one).ConfigureAwait(false), Is.Empty);
        Assert.That(await this._context.GetFriendsAsync(Guid.Empty).ConfigureAwait(false), Is.Empty);
        Assert.That(await this._context.GetFriendNamesAsync(this._one).ConfigureAwait(false), Is.Empty);
    }

    private Guid CreateCharacter(string name)
    {
        var character = this._context.CreateNew<Character>();
        character.Name = name;
        return character.Id;
    }
}
