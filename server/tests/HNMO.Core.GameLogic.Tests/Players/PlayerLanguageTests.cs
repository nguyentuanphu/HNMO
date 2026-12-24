// <copyright file="PlayerLanguageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using System.Globalization;
using HNMO.DataModel;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the language in which each player gets the texts.</summary>
[TestFixture]
internal class PlayerLanguageTests : GameContextTestBase
{
    /// <summary>The code of the account gives the language. English and Vietnamese are the only ones with texts.</summary>
    /// <param name="code">The code.</param>
    /// <param name="process">The language of the process.</param>
    /// <param name="expected">The expected language.</param>
    [TestCase("en", "vi", "en")]
    [TestCase("eng", "vi", "en")]
    [TestCase("vi", "en", "vi")]
    [TestCase("VI", "en", "vi")]
    [TestCase("vie", "en", "vi")]
    [TestCase(" vi ", "en", "vi")]
    [TestCase("de", "vi", "en")]
    [TestCase("deu", "vi", "en")]
    [TestCase("", "vi", "vi")]
    [TestCase("", "en", "en")]
    [TestCase("", "de", "en")]
    [TestCase(null, "vi-VN", "vi")]
    [TestCase("??", "vi", "vi")]
    [TestCase("Vietnamese", "en", "en")]
    public void Codes(string? code, string process, string expected)
    {
        using (CultureHelper.SetTemporaryCulture(CultureInfo.GetCultureInfo(process)))
        {
            var player = new Player(this.Game, new PlayerViews()) { Account = Account(code) };
            Assert.That(player.Culture.Name, Is.EqualTo(expected));
        }
    }

    /// <summary>Before the login it's the language of the process. It's taken when the account is set.</summary>
    [Test]
    public void BeforeTheLogin()
    {
        var player = new Player(this.Game, new PlayerViews());
        var account = Account("en");
        using (CultureHelper.SetTemporaryCulture(CultureInfo.GetCultureInfo("vi")))
        {
            Assert.That(player.Culture.Name, Is.EqualTo("vi"));
            player.Account = account;
            Assert.That(player.Culture.Name, Is.EqualTo("en"));
            account.LanguageIsoCode = "vi";
            Assert.That(player.Culture.Name, Is.EqualTo("en"));
            player.Account = null;
            Assert.That(player.Culture.Name, Is.EqualTo("vi"));
        }
    }

    /// <summary>The language only counts while the text is made, also after a mistake.</summary>
    [Test]
    public void OnlyForTheText()
    {
        var before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        var player = new Player(this.Game, new PlayerViews()) { Account = Account("vi") };
        Assert.That(player.GetText(() => $"{CultureInfo.CurrentCulture.Name} {CultureInfo.CurrentUICulture.Name}"), Is.EqualTo("vi vi"));
        Assert.That((CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture), Is.EqualTo(before));
        Assert.That(() => player.GetText<string>(() => throw new InvalidOperationException()), Throws.InvalidOperationException);
        Assert.That((CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture), Is.EqualTo(before));
        Assert.That(player.GetText("yes", "có"), Is.EqualTo("có"));
        player.Account = Account("en");
        Assert.That(player.GetText("yes", "có"), Is.EqualTo("yes"));
    }

    /// <summary>A text to many players is made once for each language. An empty one isn't shown.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ManyPlayersAsync()
    {
        var players = new List<Player>();
        foreach (var code in new[] { "en", "vi", "de", "vi" })
        {
            players.Add(await this.EnterAsync($"P{players.Count}", code).ConfigureAwait(false));
        }

        var count = 0;
        var shown = players.ShowMessage(() => $"{++count} {PlayerMessage.InventoryFull}");
        Assert.That((shown, count), Is.EqualTo((4, 2)));
        await this.PassAsync(1).ConfigureAwait(false);
        Assert.That(players.Select(x => Messages(x).Single()), Is.EqualTo(new[]
        {
            "GoldenCenter: 1 Your inventory is full.",
            "GoldenCenter: 2 Hành trang của bạn đã đầy.",
            "GoldenCenter: 1 Your inventory is full.",
            "GoldenCenter: 2 Hành trang của bạn đã đầy.",
        }));
        Assert.That(players.ShowMessage(() => CultureInfo.CurrentUICulture.Name == "vi" ? string.Empty : "Hello", MessageType.BlueNormal), Is.EqualTo(2));
        await this.PassAsync(1).ConfigureAwait(false);
        Assert.That(players.Select(x => string.Join(' ', Messages(x))), Is.EqualTo(new[] { "BlueNormal: Hello", string.Empty, "BlueNormal: Hello", string.Empty }));
    }

    /// <summary>Names in the data have the language of the reader, too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NamesInTextsAsync()
    {
        var player = await this.EnterAsync("P", "vi").ConfigureAwait(false);
        var name = new LocalizedString("Sword").WithTranslation(CultureInfo.GetCultureInfo("vi"), "Kiếm");
        new[] { player }.ShowMessage(() => string.Format(PlayerMessage.PickupLimitReached, name), MessageType.BlueNormal);
        await this.PassAsync(1).ConfigureAwait(false);
        Assert.That(Messages(player), Is.EqualTo(new[] { "BlueNormal: Bạn không thể mang thêm vật phẩm này: Kiếm" }));
    }

    /// <summary>In a fight each of both reads its own language.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FightAsync()
    {
        var attacker = await this.EnterAsync("Attacker", "vi").ConfigureAwait(false);
        var victim = await this.EnterAsync("Victim", "en").ConfigureAwait(false);
        await victim.TakeHitAsync(new HitResult(new HitInfo(1, 0, 0)), attacker).ConfigureAwait(false);
        await this.PassAsync(1).ConfigureAwait(false);
        Assert.That(Messages(attacker), Is.EqualTo(new[] { "BlueNormal: Attacker đã tấn công. Victim bây giờ được tự vệ." }));
        Assert.That(Messages(victim), Is.EqualTo(new[] { "BlueNormal: Attacker has attacked. Victim may now defend." }));
    }

    private static Model.Account Account(string? code) => new() { Id = Guid.NewGuid(), LoginName = "login", LanguageIsoCode = code! };

    private static string[] Messages(Player player)
        => [.. ((PlayerViews)player.ViewPlugIns).TakeLog().Where(x => x.StartsWith("GoldenCenter", StringComparison.Ordinal) || x.StartsWith("BlueNormal", StringComparison.Ordinal))];

    private async Task<Player> EnterAsync(string name, string code)
    {
        var player = await this.EnterAsync(name).ConfigureAwait(false);
        player.Account = Account(code);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this.PassAsync(1).ConfigureAwait(false);
        Messages(player);
        return player;
    }
}
