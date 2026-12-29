// <copyright file="LoginAndCharacterHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Globalization;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Xor;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the packets with which a player logs in and out, and those about characters.</summary>
[TestFixture]
internal class LoginAndCharacterHandlerTests : HandlerTestBase
{
    /// <summary>Lets every account in.</summary>
    [SetUp]
    public void SetUpLogin()
    {
        this.World.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => true;
        ProtocolKeyStore.Configure(new Keys());
        ClientVersionResolver.Register("10404"u8.ToArray(), SeasonSix);
        ClientVersionResolver.Register("20404"u8.ToArray(), Extended);
        ClientVersionResolver.Register("09704"u8.ToArray(), Classic);
    }

    /// <summary>Forgets the keys of the test.</summary>
    [TearDown]
    public void TearDownKeys() => ProtocolKeyStore.Reset();

    /// <summary>VP-LOGIN-01 to 06: the length decides how long the password is and where the version is.</summary>
    /// <param name="header">The header.</param>
    /// <param name="length">The length of the packet.</param>
    /// <param name="version">The version which the client sends.</param>
    /// <param name="season">The season which the server takes.</param>
    /// <param name="isIn">Whether the player is logged in.</param>
    [TestCase(0xC3, 60, "20404", 106, true)]
    [TestCase(0xC3, 61, "09704", 0, true)]
    [TestCase(0xC3, 60, "99999", 6, true)]
    [TestCase(0xC3, 59, "20404", 106, true)]
    [TestCase(0xC3, 50, "20404", 106, true)]
    [TestCase(0xC3, 49, "20404", 6, true)]
    [TestCase(0xC3, 48, "075", 6, true)]
    [TestCase(0xC3, 47, "20404", 0, false)]
    [TestCase(0xC3, 4, "", 0, false)]
    [TestCase(0xC1, 60, "20404", 0, false)]
    public async Task LoginAsync(byte header, int length, string version, int season, bool isIn)
    {
        // Only the long packet has a place for the whole password.
        var password = length >= 60 ? "a long password 1234" : "short 1234";
        await this.ConnectAsync(password).ConfigureAwait(false);
        await this.Connection.ReceiveAsync(MakeLogin(header, length, "hero01", password, version)).ConfigureAwait(false);
        Assert.That((this.Player.Account?.LoginName, this.Player.PlayerState.CurrentState), Is.EqualTo(isIn ? ("hero01", PlayerState.Authenticated) : ((string?)null, PlayerState.LoginScreen)));
        Assert.That((int)this.Player.ClientVersion.Season, Is.EqualTo(season));
        Assert.That(this.Problems, Has.Count.EqualTo(header == 0xC1 ? 1 : 0));
        this.Problems.Clear();
        Assert.That(this.Connection.TakePackets().Select(x => Convert.ToHexString(x)), Is.EqualTo(isIn ? new[] { "C105F10101" } : []));
    }

    /// <summary>A wrong password is answered, and the version of the client is known from then on.</summary>
    [Test]
    public async Task WrongPasswordAsync()
    {
        await this.ConnectAsync("right").ConfigureAwait(false);
        for (var i = 0; i < 12; i++)
        {
            await this.Connection.ReceiveAsync(MakeLogin(0xC3, 60, "hero01", "wrong", "20404")).ConfigureAwait(false);
        }

        Assert.That(this.Player.Account, Is.Null);
        Assert.That(this.Player.ClientVersion, Is.EqualTo(Extended));
        Assert.That(this.Connection.TakePackets(), Has.Count.InRange(10, 11), "Too many logins at once are ignored.");
    }

    /// <summary>VP-DISC-01 and 02: only leaving the game ends the connection.</summary>
    /// <param name="type">What the player wants.</param>
    /// <param name="isConnected">Whether the connection stays.</param>
    /// <param name="state">The state afterwards.</param>
    [TestCase(0, false, "Finished")]
    [TestCase(1, true, "Authenticated")]
    [TestCase(2, true, "EnteredWorld")]
    public async Task LogoutAsync(int type, bool isConnected, string state)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.SendAsync($"C1 F1 02 {type:X2}").ConfigureAwait(false);
        this.ExpectProblem();
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        await this.SendAsync("C3 F1 02").ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));

        var packets = await this.SendAsync($"C3 F1 02 {type:X2}").ConfigureAwait(false);
        Assert.That(packets[^1], Is.EqualTo(Hex($"C3 05 F1 02 {type:X2}")));
        Assert.That((this.Connection.Connected, this.Player.PlayerState.CurrentState.Name), Is.EqualTo((isConnected, state)));
    }

    /// <summary>VP-DISC-03: a client which has found a cheat leaves, and it's logged.</summary>
    [Test]
    public async Task CheatAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That((await this.SendAsync("C3 F1 03 01 02").ConfigureAwait(false))[^1], Is.EqualTo(Hex("C3 05 F1 02 00")));
        this.ExpectProblem();
        Assert.That(this.Connection.Connected, Is.False);
    }

    /// <summary>VP-DISC-04 and 05: who asks for the list too often is told so. Without the first list, the connection ends.</summary>
    /// <param name="isFirst">Whether the player has no list yet.</param>
    /// <param name="language">The language of the server.</param>
    [TestCase(true, "en")]
    [TestCase(false, "en")]
    [TestCase(false, "vi")]
    public async Task ListAsync(bool isFirst, string language)
    {
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        for (var i = 0; i < 6; i++)
        {
            await this.Connection.ReceiveAsync(0xC1, 5, 0xF3, 0, 0).ConfigureAwait(false);
        }

        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.CharacterSelection));
        Assert.That(this.Connection.TakePackets().Count(x => CodeOf(x) == "F3" && x[3] == 0), Is.EqualTo(6));
        if (isFirst)
        {
            await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        }

        PlayerMessage.Culture = CultureInfo.GetCultureInfo(language);
        try
        {
            await this.Connection.ReceiveAsync(0xC1, 4, 0xF3, 0).ConfigureAwait(false);
        }
        finally
        {
            PlayerMessage.Culture = null;
        }

        var packet = this.Connection.TakePackets().Single();
        Assert.That(this.Connection.Connected, Is.Not.EqualTo(isFirst));
        if (isFirst)
        {
            Assert.That(packet, Is.EqualTo(Hex("C3 05 F1 02 02")));
        }
        else
        {
            Assert.That(CodeOf(packet), Is.EqualTo("0D"));
            Assert.That(System.Text.Encoding.UTF8.GetString(packet), Does.Contain(language == "vi" ? "danh sách nhân vật" : "list of characters"));
        }
    }

    /// <summary>The class of a new character is in the upper bits.</summary>
    [Test]
    public async Task CreateAsync()
    {
        await this.SelectAsync().ConfigureAwait(false);
        this.World.Class.Number = 16;
        this.World.Class.CanGetCreated = true;
        this.World.Class.HomeMap = this.World.FirstMap.Definition;
        var gate = PlayerWorld.Gate(this.World.FirstMap, 100, 100, 100, 100);
        gate.IsSpawnGate = true;
        this.World.FirstMap.Definition.ExitGates.Add(gate);
        this.World.Configuration.MaximumCharactersPerAccount = 5;
        this.World.Configuration.CharacterClasses.Remove(this.World.Class);
        this.World.Configuration.CharacterClasses.Add(this.World.Class);
        await this.SendAsync($"C1 F3 01 {Text("NewHero", 10)}").ConfigureAwait(false);
        Assert.That(this.Account.Characters, Has.Count.EqualTo(1));
        await this.SendAsync($"C1 F3 01 {Text("NewHero", 10)} 40").ConfigureAwait(false);
        Assert.That(this.Account.Characters.Last().Name, Is.EqualTo("NewHero"));
        for (var i = 0; i < 12; i++)
        {
            await this.Connection.ReceiveAsync(Hex($"C1 0F F3 01 {Text("NewHero", 10)} 40")).ConfigureAwait(false);
        }

        Assert.That(this.Connection.TakePackets().Count(x => CodeOf(x) == "F3"), Is.InRange(7, 9), "Too many of them are ignored.");
    }

    /// <summary>A character is only deleted with the security code of the account, which has seven to twenty characters.</summary>
    /// <param name="code">What the client sends.</param>
    /// <param name="length">The length of its field.</param>
    /// <param name="isDeleted">Whether the character is deleted.</param>
    [TestCase("1234567", 7, true)]
    [TestCase("1234567", 20, true)]
    [TestCase("1234568", 7, false)]
    [TestCase("123456", 6, false)]
    public async Task DeleteAsync(string code, int length, bool isDeleted)
    {
        this.Account.SecurityCode = "1234567";
        this.Character.Name = "Hero";
        await this.SelectAsync().ConfigureAwait(false);
        await this.SendAsync($"C1 F3 02 {Text("Hero", 10)} {Text(code, length)}").ConfigureAwait(false);
        Assert.That(this.Account.Characters, Has.Count.EqualTo(isDeleted ? 0 : 1));
    }

    /// <summary>VP-DISC-07: only an own character can be selected. The one which was marked before is known.</summary>
    /// <param name="name">The name.</param>
    /// <param name="isIn">Whether it enters the world.</param>
    [TestCase("Hero", true)]
    [TestCase("Other", false)]
    public async Task SelectAsync(string name, bool isIn)
    {
        this.Character.Name = "Hero";
        await this.SelectAsync().ConfigureAwait(false);
        Assert.That(await this.SendAsync($"C1 F3 15 {Text("Hero", 9)}").ConfigureAwait(false), Is.Empty);
        Assert.That((await this.SendAsync($"C1 F3 15 {Text("Hero", 10)}").ConfigureAwait(false)).Select(CodeOf), Is.EqualTo(new[] { "F3" }));
        await this.SendAsync($"C1 F3 03 {Text(name, 9)}").ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.CharacterSelection));
        await this.SendAsync($"C1 F3 03 {Text(name, 10)}").ConfigureAwait(false);
        Assert.That((this.Player.SelectedCharacter == this.Character, this.Connection.Connected), Is.EqualTo((isIn, isIn)));
        this.Problems.Clear();
    }

    /// <summary>What a character changes in the world.</summary>
    [Test]
    public async Task ChangesAsync()
    {
        this.SetStat(Stats.BaseAgility, 20);
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition { Id = Guid.NewGuid(), Attribute = ModelBuilder.Stored(Stats.BaseAgility), IncreasableByPlayer = true });
        this.Character.LevelUpPoints = 2;
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.SendAsync("C1 F3 06").ConfigureAwait(false);
        Assert.That(this.Character.LevelUpPoints, Is.EqualTo(2));
        await this.SendAsync("C1 F3 06 01").ConfigureAwait(false);
        Assert.That((this.Character.LevelUpPoints, this.Player.Attributes![Stats.BaseAgility]), Is.EqualTo((1, 21f)));
        await this.SendAsync("C1 F3 06 05").ConfigureAwait(false);
        Assert.That(this.Problems, Is.Empty);

        await this.SendAsync("C1 F3 30 01 02 03").ConfigureAwait(false);
        Assert.That(this.Character.KeyConfiguration, Is.EqualTo(new byte[] { 1, 2, 3 }));
        await this.SendAsync("C1 F3 52 01 00 00").ConfigureAwait(false);
        await this.SendAsync("C1 F3 52 0101 00 00").ConfigureAwait(false);
        this.Problems.Clear();
    }

    /// <summary>The client says when it has loaded the next map.</summary>
    [Test]
    public async Task ReadyAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.Player.WarpToAsync(PlayerWorld.Gate(this.World.SecondMap, 60, 60, 60, 60)).ConfigureAwait(false);
        Assert.That(this.Player.CurrentMap, Is.Null);
        await this.SendAsync("C1 F3 12").ConfigureAwait(false);
        Assert.That(this.Player.CurrentMap, Is.SameAs(this.World.SecondMap));
    }

    private static byte[] MakeLogin(byte header, int length, string name, string password, string version)
    {
        var result = new byte[length];
        (result[0], result[1], result[2], result[3]) = (header, (byte)length, 0xF1, 1);
        var passwordLength = length >= 60 ? 20 : 10;
        Write(name, 4, 10, true);
        Write(password, 14, passwordLength, true);
        Write(version, length >= 60 ? 38 : 28, 5, false);
        return result;

        void Write(string text, int offset, int size, bool isHidden)
        {
            if (offset + size > length)
            {
                return;
            }

            var field = result.AsSpan(offset, size);
            System.Text.Encoding.UTF8.GetBytes(text).CopyTo(field);
            if (isHidden)
            {
                new Xor3Encryptor().Encrypt(field);
            }
        }
    }

    private async Task SelectAsync()
    {
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await this.Player.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }
    }

    /// <summary>Stores an account, and brings the client, whose version isn't known yet, to the login.</summary>
    private async Task ConnectAsync(string password)
    {
        using (var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration))
        {
            var account = context.CreateNew<Account>();
            (account.LoginName, account.PasswordHash) = ("hero01", BCrypt.Net.BCrypt.HashPassword(password, 4));
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        this.Player.Account = null;
        this.Player.ClientVersion = Classic;
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        this.Connection.TakePackets();
    }

    /// <summary>Keys which only this test has.</summary>
    /// <summary>Invented keys, which no game uses.</summary>
    internal sealed class Keys : IProtocolKeyProvider
    {
        /// <inheritdoc />
        public byte[] Xor3Keys => [0x11, 0x22, 0x33];

        /// <inheritdoc />
        public byte[] Xor32Key => [.. Enumerable.Range(0, 32).Select(x => (byte)(3 + (7 * x)))];

        /// <inheritdoc />
        public byte[] PreSeason6Xor32Key => [.. Enumerable.Range(0, 32).Select(x => (byte)(85 + (7 * x)))];

        /// <inheritdoc />
        public uint[] SimpleModulusServerDecryptKey => [65537, 65539, 65543, 65551, 30841, 24146, 28497, 47468, 4660, 9029, 13398, 17767];

        /// <inheritdoc />
        public uint[] SimpleModulusClientDecryptKey => [65537, 65539, 65543, 65551, 30841, 24146, 28497, 47468, 4660, 9029, 13398, 17767];

        /// <inheritdoc />
        public uint[] SimpleModulusServerEncryptKey => [65537, 65539, 65543, 65551, 17, 19, 23, 29, 4660, 9029, 13398, 17767];

        /// <inheritdoc />
        public uint[] SimpleModulusClientEncryptKey => [65537, 65539, 65543, 65551, 17, 19, 23, 29, 4660, 9029, 13398, 17767];

        /// <inheritdoc />
        public uint[] FileKeyMask => [.. Enumerable.Range(1, 16).Select(x => (uint)x)];
    }
}
