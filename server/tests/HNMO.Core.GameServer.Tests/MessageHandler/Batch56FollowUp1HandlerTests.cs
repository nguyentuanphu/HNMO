// <copyright file="Batch56FollowUp1HandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.Tests.RemoteView;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies F5:52 Arena shop handler reports points refunded only when the refund actually succeeded (EN + VI).</summary>
[TestFixture]
internal sealed class Batch56FollowUp1HandlerTests : HandlerTestBase
{
    /// <summary>When save fails cleanly and refund succeeds, EN/VI message reports refunded; when refund cannot be persisted, message reports pending without claiming refunded.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaShopBuyMessageClaimsRefundedOnlyWhenRefundSucceededAsync()
    {
        this.World.Realm = RealmKind.SeasonSix;
        var blessDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsActive = true };
        this.World.Configuration.Items.Add(blessDef);
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "MsgRefundCheck";
        this.Player.Account.LanguageIsoCode = "en";

        var store = new ControlledStateStore();
        var service = new ArenaBattleService(store, "f5-msg-refund.json");
        service.RankingStore.AddPoints("MsgRefundCheck", "MsgRefundCheck", 150, "reward", ArenaMode.Duel1v1, "m1", this.World.Clock.UtcNow);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerAttackRestrictionPlugIn>(new ArenaTeamRulesPlugIn(service));
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new ArenaShopPlugIn());

        var handler = new HnmoArenaTravelRequestHandlerPlugIn();

        // 1) Save fails cleanly & refund succeeds -> EN says "refunded".
        var originalStore = SetPersistenceStore(this.Player, () => ValueTask.FromResult<bool?>(false));
        try
        {
            using var doc = await this.SendArenaShopBuyAsync(handler).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("points refunded"));
                Assert.That(doc.RootElement.GetProperty("shop").GetProperty("points").GetInt32(), Is.EqualTo(150));
            });

            // 2) Save fails AND refund update fails -> EN must NOT claim "points refunded"; pending record stays open.
            store.FailOnUpdateNumber = store.UpdateCount + 2; // 1st = reserve (succeeds), 2nd = refund (fails)
            using var pendingEn = await this.SendArenaShopBuyAsync(handler).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                var msg = pendingEn.RootElement.GetProperty("message").GetString() ?? string.Empty;
                Assert.That(msg, Does.Not.Contain("points refunded"));
                Assert.That(msg, Does.Contain("held for automatic refund"));
                Assert.That(store.Read<ArenaRankingState>("f5-msg-refund.json", ArenaRankingStore.SectionKey)!.PendingPurchases, Has.Count.EqualTo(1));
            });

            // 3) Same pending case in Vietnamese -> must NOT say "đã hoàn điểm".
            var viAccount = this.Player.Account;
            viAccount.LanguageIsoCode = "vi";
            this.Player.Account = viAccount;
            store.FailOnUpdateNumber = store.UpdateCount + 2;
            using var pendingVi = await this.SendArenaShopBuyAsync(handler).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                var msg = pendingVi.RootElement.GetProperty("message").GetString() ?? string.Empty;
                Assert.That(msg, Does.Not.Contain("đã hoàn điểm"));
                Assert.That(msg, Does.Contain("hoàn lại tự động"));
            });
        }
        finally
        {
            SetPersistenceStore(this.Player, originalStore);
            this.Problems.Clear();
        }
    }

    private static Func<ValueTask<bool?>> SetPersistenceStore(Player player, Func<ValueTask<bool?>> storeCallback)
    {
        var persistence = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;
        var storeProp = typeof(PlayerPersistence).GetProperty("Store", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        var previous = (Func<ValueTask<bool?>>)storeProp.GetValue(persistence)!;
        storeProp.SetValue(persistence, storeCallback);
        return previous;
    }

    private async Task<JsonDocument> SendArenaShopBuyAsync(HnmoArenaTravelRequestHandlerPlugIn handler)
    {
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x06, 0xF5, 0x52, HnmoArenaTravelRequestHandlerPlugIn.ActionShopBuy, 0 }).ConfigureAwait(false);
        var frame = this.Connection.TakePackets().First(f => f[3] == 0xF5 && f[4] == 0x53);
        return JsonDocument.Parse(Encoding.UTF8.GetString(frame[5..]).TrimEnd('\0'));
    }

    private sealed class ControlledStateStore : IHnmoStateStore
    {
        private readonly Dictionary<(string File, string Section), object> _data = [];

        public int UpdateCount { get; private set; }

        public int? FailOnUpdateNumber { get; set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue((fileName ?? string.Empty, sectionKey), out var value) ? (T)value : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            this.UpdateCount++;
            if (this.FailOnUpdateNumber == this.UpdateCount)
            {
                throw new IOException("simulated refund write failure");
            }

            var key = (fileName ?? string.Empty, sectionKey);
            var existing = this._data.TryGetValue(key, out var raw) ? (T)raw : null;
            var next = update(existing);
            this._data[key] = next;
            return next;
        }
    }
}
