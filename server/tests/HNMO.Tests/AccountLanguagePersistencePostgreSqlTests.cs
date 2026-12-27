// <copyright file="AccountLanguagePersistencePostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Linq;
using System.Text;
using HNMO.GameLogic;
using HNMO.GameServer.MessageHandler;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Persistence;
using Npgsql;

/// <summary>
/// Real-PostgreSQL verification that updating a connected player's language persists only
/// the account <c>LanguageIsoCode</c> column without flushing unsaved character or item state.
/// Needs <c>HNMO_TEST_POSTGRES</c> (see <see cref="PlayerPostgreSqlTestBase"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class AccountLanguagePersistencePostgreSqlTests : PlayerPostgreSqlTestBase
{
    private ISharedAccountStore? _previousSharedStore;

    /// <summary>Saves and clears the ambient shared store for isolated single-database verification.</summary>
    [SetUp]
    public void SaveSharedStore()
    {
        this._previousSharedStore = SharedAccountStore.Current;
        SharedAccountStore.Current = null;
    }

    /// <summary>Restores the ambient shared store.</summary>
    [TearDown]
    public void RestoreSharedStore() => SharedAccountStore.Current = this._previousSharedStore;

    private static byte[] BuildAccountLanguagePacket(string code)
    {
        var packet = new byte[12];
        packet[0] = 0xC1;
        packet[1] = 12;
        packet[2] = 0xF5;
        packet[3] = HnmoAccountLanguage.SubCode;
        var bytes = Encoding.ASCII.GetBytes(code);
        Array.Copy(bytes, 0, packet, 4, Math.Min(bytes.Length, 8));
        return packet;
    }

    /// <summary>
    /// Verifies against PostgreSQL that applying an account language packet during an active session
    /// state writes only the account language column and leaves unsaved character Zen and items unpersisted.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LanguageUpdatePersistsOnlyLanguageColumnWithoutFlushingCharacterStateAsync()
    {
        var player = await this.LoadAsync("test1").ConfigureAwait(false);
        await using var gameContext = (GameContext)player.GameContext;

        var loginName = player.Account!.LoginName;
        var characterName = player.SelectedCharacter!.Name;
        var initialMoney = player.Money;
        Assert.That(initialMoney, Is.EqualTo(StartMoney));
        var itemRowsBefore = await this.CountRowsAsync("Item").ConfigureAwait(false);

        // Simulate an active session state with unsaved in-memory Zen and item changes.
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false), Is.True);
        player.Money = initialMoney - 12_345;
        var unsavedItem = this.CreateItemWithOption(player);
        Assert.That(await player.Inventory!.AddItemAsync(unsavedItem).ConfigureAwait(false), Is.True);

        var handler = new HnmoAccountLanguageHandlerPlugIn();
        await handler.HandlePacketAsync(player, BuildAccountLanguagePacket("vi")).ConfigureAwait(false);

        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("vi"));
        Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("vi"));
        Assert.That(player.Money, Is.EqualTo(initialMoney - 12_345));

        // Read back from a fresh PostgreSQL context and raw SQL query to prove only LanguageIsoCode persisted.
        using (var verifyContext = this.ContextProvider.CreateNewPlayerContext(this.Configuration))
        {
            var persistedAccount = await verifyContext.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
            Assert.That(persistedAccount, Is.Not.Null);
            Assert.That(persistedAccount!.LanguageIsoCode, Is.EqualTo("vi"));

            var persistedCharacter = persistedAccount.Characters.First(c => c.Name == characterName);
            Assert.That(persistedCharacter.Inventory!.Money, Is.EqualTo(StartMoney));
            Assert.That(persistedCharacter.Inventory.Items, Is.Empty);
        }

        Assert.That(await this.CountRowsAsync("Item").ConfigureAwait(false), Is.EqualTo(itemRowsBefore));

        await using (var conn = new NpgsqlConnection(this.DatabaseConnection))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """SELECT "LanguageIsoCode" FROM data."Account" WHERE "LoginName" = @login;""";
            cmd.Parameters.AddWithValue("login", loginName);
            Assert.That((await cmd.ExecuteScalarAsync().ConfigureAwait(false))?.ToString(), Is.EqualTo("vi"));
        }

        await player.DisposeAsync().ConfigureAwait(false);
    }
}
