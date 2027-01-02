// <copyright file="ReleasedHostData.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Data of a host of version 1.0.9 which is easy to lose in an update, as that version wrote it: purchases which wait in
/// the cash shop storage with their content as text in the gift message, a setting with a fraction, the locks of
/// accounts and items, and an account with several vault pages. <see cref="DescribeAsync"/> reads it back the way the game does, so a migration which passes has
/// not only kept the rows, but also what they mean. The locks have the same keys in every season and say something else in
/// each.
/// </summary>
internal static class ReleasedHostData
{
    /// <summary>The message of a gift whose sender typed something which looks like saved data.</summary>
    internal const string TypedMessage = """{"Kind":"a text of a player","n":[1,2]} ✓""";

    /// <summary>The message of an old gift, typed by its sender; it was never valid data.</summary>
    internal const string TypedBrokenMessage = """{"a": [1, 2""";

    /// <summary>The items of group 14 in the vault pages; the same slot is used in several pages. The level is higher in later seasons.</summary>
    private static readonly (int Page, int Item, int Number, int Level, int Slot)[] VaultItems = [(0, 40, 13, 0, 0), (0, 41, 14, 1, 1), (1, 42, 13, 2, 0), (2, 43, 16, 3, 0), (2, 44, 13, 4, 7), (4, 45, 14, 5, 0)];

    /// <summary>The time at which the data is looked at.</summary>
    private static readonly DateTime Now = new(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Gets the seasons, in the order of their numbers in the identifiers.</summary>
    internal static IReadOnlyList<string> Seasons { get; } = ["s6", "s9", "arena"];

    /// <summary>The identifier of a row of a season.</summary>
    /// <param name="season">The season.</param>
    /// <param name="number">The number of the row.</param>
    /// <returns>The identifier.</returns>
    internal static Guid Id(string season, int number)
        => new($"0{Seasons.ToList().IndexOf(season) + 1}000000-0000-4000-8000-{number.ToString("D12", CultureInfo.InvariantCulture)}");

    /// <summary>The text which version 1.0.9 saves as gift message: 3 jewels (14, 13) for 77 coins.</summary>
    /// <param name="storageItem">The identifier of the waiting purchase.</param>
    /// <param name="message">The message of the sender, already as JSON.</param>
    /// <returns>The text.</returns>
    internal static string Content(Guid storageItem, string message)
        => $$"""{"Kind":"cash-shop-bought-product-v1","StorageItemId":"{{storageItem}}","ItemGroup":14,"ItemNumber":13,"ItemLevel":0,"Quantity":3,"Duration":"00:00:00","Price":77,"Message":{{message}}}""";

    /// <summary>The rows of a season.</summary>
    /// <param name="season">The season.</param>
    /// <returns>The statements; they need the test accounts and the cash shop of the initial data.</returns>
    internal static string Sql(string season)
    {
        var n = Seasons.ToList().IndexOf(season) + 1;
        Guid Row(int number) => Id(season, number);
        var purchases = new (int Number, bool IsGift, string? Message)[]
        {
            (1, false, Content(Row(1), "null")),
            (2, true, Content(Row(2), "\"Ch\\u00FAc m\\u1EEBng\"")),
            (3, true, Content(Row(3), "\"{\\u0022Kind\\u0022:\\u0022a text of a player\\u0022,\\u0022n\\u0022:[1,2]} \\u2713\"")),
            (4, true, TypedBrokenMessage),
            (5, true, Content(Row(5), "\"Hello\"")[..150]),
            (6, false, null),
        };
        var items = VaultItems.Select(i => $"('{Row(i.Item)}'::uuid, '{Row(30 + i.Page)}'::uuid, {i.Number}, {i.Level + n}, {i.Slot})");
        var values = string.Join(",\n", purchases.Select(p => $"('{Row(p.Number)}'::uuid, {p.IsGift}, {(p.Message is null ? "NULL" : $"$text${p.Message}$text$")})"));
        return $$"""
            INSERT INTO data."CashShopStorageItem" ("Id", "AccountId", "ProductSequence", "PriceSequence", "IsGift", "GiftSenderName", "GiftMessage", "AddedAt")
                SELECT v.id, a."Id", p."ProductSequence", p."PriceSequence", v.gift, CASE WHEN v.gift THEN 'Sender' ELSE '' END, v.message, '2026-12-20T09:00:00Z'
                FROM (VALUES {{values}}) v(id, gift, message), data."Account" a,
                    (SELECT "ProductSequence", "PriceSequence" FROM config."CashShopProduct" WHERE "ItemDefinitionId" IS NOT NULL ORDER BY "PriceSequence", "ProductSequence" LIMIT 1) p
                WHERE a."LoginName" = 'test1';
            UPDATE config."PlugInConfiguration" SET "CustomConfiguration" = regexp_replace("CustomConfiguration", '("MuunEvoPointMultiplier": *)1(\.0)?', '\1{{n}}.5')
                WHERE "TypeId" = '{{typeof(SeasonNineSystemsPlugIn).GUID}}';
            INSERT INTO data."ItemStorage" ("Id", "Money") VALUES ('{{Row(30)}}', {{1000 + n}}), ('{{Row(31)}}', {{1100 + n}}), ('{{Row(32)}}', {{1200 + n}}), ('{{Row(34)}}', {{1400 + n}});
            UPDATE data."Account" SET "VaultId" = '{{Row(31)}}' WHERE "LoginName" = 'test2';
            INSERT INTO data."Item" ("Id", "ItemStorageId", "DefinitionId", "ItemSlot", "Durability", "Level", "HasSkill", "SocketCount")
                SELECT v.id, v.storage, d."Id", v.slot, 1, v.level, false, 0
                FROM (VALUES {{string.Join(", ", items)}}) v(id, storage, number, level, slot) JOIN config."ItemDefinition" d ON d."Group" = 14 AND d."Number" = v.number;
            INSERT INTO data."ItemOptionLink" ("Id", "ItemOptionId", "ItemId", "Level", "Index")
                SELECT '{{Row(50)}}', (SELECT "Id" FROM config."IncreasableItemOption" ORDER BY "Id" LIMIT 1), '{{Row(42)}}', {{n}}, 0;
            INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES
                ('accountSafety.account', 'test1', '{"Logins":[],"Baseline":{"AtUtc":"2026-12-01T00:00:00Z","Address":"home-{{season}}","Source":"game","Success":true},"Trades":[],"Locks":[{"ItemId":"{{Row(11)}}","Description":"Sword {{season}}","Character":"Hero{{n}}","LockedAtUtc":"2026-12-20T10:00:00Z","UnlockAtUtc":null}],"WrongTries":{{n}},"LockedOutUntilUtc":null,"PinChangedAtUtc":"2026-12-1{{n}}T08:00:00Z"}', now()),
                ('accountSafety.account', 'only-{{season}}', '{"Logins":[],"Baseline":null,"Trades":[],"Locks":[],"WrongTries":0,"LockedOutUntilUtc":"2026-12-2{{n + 1}}T12:00:00Z","PinChangedAtUtc":null}', now()),
                ('accountSafety.login', 'test1|0639000000000000000|{{season}}', '{"AtUtc":"2026-12-19T00:00:00Z","Address":"away-{{season}}","Source":"game","Success":true}', now()),
                ('playerStore.pendingSale', '{{Row(21):N}}', '{"operationId":"{{Row(21)}}","receiptReference":"sale","sellerGrantReference":"grant","buyerAccountId":"{{Row(22)}}","buyerCharacterId":"{{Row(23)}}","buyerLogin":"test2","buyerCharacterName":"Buyer{{n}}","sellerAccountId":"{{Row(24)}}","sellerCharacterId":"{{Id("s6", 25)}}","sellerLogin":"test1","sellerCharacterName":"Hero{{n}}","itemId":"{{Row(26)}}","itemSerial":null,"itemSlot":210,"coinType":0,"price":{{100 * n}},"createdAtUtc":"2026-12-20T11:00:00Z","state":1,"heldStorageId":"{{Row(27)}}"}', now()),
                ('playerStore.pendingLock', 'item:{{Row(26):N}}', '{"operationId":"{{Row(21)}}","createdAtUtc":"2026-12-20T11:00:00Z"}', now()),
                ('playerStore.pendingLock', 'slot:{{Id("s6", 25):N}}:210', '{"operationId":"{{Row(21)}}","createdAtUtc":"2026-12-20T11:00:00Z"}', now()),
                ('multiVault.account', 'test2', '{"activeVaultIndex":1,"purchasedExtraVaults":3,"storageIds":{"0":"{{Row(30)}}","1":"{{Row(31)}}","2":"{{Row(32)}}","3":"{{Row(33)}}","4":"{{Row(34)}}"},"unconfirmedPages":[3,4],"pendingPurchases":[]}', now()),
                ('multiVault.storage', 'test2:3', '{"money":{{3000 + n}},"items":[{"group":14,"number":16,"level":{{n}},"durability":1,"hasSkill":false,"socketCount":0,"slot":5,"options":[]}]}', now());
            """;
    }

    /// <summary>What the game has to read from the rows of a season.</summary>
    /// <param name="season">The season.</param>
    /// <param name="catalog">What the product of the purchases is in the catalog: purchases without a readable content deliver it.</param>
    /// <returns>The lines, as <see cref="DescribeAsync"/> writes them.</returns>
    internal static IReadOnlyList<string> Expected(string season, string catalog)
    {
        var n = Seasons.ToList().IndexOf(season) + 1;
        return
        [
            $"purchase {Id(season, 1)}: message '', delivers 14/13+0 x3",
            $"purchase {Id(season, 2)}: message 'Chúc mừng', delivers 14/13+0 x3",
            $"purchase {Id(season, 3)}: message '{TypedMessage}', delivers 14/13+0 x3",
            $"purchase {Id(season, 4)}: message '{TypedBrokenMessage}', delivers {catalog}",
            $"purchase {Id(season, 5)}: message '', delivers {catalog}",
            $"purchase {Id(season, 6)}: message '', delivers {catalog}",
            $"multiplier {n}.5",
            $"account test1: item {Id(season, 11)} (Sword {season}, Hero{n}) locked, wrong tries {n}, locked out until never, password changed 2026-12-1{n} 08:00, home-{season}",
            $"account only-{season}: wrong tries 0, locked out until 2026-12-2{n + 1} 12:00, password changed never, ",
            $"sale {Id(season, 21)}: item {Id(season, 26)} in slot 210 for {100 * n} WCoinC, Hero{n} to Buyer{n}, AwaitingDelivery, kept in {Id(season, 27)}, seller held True",
            $"lock item:{Id(season, 26):N} of {Id(season, 21)}",
            $"lock slot:{Id("s6", 25):N}:210 of {Id(season, 21)}",
            "vault test2: page 1 open and noted as open, 3 bought, not confirmed: 3 4",
            $"vault test2 page 0 {Id(season, 30)}: {1000 + n} Zen, {Id(season, 40)} 14/13+{n} in slot 0, {Id(season, 41)} 14/14+{1 + n} in slot 1",
            $"vault test2 page 1 {Id(season, 31)}: {1100 + n} Zen, {Id(season, 42)} 14/13+{2 + n} in slot 0 with option {n}",
            $"vault test2 page 2 {Id(season, 32)}: {1200 + n} Zen, {Id(season, 43)} 14/16+{3 + n} in slot 0, {Id(season, 44)} 14/13+{4 + n} in slot 7",
            $"vault test2 page 3 {Id(season, 33)}: never saved",
            $"vault test2 page 4 {Id(season, 34)}: {1400 + n} Zen, {Id(season, 45)} 14/14+{5 + n} in slot 0",
            $"older vault page test2:3: {3000 + n} Zen, 14/16+{n} in slot 5",
        ];
    }

    /// <summary>What the player of the account with several vault pages sees in each of them. The third one is restored from its older form.</summary>
    /// <param name="season">The season.</param>
    /// <returns>The pages in their order.</returns>
    internal static IReadOnlyList<string> ExpectedPages(string season)
    {
        var n = Seasons.ToList().IndexOf(season) + 1;
        return
        [
            $"{1000 + n} Zen: 14/13+{n} in slot 0, 14/14+{1 + n} in slot 1",
            $"{1100 + n} Zen: 14/13+{2 + n} in slot 0",
            $"{1200 + n} Zen: 14/16+{3 + n} in slot 0, 14/13+{4 + n} in slot 7",
            $"{3000 + n} Zen: 14/16+{n} in slot 5",
            $"{1400 + n} Zen: 14/14+{5 + n} in slot 0",
        ];
    }

    /// <summary>What the product of the purchases is in the catalog.</summary>
    /// <param name="connection">The connection string of the database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The product, as in <see cref="DescribeAsync"/>.</returns>
    internal static async Task<string> DescribeCatalogAsync(string connection, CancellationToken cancellationToken)
        => await ReadAsync(
            connection,
            """SELECT i."Group" || '/' || i."Number" || '+' || p."ItemLevel" || ' x' || p."Quantity" FROM config."CashShopProduct" p JOIN config."ItemDefinition" i ON i."Id" = p."ItemDefinitionId" ORDER BY p."PriceSequence", p."ProductSequence" LIMIT 1""",
            cancellationToken).ConfigureAwait(false);

    /// <summary>Reads the data with the classes of the game.</summary>
    /// <param name="connection">The connection string of the database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>One line for each purchase, setting, account, sale and lock; they compare as a set.</returns>
    internal static async Task<IReadOnlyList<string>> DescribeAsync(string connection, CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        using (ConnectionConfigurator.UseTemporarily(new HostDataUpgradePostgresTests.OneDatabaseSettingProvider(connection)))
        {
            var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            using var dataSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
            var configuration = (GameConfiguration)await dataSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
            using var players = provider.CreateNewTypedContext(typeof(CashShopStorageItem), false, configuration);
            foreach (var purchase in await players.GetAsync<CashShopStorageItem>(cancellationToken).ConfigureAwait(false))
            {
                var product = CashShopBoughtProduct.GetProduct(purchase, configuration);
                lines.Add(Text($"purchase {purchase.Id}: message '{CashShopBoughtProduct.GetGiftMessage(purchase)}', delivers {product?.ItemDefinition?.Group}/{product?.ItemDefinition?.Number}+{product?.ItemLevel} x{product?.Quantity}"));
            }

            var settings = configuration.PlugInConfigurations.Single(p => p.TypeId == typeof(SeasonNineSystemsPlugIn).GUID).GetConfiguration<SeasonNineSystemsConfiguration>(new ByDataSourceReferenceHandler(dataSource));
            lines.Add(Text($"multiplier {settings?.MuunEvoPointMultiplier}"));
            await DescribeVaultPagesAsync(provider, configuration, new PostgresHnmoPlayerStateRowBackend(connection), lines).ConfigureAwait(false);
        }

        var backend = new PostgresHnmoPlayerStateRowBackend(connection);
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        HnmoPlayerStateRowStoreRegistry.ConfigurePostgresFactory(_ => backend);
        try
        {
            var store = new AccountSafetyStore(Path.Combine(Path.GetTempPath(), $"hnmo-safety-{Guid.NewGuid():N}.json"));
            var engine = new AccountSafetyEngine(new AccountSafetyConfiguration(), store, () => true);
            foreach (var login in backend.LoadAll("accountSafety.account").Select(row => row.ScopeId))
            {
                var locks = string.Concat(engine.Locks(login, Now).Select(l => $"item {l.ItemId} ({l.Description}, {l.Character}) {(engine.IsLocked(login, l.ItemId, Now) ? "locked" : "free")}, "));
                lines.Add(Text($"account {login}: {locks}wrong tries {store.Find(login)?.WrongTries}, locked out until {Time(engine.LockedOutUntil(login, Now))}, password changed {Time(engine.PinChangedAt(login))}, {store.Find(login)?.Baseline?.Address}"));
            }

            foreach (var sale in PlayerStorePendingSaleStore.ListAll())
            {
                lines.Add(Text($"sale {sale.OperationId}: item {sale.ItemId} in slot {sale.ItemSlot} for {sale.Price} {sale.CoinType}, {sale.SellerCharacterName} to {sale.BuyerCharacterName}, {sale.State}, kept in {sale.HeldStorageId}, seller held {PlayerStorePendingSaleStore.HasPendingForCharacter(sale.SellerCharacterId)}"));
            }

            foreach (var row in backend.LoadAll(PlayerStorePendingSaleStore.LockFeatureKey))
            {
                using var owner = JsonDocument.Parse(row.PayloadJson);
                lines.Add($"lock {row.ScopeId} of {owner.RootElement.GetProperty("operationId").GetGuid()}");
            }
        }
        finally
        {
            HnmoPlayerStateRowStoreRegistry.ResetForTests();
        }

        return lines;

        static string Text(FormattableString text) => FormattableString.Invariant(text);
        static string Time(DateTime? time) => time?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "never";
    }

    /// <summary>
    /// Saves the settings of the plug-in again, as the admin panel does, without a change of them.
    /// </summary>
    /// <param name="connection">The connection string of the database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The saved text.</returns>
    internal static async Task<string> SaveSettingsAgainAsync(string connection, CancellationToken cancellationToken)
    {
        using (ConnectionConfigurator.UseTemporarily(new HostDataUpgradePostgresTests.OneDatabaseSettingProvider(connection)))
        {
            using var dataSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, new PersistenceContextProvider(NullLoggerFactory.Instance, null));
            var configuration = (GameConfiguration)await dataSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
            var context = await dataSource.GetContextAsync(cancellationToken).ConfigureAwait(false);
            var references = new ByDataSourceReferenceHandler(dataSource);
            var plugIn = configuration.PlugInConfigurations.Single(p => p.TypeId == typeof(SeasonNineSystemsPlugIn).GUID);
            var settings = plugIn.GetConfiguration<SeasonNineSystemsConfiguration>(references)!;
            plugIn.SetConfiguration(settings, references);
            plugIn.CustomConfiguration += Environment.NewLine; // So that it's written although nothing changed.
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return await ReadAsync(connection, $"""SELECT "CustomConfiguration" FROM config."PlugInConfiguration" WHERE "TypeId" = '{typeof(SeasonNineSystemsPlugIn).GUID}'""", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Starts the server's upkeep of waiting purchases, as at the first start of a version.</summary>
    /// <param name="connection">The connection string of the database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of purchases which got their content.</returns>
    internal static async Task<int> StartCashShopAsync(string connection, CancellationToken cancellationToken)
    {
        using (ConnectionConfigurator.UseTemporarily(new HostDataUpgradePostgresTests.OneDatabaseSettingProvider(connection)))
        {
            var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            using var context = provider.CreateNewContext();
            var configuration = (await context.GetAsync<GameConfiguration>(cancellationToken).ConfigureAwait(false)).Single();
            return await CashShopWaitingPurchases.SaveContentsAsync(provider, configuration, NullLogger.Instance, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task DescribeVaultPagesAsync(PersistenceContextProvider provider, GameConfiguration configuration, IHnmoPlayerStateRowBackend backend, List<string> lines)
    {
        // The names of the saved text are the ones of the classes, with a small first letter.
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        foreach (var row in backend.LoadAll(MultiVaultPlugIn.AccountFeatureKey))
        {
            var state = JsonSerializer.Deserialize<MultiVaultAccountState>(row.PayloadJson, options)!;
            using var context = provider.CreateNewPlayerContext(configuration);
            var account = await context.GetAccountByLoginNameAsync(row.ScopeId).ConfigureAwait(false);
            var open = state.StorageIds.Where(page => page.Value == account?.Vault?.GetId()).Select(page => page.Key);
            lines.Add($"vault {row.ScopeId}: page {string.Join(' ', open)} open and {(open.SequenceEqual([state.ActiveVaultIndex]) ? string.Empty : "not ")}noted as open, {state.PurchasedExtraVaults} bought, not confirmed: {string.Join(' ', state.UnconfirmedPages.Order())}");
            foreach (var (page, id) in state.StorageIds)
            {
                var storage = await context.GetByIdAsync<ItemStorage>(id).ConfigureAwait(false);
                var items = storage?.Items.OrderBy(item => item.ItemSlot).ThenBy(item => item.GetId()).Select(item =>
                    $", {item.GetId()} {item.Definition?.Group}/{item.Definition?.Number}+{item.Level} in slot {item.ItemSlot}{string.Concat(item.ItemOptions.Select(option => $" with option {option.Level}"))}");
                lines.Add($"vault {row.ScopeId} page {page} {id}: {(storage is null ? "never saved" : $"{storage.Money} Zen{string.Concat(items!)}")}");
            }
        }

        foreach (var row in backend.LoadAll(MultiVaultPlugIn.StorageFeatureKey))
        {
            var page = JsonSerializer.Deserialize<MultiVaultStorageSnapshot>(row.PayloadJson, options)!;
            lines.Add($"older vault page {row.ScopeId}: {page.Money} Zen{string.Concat(page.Items.Select(item => $", {item.Group}/{item.Number}+{item.Level} in slot {item.Slot}"))}");
        }
    }

    private static async Task<string> ReadAsync(string connection, string sql, CancellationToken cancellationToken)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, db);
        return (string)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }
}
