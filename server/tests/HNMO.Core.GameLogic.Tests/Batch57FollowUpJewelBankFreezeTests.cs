// <copyright file="Batch57FollowUpJewelBankFreezeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Reflection;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using Microsoft.Extensions.Logging;

/// <summary>Verifies <see cref="JewelBankPlugIn"/> logs errors when persisting an account freeze fails and retries until durable.</summary>
[TestFixture]
internal sealed class Batch57FollowUpJewelBankFreezeTests : GameContextTestBase
{
    /// <summary>When StateStore fails during FreezeAccount, LogError is emitted, the account remains frozen in memory, and RetryPendingFreezes persists it once recovered.</summary>
    [Test]
    public void FreezeAccountLogsErrorAndRetriesUntilPersisted()
    {
        var stateStore = new FlakyStateStore { FailUpdates = true };
        var logger = new RecordingLogger();
        const string fileName = "jb-freeze-retry.json";
        var cfg = new JewelBankConfiguration { FileName = fileName };
        var bank = new JewelBankPlugIn
        {
            Configuration = cfg,
            StateStore = stateStore,
            Logger = logger,
        };

        var freezeMethod = typeof(JewelBankPlugIn).GetMethod("FreezeAccount", BindingFlags.Instance | BindingFlags.NonPublic)!;
        freezeMethod.Invoke(bank, ["FrozenUser", "deposit", "bless", 1, false, 0, "op-1", DateTime.UtcNow, logger]);

        Assert.Multiple(() =>
        {
            Assert.That(bank.IsAccountFrozen("FrozenUser"), Is.True, "Account must stay frozen in memory immediately.");
            Assert.That(bank.PendingFreezeWriteCount, Is.EqualTo(1));
            Assert.That(logger.Errors, Has.Count.EqualTo(1), "Persistence failure must be logged as LogError.");
            Assert.That(stateStore.Read<JewelBankPlugIn.JewelBankState>(fileName, JewelBankPlugIn.SectionKey), Is.Null);
        });

        // Still failing -> retry keeps entry queued and logs again.
        Assert.Multiple(() =>
        {
            Assert.That(bank.RetryPendingFreezes(), Is.Zero);
            Assert.That(bank.PendingFreezeWriteCount, Is.EqualTo(1));
            Assert.That(logger.Errors, Has.Count.EqualTo(2));
        });

        // Recover store -> retry persists freeze durably and clears queue so a restart still sees the freeze.
        stateStore.FailUpdates = false;
        Assert.Multiple(() =>
        {
            Assert.That(bank.RetryPendingFreezes(), Is.EqualTo(1));
            Assert.That(bank.PendingFreezeWriteCount, Is.Zero);
        });

        var restarted = new JewelBankPlugIn { Configuration = cfg, StateStore = stateStore };
        Assert.That(restarted.IsAccountFrozen("FrozenUser"), Is.True, "Freeze must survive restart after retry succeeds.");
    }

    private sealed class FlakyStateStore : IHnmoStateStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };

        private readonly Dictionary<(string File, string Section), string> _raw = [];

        public bool FailUpdates { get; set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            var key = (fileName ?? string.Empty, sectionKey);
            return this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            if (this.FailUpdates)
            {
                throw new IOException("simulated unreachable state store");
            }

            var key = (fileName ?? string.Empty, sectionKey);
            var existing = this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
            var next = mutator(existing);
            this._raw[key] = JsonSerializer.Serialize(next, Options);
            return next;
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Errors { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
            {
                this.Errors.Add(formatter(state, exception));
            }
        }
    }
}
