// <copyright file="TimetablePlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Tests for <see cref="TimetablePlugIn"/>, <see cref="TimetableEngine"/>, and <see cref="TimetableStore"/>.</summary>
[TestFixture]
internal sealed class TimetablePlugInTests : GameContextTestBase
{
    [Test]
    public async Task Timetable_MergesOverridesComputesActiveWindowAndPushesOnWorldEntryAsync()
    {
        var store = new InMemoryStore();
        TimetableStore.RecordWinner(store, "mem", new TimetableStore.FindGmWinnerEntry
        {
            CharacterName = "Winner1",
            MapName = "Lorencia",
            Coins = 50,
            CoinType = CashShopCoinType.WCoinC,
            Zen = 100_000,
            WonAtUtc = new DateTime(2026, 12, 28, 8, 0, 0, DateTimeKind.Utc),
        });

        var bonus = new BonusEventsPlugIn
        {
            Configuration = new BonusEventsConfiguration
            {
                Enabled = true,
                Events =
                [
                    new BonusEventEntry
                    {
                        Id = "ev1",
                        NameEn = "Gold Hour",
                        NameVi = "Giờ Vàng",
                        StartTimeSydney = "10:00",
                        DurationMinutes = 60,
                    },
                ],
            },
        };
        var plugIn = new TimetablePlugIn
        {
            Configuration = new TimetableConfiguration
            {
                FileName = "mem",
                TimeZoneId = "UTC",
                CustomEntries =
                [
                    new TimetableCustomEntry
                    {
                        Id = "bonus:ev1",
                        Category = "event",
                        NameEn = "Custom Gold",
                        NameVi = "Vàng Tùy Chỉnh",
                        ScheduleTimes = "10:00",
                        DurationMinutes = 45,
                    },
                    new TimetableCustomEntry
                    {
                        Id = "boss-custom",
                        Category = "boss",
                        NameEn = "Custom Boss",
                        NameVi = "Boss Riêng",
                        ScheduleTimes = "12:00",
                        DurationMinutes = 30,
                    },
                ],
            },
            StateStore = store,
        };

        Assert.That(typeof(TimetablePlugIn).GUID, Is.EqualTo(Guid.Parse("B62D3841-904F-4E2A-B7C5-13D904A8E612")));
        Assert.That(plugIn, Is.InstanceOf<IDisabledByDefault>());

        var targetTime = new DateTime(2026, 12, 28, 10, 15, 0, DateTimeKind.Utc);
        this.World.Clock.Advance((targetTime - this.World.Clock.UtcNow).TotalMilliseconds);
        var collected = TimetableEngine.CollectFromContext(this.Game, plugIn.Configuration);
        var snapshotJson = TimetableEngine.BuildSnapshotJson(
            plugIn.Configuration,
            [.. collected, new TimetableCustomEntry { Id = "bonus:ev1", Category = "event", NameEn = "Old", ScheduleTimes = "10:00", DurationMinutes = 60 }],
            TimetableStore.ReadWinners(store, "mem"),
            this.World.Clock.UtcNow);
        var views = new TimetableViews(new PlayerViews());
        var player = new Player(this.Game, views);
        await this.EnterAsync(player, "TimeHero").ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(views.Payloads, Has.Count.EqualTo(1));
        var (_, requested) = views.Payloads[0];
        var json = snapshotJson;
        Assert.That(requested, Is.False);
        foreach (var ch in json)
        {
            Assert.That(ch, Is.LessThan('\x7F'), "Timetable JSON must be plain ASCII.");
        }

        var root = JsonNode.Parse(json)!.AsObject();
        Assert.That(root["v"]?.GetValue<int>(), Is.EqualTo(1));
        Assert.That(root["off"]?.GetValue<bool>(), Is.False);
        Assert.That(root["findGmWinners"]?.AsArray(), Has.Count.EqualTo(1));

        var entries = root["entries"]!.AsArray();
        var ev1 = entries.First(e => e!["id"]?.GetValue<string>() == "bonus:ev1")!;
        Assert.That(ev1["nameEn"]?.GetValue<string>(), Is.EqualTo("Custom Gold"));
        Assert.That(ev1["active"]?.GetValue<bool>(), Is.True);
        Assert.That(ev1["endsAt"]?.GetValue<long>(), Is.Not.Null);

        var customBoss = entries.First(e => e!["id"]?.GetValue<string>() == "boss-custom")!;
        Assert.That(customBoss["active"]?.GetValue<bool>(), Is.False);
        Assert.That(customBoss["nextStart"]?.GetValue<long>(), Is.GreaterThan(root["now"]!.GetValue<long>()));
    }

    private sealed class TimetableViews(PlayerViews inner) : ICustomPlugInContainer<IViewPlugIn>, IHnmoTimetableViewPlugIn
    {
        public List<(string Json, bool Requested)> Payloads { get; } = [];

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
            => this as T ?? inner.GetPlugIn<T>();

        public ValueTask ShowTimetableAsync(string json, bool requested)
        {
            this.Payloads.Add((json, requested));
            return default;
        }
    }

    private sealed class InMemoryStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue(sectionKey, out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[sectionKey] = next;
            return next;
        }
    }
}
