// <copyright file="Batch13Utf8ProtocolTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Messenger;

/// <summary>Verifies UTF-8 multi-byte byte-length validation in <see cref="LetterSendAction"/>.</summary>
[TestFixture]
internal class Batch13Utf8ProtocolTests
{
    private PlayerWorld _world = null!;
    private Player _sender = null!;
    private PlayerViews _views = null!;

    /// <summary>Creates a fresh test world with a receiver character in persistence.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._world = new();
        this._world.Configuration.LetterSendPrice = 0;
        this._world.Configuration.MaximumLetters = 10;

        using (var context = this._world.PersistenceContextProvider.CreateNewContext())
        {
            var account = context.CreateNew<Account>();
            account.LoginName = "Recv";
            var character = context.CreateNew<Character>();
            (character.Name, character.CharacterClass) = ("Recv", this._world.Class);
            account.Characters.Add(character);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        (this._sender, this._views) = await this._world.EnterAsync().ConfigureAwait(false);
    }

    /// <summary>Disposes the sender player.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync() => await this._sender.DisposeAsync().ConfigureAwait(false);

    /// <summary>A Vietnamese title under 60 UTF-16 chars but over 60 UTF-8 bytes is rejected before saving.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LetterSendRejectsVietnameseTitleOverSixtyUtf8BytesAsync()
    {
        // 30 x 'ệ' = 30 UTF-16 chars, 90 UTF-8 bytes (> 60 byte wire field).
        var overTitle = new string('ệ', 30);
        Assert.That(overTitle.Length, Is.LessThan(60));
        Assert.That(Encoding.UTF8.GetByteCount(overTitle), Is.EqualTo(90));

        await new LetterSendAction().SendLetterAsync(this._sender, "Recv", "ok", overTitle, 0, 0, 1).ConfigureAwait(false);
        var logs = this._views.TakeLog();
        Assert.That(logs.Any(x => x.Contains(nameof(LetterSendSuccess.TryAgain), StringComparison.Ordinal)), Is.True);
        Assert.That(this._world.Servers.TakeLog().Any(x => x.StartsWith("ForwardLetterAsync", StringComparison.Ordinal)), Is.False);
    }

    /// <summary>Exact 60-byte Vietnamese title succeeds while 61-byte title is rejected.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LetterSendHonorsExactSixtyByteUtf8BoundaryAsync()
    {
        // 20 x 'ệ' = exactly 60 UTF-8 bytes.
        var exactTitle = new string('ệ', 20);
        Assert.That(Encoding.UTF8.GetByteCount(exactTitle), Is.EqualTo(60));

        await new LetterSendAction().SendLetterAsync(this._sender, "Recv", "Tiếng Việt có dấu đ Đ ệ ộ ữ 😀", exactTitle, 0, 0, 2).ConfigureAwait(false);
        Assert.That(this._world.Servers.TakeLog().Count(x => x.StartsWith("ForwardLetterAsync", StringComparison.Ordinal)), Is.EqualTo(1));

        // 20 x 'ệ' + 'a' = 61 UTF-8 bytes -> rejected.
        var oneOver = exactTitle + "a";
        Assert.That(Encoding.UTF8.GetByteCount(oneOver), Is.EqualTo(61));
        await new LetterSendAction().SendLetterAsync(this._sender, "Recv", "ok", oneOver, 0, 0, 3).ConfigureAwait(false);
        Assert.That(this._world.Servers.TakeLog().Any(x => x.StartsWith("ForwardLetterAsync", StringComparison.Ordinal)), Is.False);
    }

    /// <summary>A 4-byte emoji message exceeding 1000 UTF-8 bytes is rejected even when UTF-16 length is below 1000.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LetterSendRejectsEmojiBodyOverOneThousandUtf8BytesAsync()
    {
        // 251 emojis = 502 UTF-16 chars, 1004 UTF-8 bytes (> 1000).
        var overBody = string.Concat(Enumerable.Repeat("😀", 251));
        Assert.That(overBody.Length, Is.LessThan(1000));
        Assert.That(Encoding.UTF8.GetByteCount(overBody), Is.EqualTo(1004));

        await new LetterSendAction().SendLetterAsync(this._sender, "Recv", overBody, "Hi", 0, 0, 4).ConfigureAwait(false);
        Assert.That(this._world.Servers.TakeLog().Any(x => x.StartsWith("ForwardLetterAsync", StringComparison.Ordinal)), Is.False);

        // 250 emojis = exactly 1000 UTF-8 bytes -> accepted.
        var exactBody = string.Concat(Enumerable.Repeat("😀", 250));
        Assert.That(Encoding.UTF8.GetByteCount(exactBody), Is.EqualTo(1000));
        await new LetterSendAction().SendLetterAsync(this._sender, "Recv", exactBody, "Hi", 0, 0, 5).ConfigureAwait(false);
        Assert.That(this._world.Servers.TakeLog().Count(x => x.StartsWith("ForwardLetterAsync", StringComparison.Ordinal)), Is.EqualTo(1));
    }
}
