// <copyright file="Batch69PersistenceAndWiringTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Tests Batch #69: bot-store and Castle Siege skill switch settings survive restarts.</summary>
[TestFixture]
internal sealed class Batch69PersistenceAndWiringTests : ActionTestBase
{
    /// <summary>Bot store settings persist to state store and reload identically in a new service instance.</summary>
    [Test]
    public void BotStoreSettingsSurviveRestart()
    {
        var store = new MemoryStore();
        var first = new BotStoreService(store, new BotStoreConfiguration { FileName = "bots.json" });
        first.Configuration.Enabled = true;
        first.Configuration.NormalDailyAccountCap = 9;
        first.Configuration.TimeZoneId = "UTC";
        first.SaveConfiguration();

        var restarted = new BotStoreService(store, new BotStoreConfiguration { FileName = "bots.json" });
        Assert.Multiple(() =>
        {
            Assert.That(restarted.Configuration.Enabled, Is.True);
            Assert.That(restarted.Configuration.NormalDailyAccountCap, Is.EqualTo(9));
            Assert.That(restarted.Configuration.TimeZoneId, Is.EqualTo("UTC"));
        });
    }

    /// <summary>Castle Siege skill switch toggle persists across context reconfiguration.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CastleSiegeSkillSwitchSurvivesRestartAsync()
    {
        var store = new MemoryStore();
        CastleSiegeSkillSwitch.ConfigurePersistence(this.World, store, "siege.json");
        await CastleSiegeSkillSwitch.SetAllowOnOrdinaryMapsAsync(this.World, true).ConfigureAwait(false);

        var restartedWorld = new HNMO.GameLogic.Tests.Players.PlayerWorld();
        CastleSiegeSkillSwitch.ConfigurePersistence(restartedWorld, store, "siege.json");
        Assert.That(CastleSiegeSkillSwitch.GetConfiguredAllowOnOrdinaryMaps(restartedWorld), Is.True);
    }

    private sealed class MemoryStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._items.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            var key = $"{fileName}:{sectionKey}";
            var next = updater(this._items.TryGetValue(key, out var v) ? v as T : null);
            this._items[key] = next;
            return next;
        }
    }
}
