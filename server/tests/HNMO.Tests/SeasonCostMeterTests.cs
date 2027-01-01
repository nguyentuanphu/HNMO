// <copyright file="SeasonCostMeterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using HNMO.Interfaces;

/// <summary>Unit tests for <see cref="SeasonCostMeter"/>.</summary>
[TestFixture]
[NonParallelizable]
public sealed class SeasonCostMeterTests
{
    [SetUp]
    public void SetUp() => SeasonCostMeter.ResetForTests();

    [TearDown]
    public void TearDown() => SeasonCostMeter.ResetForTests();

    [Test]
    public void ComputeRates_CalculatesExactPerSecondValuesAndIgnoresNonPositiveInputs()
    {
        SeasonCostMeter.RecordBytesIn(-10);
        SeasonCostMeter.RecordBytesOut(0);
        SeasonCostMeter.RecordBotTicks(-5);

        var start = new SeasonCostRawSnapshot(
            TimestampTicks: 1000,
            BytesIn: 0,
            BytesOut: 0,
            BotTicks: 0,
            MonsterTicks: 0,
            PlayerTicks: 0,
            DbSaveTicks: 0);

        var oneSecond = Stopwatch.Frequency;
        var after = new SeasonCostRawSnapshot(
            TimestampTicks: 1000 + (2 * oneSecond),
            BytesIn: 4096,
            BytesOut: 8192,
            BotTicks: oneSecond,          // 1000 ms across 2s = 500 ms/s
            MonsterTicks: oneSecond / 2,  // 500 ms across 2s = 250 ms/s
            PlayerTicks: oneSecond / 4,   // 250 ms across 2s = 125 ms/s
            DbSaveTicks: oneSecond / 10); // 100 ms across 2s = 50 ms/s

        var rates = SeasonCostMeter.ComputeRates(start, after);
        Assert.Multiple(() =>
        {
            Assert.That(rates.BytesInPerSec, Is.EqualTo(2048));
            Assert.That(rates.BytesOutPerSec, Is.EqualTo(4096));
            Assert.That(rates.BotMsPerSec, Is.EqualTo(500.0).Within(0.1));
            Assert.That(rates.MonsterMsPerSec, Is.EqualTo(250.0).Within(0.1));
            Assert.That(rates.PlayerMsPerSec, Is.EqualTo(125.0).Within(0.1));
            Assert.That(rates.DbSaveMsPerSec, Is.EqualTo(50.0).Within(0.1));
        });

        Assert.That(SeasonCostMeter.ComputeRates(after, start), Is.EqualTo(default(SeasonCostRates)));
    }

    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void ConcurrentRecording_IsThreadSafeAndMeasuresAllCounters(string realm)
    {
        var previous = Environment.GetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, realm);
        try
        {
            var before = SeasonCostMeter.Snapshot();
            Parallel.For(0, 1000, i =>
            {
                SeasonCostMeter.RecordBytesIn(10);
                SeasonCostMeter.RecordBytesOut(20);
                SeasonCostMeter.RecordBotTicks(1);
                SeasonCostMeter.RecordMonsterTicks(2);
                SeasonCostMeter.RecordPlayerTicks(3);
                SeasonCostMeter.RecordDbSaveTicks(4);
            });
            var after = SeasonCostMeter.Snapshot();

            Assert.Multiple(() =>
            {
                Assert.That(after.BytesIn - before.BytesIn, Is.EqualTo(10_000));
                Assert.That(after.BytesOut - before.BytesOut, Is.EqualTo(20_000));
                Assert.That(after.BotTicks - before.BotTicks, Is.EqualTo(1_000));
                Assert.That(after.MonsterTicks - before.MonsterTicks, Is.EqualTo(2_000));
                Assert.That(after.PlayerTicks - before.PlayerTicks, Is.EqualTo(3_000));
                Assert.That(after.DbSaveTicks - before.DbSaveTicks, Is.EqualTo(4_000));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, previous);
        }
    }
}
