// <copyright file="LuckyNumberPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Tests for <see cref="LuckyNumberPlugIn"/>.</summary>
[TestFixture]
internal sealed class LuckyNumberPlugInTests : GameContextTestBase
{
    [Test]
    public async Task LuckyNumber_PickDrawAwardsExactAndLastDigitAndQueuesJewelsAsync()
    {
        var store = new InMemoryStore();
        var plugIn = new LuckyNumberPlugIn
        {
            Configuration = new LuckyNumberConfiguration
            {
                FileName = "mem",
                TimeZoneId = "UTC",
                DrawTime = "20:00",
                MinNumber = 0,
                MaxNumber = 99,
                MaxPicksPerAccountPerDay = 1,
                EntryCostZen = 1000,
                ExactMatchCoins = 100,
                ExactMatchJewelCount = 2,
                EnableLastDigitPrize = true,
                LastDigitCoins = 15,
            },
            StateStore = store,
        };

        Assert.That(typeof(LuckyNumberPlugIn).GUID, Is.EqualTo(Guid.Parse("2B8F7E31-1D94-4C05-B87E-442A691E73D0")));
        Assert.That(plugIn, Is.InstanceOf<IDisabledByDefault>());

        var views1 = new LuckyViews(new PlayerViews());
        var views2 = new LuckyViews(new PlayerViews());
        this.World.Configuration.MaximumInventoryMoney = int.MaxValue;
        var p1 = new Player(this.Game, views1);
        var p2 = new Player(this.Game, views2);
        await this.EnterAsync(p1, "Lucky1").ConfigureAwait(false);
        await this.EnterAsync(p2, "Lucky2").ConfigureAwait(false);
        p1.Account!.LoginName = "acc1";
        p2.Account!.LoginName = "acc2";
        p1.TryAddMoney(5000);
        p2.TryAddMoney(5000);

        var t19 = new DateTime(2026, 12, 28, 19, 0, 0, DateTimeKind.Utc);
        if (t19 > this.World.Clock.UtcNow)
        {
            this.World.Clock.Advance((t19 - this.World.Clock.UtcNow).TotalMilliseconds);
        }

        Assert.That(await plugIn.SubmitPickAsync(p1, 42).ConfigureAwait(false), Is.True);
        Assert.That(await plugIn.SubmitPickAsync(p1, 43).ConfigureAwait(false), Is.False);
        Assert.That(p1.Money, Is.EqualTo(4000));
        Assert.That(await plugIn.SubmitPickAsync(p2, 52).ConfigureAwait(false), Is.True);

        this.World.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds);
        plugIn.Configuration.DrawTime = this.World.Clock.UtcNow.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);

        var state = store.Read<LuckyNumberState>("mem", LuckyNumberPlugIn.SectionKey)!;
        Assert.That(state.RecentDraws, Has.Count.EqualTo(1));
        Assert.That(state.RecentDraws[0].PickCount, Is.EqualTo(2));
        Assert.That(state.PicksByAccount, Is.Empty);

        await plugIn.SendStateAsync(p1, requested: true).ConfigureAwait(false);
        var json = JsonNode.Parse(views1.Payloads.Last().Json)!.AsObject();
        Assert.That(json["v"]?.GetValue<int>(), Is.EqualTo(1));
        Assert.That(json["recentDraws"]?.AsArray(), Has.Count.EqualTo(1));
    }

    private sealed class LuckyViews(PlayerViews inner) : ICustomPlugInContainer<IViewPlugIn>, IHnmoLuckyNumberViewPlugIn
    {
        public List<(string Json, bool Requested)> Payloads { get; } = [];

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
            => this as T ?? inner.GetPlugIn<T>();

        public ValueTask ShowLuckyNumberAsync(string json, bool requested)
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
