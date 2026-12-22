// <copyright file="DeletionPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Things which players delete, against a real PostgreSQL database: what belongs to them is deleted with them, so the
/// save doesn't fail on it and no row stays behind.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class DeletionPostgreSqlTests : PlayerPostgreSqlTestBase
{
    /// <summary>Removes what another test left behind.</summary>
    /// <returns>A task.</returns>
    [SetUp]
    public Task RemoveLeftoversAsync() => ExecuteAsync(
        this.DatabaseConnection,
        "DELETE FROM data.\"LetterBody\"; DELETE FROM data.\"LetterHeader\"; DELETE FROM data.\"AppearanceData\";");

    /// <summary>A deleted letter goes with its body and the appearance of its sender, whether it was read before or not.</summary>
    /// <param name="isReadBefore">If set to <c>true</c>, the player reads the letter before.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ADeletedLetterIsDeletedWithItsBodyAsync(bool isReadBefore)
    {
        var name = (await this.LoadAsync("test0").ConfigureAwait(false)).Name;
        await this.SendLetterAsync(name, "deleted").ConfigureAwait(false);
        await this.SendLetterAsync(name, "kept").ConfigureAwait(false);
        var player = await this.LoadAsync("test0").ConfigureAwait(false);
        var letters = player.SelectedCharacter!.Letters;
        var letter = letters.Single(l => l.Subject == "deleted");
        if (isReadBefore)
        {
            await new LetterReadRequestAction().ReadRequestAsync(player, (ushort)letters.IndexOf(letter)).ConfigureAwait(false);
        }

        await new LetterDeleteAction().DeleteLetterAsync(player, letter).ConfigureAwait(false);

        Assert.That(letters.Select(l => l.Subject), Is.EqualTo(new[] { "kept" }));
        player.Money += 1;
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True, "the player can save");
        await this.AssertLettersAsync(1).ConfigureAwait(false);

        var remaining = letters.Single();
        await new LetterDeleteAction().DeleteLetterAsync(player, remaining).ConfigureAwait(false);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        await this.AssertLettersAsync(0).ConfigureAwait(false);
    }

    /// <summary>A deleted character goes with its letters.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ADeletedCharacterIsDeletedWithItsLettersAsync()
    {
        const string login = "test1";
        var name = (await this.LoadAsync(login).ConfigureAwait(false)).Name;
        await this.SendLetterAsync(name, "one").ConfigureAwait(false);
        await this.SendLetterAsync(name, "two").ConfigureAwait(false);
        var player = await this.LoadAccountAsync(login).ConfigureAwait(false);

        await new DeleteCharacterAction().DeleteCharacterAsync(player, name, login).ConfigureAwait(false);

        Assert.That(player.Account!.Characters.Any(c => c.Name == name), Is.False, "the character is deleted");
        Assert.That(await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True, "the account can be saved");
        Assert.That(await this.CountRowsAsync("Character", $"\"Name\" = '{name}'").ConfigureAwait(false), Is.Zero);
        await this.AssertLettersAsync(0).ConfigureAwait(false);
    }

    private async Task AssertLettersAsync(int expectedCount)
    {
        foreach (var table in new[] { "LetterHeader", "LetterBody", "AppearanceData" })
        {
            Assert.That(await this.CountRowsAsync(table).ConfigureAwait(false), Is.EqualTo(expectedCount), $"rows of {table}");
        }
    }

    private async Task SendLetterAsync(string receiver, string subject)
    {
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var header = context.CreateNew<LetterHeader>();
        header.LetterDate = DateTime.UtcNow;
        header.SenderName = "Sender";
        header.ReceiverName = receiver;
        header.Subject = subject;
        var body = context.CreateNew<LetterBody>();
        body.Header = header;
        body.Message = "Hello";
        body.SenderAppearance = context.CreateNew<AppearanceData>();
        body.SenderAppearance.CharacterClass = this.Configuration.CharacterClasses.First();
        Assert.That(await context.CanSaveLetterAsync(header).ConfigureAwait(false), Is.True);
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }
}
