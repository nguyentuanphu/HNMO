// <copyright file="BotAccountTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services.BotAccounts;

using System.Diagnostics;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Packets.ServerToClient;
using Microsoft.Extensions.Logging;

/// <summary>
/// The test with real accounts: four of them go through the game port, move items and zen in every way in which something
/// could get lost, and what they saw is compared with what is saved.
/// </summary>
public sealed partial class BotAccountTest
{
    private const uint VaultZen = 300_000;
    private const uint TradeZen = 200_000;
    private static readonly TimeSpan SaveTime = TimeSpan.FromSeconds(30);

    private readonly BotAccountStore _store;
    private readonly GameConfiguration _configuration;
    private readonly int _connectServerPort;
    private readonly ILogger _logger;
    private readonly Player[] _players = [new(), new(), new(), new()];
    private readonly List<BotAccountStepResult> _results = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="BotAccountTest"/> class.
    /// </summary>
    /// <param name="store">Makes and removes the accounts.</param>
    /// <param name="configuration">The game settings.</param>
    /// <param name="connectServerPort">The port of the connect server.</param>
    /// <param name="logger">The log of the server.</param>
    internal BotAccountTest(BotAccountStore store, GameConfiguration configuration, int connectServerPort, ILogger logger)
    {
        this._store = store;
        this._configuration = configuration;
        this._connectServerPort = connectServerPort;
        this._logger = logger;
    }

    /// <summary>Gets a value indicating whether it goes on.</summary>
    public bool IsRunning { get; private set; } = true;

    /// <summary>Gets a value indicating whether every part went well.</summary>
    public bool IsGood => !this.IsRunning && this.Results.All(r => r.IsGood == true) && this.Results.Count == (int)BotAccountStep.RemoveAccounts + 1;

    /// <summary>Gets the parts which were done until now.</summary>
    public IReadOnlyList<BotAccountStepResult> Results
    {
        get
        {
            lock (this._results)
            {
                return [.. this._results];
            }
        }
    }

    private static (string English, string Vietnamese)? Nothing => null;

    /// <summary>
    /// Goes through all parts. The accounts are removed in every case.
    /// </summary>
    /// <param name="cancellationToken">Ends it early.</param>
    /// <returns>The task.</returns>
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            _ = await this.DoAsync(BotAccountStep.MakeAccounts, this.MakeAccountsAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.SignIn, this.SignInAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.Vault, this.UseVaultAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.Trade, this.TradeAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.Mix, this.MixAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.Party, this.MakePartyAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.Jewel, this.UseJewelAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.Store, this.UseStoreAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.CashShop, this.UseCashShopAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.Guild, this.MakeGuildAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.Quest, this.DoQuestsAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.LogOut, this.LogOutAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.ComeBack, this.ComeBackAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.LeaveGuild, this.LeaveGuildAsync, cancellationToken).ConfigureAwait(false)
                && await this.DoAsync(BotAccountStep.LostConnection, this.LoseConnectionAsync, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            foreach (var player in this._players)
            {
                await player.LeaveAsync().ConfigureAwait(false);
            }

            await this.DoAsync(BotAccountStep.RemoveAccounts, this.RemoveAccountsAsync, CancellationToken.None).ConfigureAwait(false);
            this.IsRunning = false;
        }
    }

    private static BotAccountItem Find(BotAccountClient client, byte group, ushort number, ItemStorageKind storage = ItemStorageKind.Inventory)
        => client.GetItems(storage).FirstOrDefault(i => i.Group == group && i.Number == number)
           ?? throw new BotAccountTestException($"The item {group}:{number} is gone.", $"Món đồ {group}:{number} đã mất.");

    private static void Require(bool condition, string english, string vietnamese)
    {
        if (!condition)
        {
            throw new BotAccountTestException(english, vietnamese);
        }
    }

    private async Task<bool> DoAsync(BotAccountStep step, Func<CancellationToken, Task<(string English, string Vietnamese)?>> action, CancellationToken cancellationToken)
    {
        lock (this._results)
        {
            this._results.Add(new(step, null, TimeSpan.Zero));
        }

        var start = Stopwatch.GetTimestamp();
        BotAccountStepResult result;
        try
        {
            var text = await action(cancellationToken).ConfigureAwait(false);
            result = new(step, true, Stopwatch.GetElapsedTime(start), text?.English, text?.Vietnamese);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result = new(step, false, Stopwatch.GetElapsedTime(start), "Stopped early.", "Đã dừng sớm.");
        }
        catch (BotAccountTestException ex)
        {
            this._logger.LogWarning("Test with real accounts, {Step}: {Message}", step, ex.Message);
            result = new(step, false, Stopwatch.GetElapsedTime(start), ex.Message, ex.Vietnamese);
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Test with real accounts, {Step}: unexpected error.", step);
            result = new(step, false, Stopwatch.GetElapsedTime(start), $"Unexpected error: {ex.Message}", $"Lỗi không ngờ tới: {ex.Message}");
        }

        lock (this._results)
        {
            this._results[^1] = result;
        }

        return result.IsGood == true;
    }

    private async Task<(string English, string Vietnamese)?> MakeAccountsAsync(CancellationToken cancellationToken)
    {
        // What an earlier test left behind goes first.
        await this._store.RemoveAllAsync(this._configuration, cancellationToken).ConfigureAwait(false);
        this._quests = BotAccountStore.FindQuests(this._configuration);
        var accounts = await this._store.CreateAsync(this._configuration, this._players.Length, cancellationToken, this._quests).ConfigureAwait(false);
        for (var i = 0; i < this._players.Length; i++)
        {
            this._players[i].Account = accounts[i];
            this._players[i].Saved = await this._store.ReadAsync(this._configuration, accounts[i], cancellationToken).ConfigureAwait(false);
        }

        return Nothing;
    }

    private async Task<(string English, string Vietnamese)?> SignInAsync(CancellationToken cancellationToken)
    {
        foreach (var player in this._players)
        {
            await this.EnterAsync(player, cancellationToken).ConfigureAwait(false);
        }

        return Nothing;
    }

    private async Task<(string English, string Vietnamese)?> UseVaultAsync(CancellationToken cancellationToken)
    {
        var client = this._players[0].Client!;
        await client.TalkAsync(BotAccountStore.VaultKeeper, NpcWindowResponse.NpcWindow.VaultStorage, cancellationToken).ConfigureAwait(false);
        await client.MoveAsync(Find(client, 13, 8), ItemStorageKind.Inventory, ItemStorageKind.Vault, cancellationToken).ConfigureAwait(false);
        await client.MoveVaultMoneyAsync(VaultMoveMoneyRequest.VaultMoneyMoveDirection.InventoryToVault, VaultZen, cancellationToken).ConfigureAwait(false);
        await client.CloseVaultAsync(cancellationToken).ConfigureAwait(false);
        this._players[0].HasSeenVault = true;
        return Nothing;
    }

    private async Task<(string English, string Vietnamese)?> TradeAsync(CancellationToken cancellationToken)
    {
        var (first, second) = (this._players[0].Client!, this._players[1].Client!);
        var (firstMoney, secondMoney) = (first.Money, second.Money);
        await first.OpenTradeAsync(second, this._players[1].Account!.CharacterName, cancellationToken).ConfigureAwait(false);
        await first.OfferAsync(second, Find(first, 14, 13), TradeZen, cancellationToken).ConfigureAwait(false);
        await second.OfferAsync(first, Find(second, 14, 14), 0, cancellationToken).ConfigureAwait(false);
        await first.FinishTradeAsync(second, cancellationToken).ConfigureAwait(false);

        Require(Count(first, 13) == 0 && Count(first, 14) == 2, "The first player doesn't have the right items after the trade.", "Người thứ nhất không có đúng đồ sau giao dịch.");
        Require(Count(second, 13) == 2 && Count(second, 14) == 0, "The second player doesn't have the right items after the trade.", "Người thứ hai không có đúng đồ sau giao dịch.");
        Require(first.Money == firstMoney - TradeZen && second.Money == secondMoney + TradeZen, "The zen isn't right after the trade.", "Số zen sau giao dịch không đúng.");
        return Nothing;

        // A stack counts with all its pieces.
        static int Count(BotAccountClient client, ushort jewel) => client.GetItems().Where(i => i.Group == 14 && i.Number == jewel).Sum(i => Math.Max((int)i.Durability, 1));
    }

    private async Task<(string English, string Vietnamese)?> MixAsync(CancellationToken cancellationToken)
    {
        var client = this._players[1].Client!;
        var money = client.Money;
        await client.TalkAsync(BotAccountStore.ChaosGoblin, NpcWindowResponse.NpcWindow.ChaosMachine, cancellationToken).ConfigureAwait(false);
        foreach (var (group, number) in ((byte, ushort)[])[(14, 17), (14, 18), (12, 15)])
        {
            await client.MoveAsync(Find(client, group, number), ItemStorageKind.Inventory, ItemStorageKind.ChaosMachine, cancellationToken).ConfigureAwait(false);
        }

        var result = await client.MixAsync(BotAccountStore.TicketMix, cancellationToken).ConfigureAwait(false);
        Require(
            result is ItemCraftingResult.CraftingResult.Success or ItemCraftingResult.CraftingResult.Failed,
            $"The machine didn't mix: {result}.",
            $"Máy ép đồ không chạy: {result}.");
        Require(client.Money < money, "The mix took no zen.", "Ép đồ mà không trừ zen.");
        return result == ItemCraftingResult.CraftingResult.Success
            ? ("The mix gave the ticket.", "Ép được vé.")
            : ("The mix failed, as it may by chance; the items are used up.", "Ép không thành do may rủi, đồ đã dùng hết như bình thường.");
    }

    private async Task<(string English, string Vietnamese)?> LogOutAsync(CancellationToken cancellationToken)
    {
        foreach (var player in this._players)
        {
            await this.LeaveAndCompareAsync(player, cancellationToken).ConfigureAwait(false);
        }

        return Nothing;
    }

    private async Task<(string English, string Vietnamese)?> ComeBackAsync(CancellationToken cancellationToken)
    {
        foreach (var player in this._players)
        {
            await this.EnterAsync(player, cancellationToken).ConfigureAwait(false);
        }

        var client = this._players[0].Client!;
        await client.TalkAsync(BotAccountStore.VaultKeeper, NpcWindowResponse.NpcWindow.VaultStorage, cancellationToken).ConfigureAwait(false);
        this._players[0].HasSeenVault = true;
        Require(client.VaultMoney == VaultZen, "The zen of the vault isn't right.", "Số zen trong kho không đúng.");
        await client.MoveAsync(Find(client, 13, 8, ItemStorageKind.Vault), ItemStorageKind.Vault, ItemStorageKind.Inventory, cancellationToken).ConfigureAwait(false);
        await client.MoveVaultMoneyAsync(VaultMoveMoneyRequest.VaultMoneyMoveDirection.VaultToInventory, VaultZen, cancellationToken).ConfigureAwait(false);
        await client.CloseVaultAsync(cancellationToken).ConfigureAwait(false);
        return Nothing;
    }

    private async Task<(string English, string Vietnamese)?> LoseConnectionAsync(CancellationToken cancellationToken)
    {
        var (first, second) = (this._players[0].Client!, this._players[1].Client!);
        var (firstBefore, secondBefore) = (this._players[0].Look(), this._players[1].Look());
        await first.OpenTradeAsync(second, this._players[1].Account!.CharacterName, cancellationToken).ConfigureAwait(false);
        await first.OfferAsync(second, Find(first, 13, 8), TradeZen, cancellationToken).ConfigureAwait(false);
        await second.OfferAsync(first, Find(second, 13, 8), TradeZen, cancellationToken).ConfigureAwait(false);

        await this._players[0].LeaveAsync().ConfigureAwait(false);
        await second.WaitForTradeEndAsync(TradeFinished.TradeResult.Cancelled, cancellationToken).ConfigureAwait(false);
        await this.WaitUntilSavedAsync(this._players[0], firstBefore, cancellationToken).ConfigureAwait(false);

        await second.LogOutAsync(cancellationToken).ConfigureAwait(false);
        this._players[1].Client = null;
        await this.WaitUntilSavedAsync(this._players[1], secondBefore, cancellationToken).ConfigureAwait(false);
        foreach (var player in this._players.Skip(2))
        {
            await this.LeaveAndCompareAsync(player, cancellationToken).ConfigureAwait(false);
        }

        // The items must be there for the game, too.
        foreach (var player in this._players)
        {
            await this.EnterAsync(player, cancellationToken).ConfigureAwait(false);
            await this.LeaveAndCompareAsync(player, cancellationToken).ConfigureAwait(false);
        }

        return Nothing;
    }

    private async Task<(string English, string Vietnamese)?> RemoveAccountsAsync(CancellationToken cancellationToken)
    {
        var left = await this._store.RemoveAllAsync(this._configuration, cancellationToken).ConfigureAwait(false);
        Require(
            left == 0,
            $"{left} test accounts are still there. They are removed at the next test or the next start of the server.",
            $"Còn {left} tài khoản thử chưa xoá được. Lần thử sau hoặc lần mở máy chủ sau sẽ xoá.");
        return Nothing;
    }

    /// <summary>Signs a player in; it has to see exactly what is saved.</summary>
    private async Task EnterAsync(Player player, CancellationToken cancellationToken)
    {
        var end = DateTime.UtcNow + SaveTime;
        while (true)
        {
            var client = await BotAccountClient.ConnectAsync(this._connectServerPort, cancellationToken).ConfigureAwait(false);
            player.Client = client;
            if (await client.TryEnterAsync(player.Account!.LoginName, player.Account.Password, player.Account.CharacterName, cancellationToken).ConfigureAwait(false))
            {
                break;
            }

            await player.LeaveAsync().ConfigureAwait(false);
            Require(DateTime.UtcNow < end, "The account stays signed in after it left.", "Tài khoản vẫn bị coi là đang trong game sau khi đã thoát.");
            await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
        }

        player.HasSeenVault = false;

        // Gifts for new characters may come right after the bag, so what is missing counts here, not what is new.
        await player.Client!.SettleAsync(cancellationToken).ConfigureAwait(false);
        var missing = player.Saved!.Bag.Except(player.Client.GetItems()).ToList();
        Require(missing.Count == 0, $"The game doesn't show these saved items: {string.Join(", ", missing)}.", $"Game không hiện các món đã lưu này: {string.Join(", ", missing)}.");
        Require(player.Client.Money >= player.Saved.Money, "The game shows less zen than is saved.", "Game hiện ít zen hơn số đã lưu.");
        Require(player.Client.Points == player.Saved.Points, "The game shows other points than are saved.", "Game hiện số điểm khác số đã lưu.");
        await player.Client.WaitForGuildAsync(ToRole(player.Saved.Guild), cancellationToken).ConfigureAwait(false);
    }

    private async Task LeaveAndCompareAsync(Player player, CancellationToken cancellationToken)
    {
        var seen = player.Look();
        await player.Client!.LogOutAsync(cancellationToken).ConfigureAwait(false);
        player.Client = null;
        await this.WaitUntilSavedAsync(player, seen, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The server saves a moment after a player left.</summary>
    private async Task WaitUntilSavedAsync(Player player, BotAccountBelongings expected, CancellationToken cancellationToken)
    {
        var end = DateTime.UtcNow + SaveTime;
        while (true)
        {
            player.Saved = await this._store.ReadAsync(this._configuration, player.Account!, cancellationToken).ConfigureAwait(false);
            var differences = expected.FindDifferences(player.Saved);
            if (differences.Count == 0)
            {
                return;
            }

            var text = string.Join("; ", differences);
            Require(DateTime.UtcNow < end, $"The saved data is different from the game: {text}.", $"Dữ liệu đã lưu khác với trong game: {text}.");
            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class Player
    {
        public BotTestAccount? Account { get; set; }

        public BotAccountClient? Client { get; set; }

        /// <summary>Gets or sets what was saved when it was read the last time.</summary>
        public BotAccountBelongings? Saved { get; set; }

        /// <summary>Gets or sets a value indicating whether it had the vault open since it signed in.</summary>
        public bool HasSeenVault { get; set; }

        /// <summary>Gets what the player sees. The vault is as it was saved, until the player opened it.</summary>
        public BotAccountBelongings Look() => new(
            this.Client!.GetItems(),
            this.Client.Money,
            this.HasSeenVault ? this.Client.GetItems(ItemStorageKind.Vault) : this.Saved!.Vault,
            this.HasSeenVault ? this.Client.VaultMoney : this.Saved!.VaultMoney)
        {
            Points = this.Client.Points,
            Class = this.Client.NewClass ?? this.Saved!.Class,
            Guild = ToPosition(this.Client.GuildRole),
            Coins = this.Client.Coins,
        };

        public async ValueTask LeaveAsync()
        {
            if (this.Client is { } client)
            {
                this.Client = null;
                await client.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
