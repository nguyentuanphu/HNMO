// <copyright file="SeasonCostMeter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Diagnostics;
using System.Threading;

/// <summary>
/// A raw cumulative snapshot from <see cref="SeasonCostMeter"/>.
/// </summary>
/// <param name="TimestampTicks">Timestamp from <see cref="Stopwatch.GetTimestamp"/>.</param>
/// <param name="BytesIn">Cumulative network bytes received.</param>
/// <param name="BytesOut">Cumulative network bytes sent.</param>
/// <param name="BotTicks">Cumulative <see cref="Stopwatch"/> ticks spent on bot processing.</param>
/// <param name="MonsterTicks">Cumulative <see cref="Stopwatch"/> ticks spent on monster AI/ticks.</param>
/// <param name="PlayerTicks">Cumulative <see cref="Stopwatch"/> ticks spent on player processing.</param>
/// <param name="DbSaveTicks">Cumulative <see cref="Stopwatch"/> ticks spent saving players to the database.</param>
public readonly record struct SeasonCostRawSnapshot(
    long TimestampTicks,
    long BytesIn,
    long BytesOut,
    long BotTicks,
    long MonsterTicks,
    long PlayerTicks,
    long DbSaveTicks);

/// <summary>
/// Measured per-second cost figures between two <see cref="SeasonCostRawSnapshot"/> samples.
/// Every value is strictly measured from atomic counters — never estimated or guessed.
/// </summary>
/// <param name="BytesInPerSec">Measured bytes received per second.</param>
/// <param name="BytesOutPerSec">Measured bytes sent per second.</param>
/// <param name="BotMsPerSec">Measured milliseconds per second spent on bots.</param>
/// <param name="MonsterMsPerSec">Measured milliseconds per second spent on monsters.</param>
/// <param name="PlayerMsPerSec">Measured milliseconds per second spent on players.</param>
/// <param name="DbSaveMsPerSec">Measured milliseconds per second spent saving to the database.</param>
public readonly record struct SeasonCostRates(
    long BytesInPerSec,
    long BytesOutPerSec,
    double BotMsPerSec,
    double MonsterMsPerSec,
    double PlayerMsPerSec,
    double DbSaveMsPerSec);

/// <summary>
/// Low-overhead, always-on atomic counters for measuring what drives CPU, RAM, and network cost per season.
/// Every <c>Record*</c> call is a single <see cref="Interlocked.Add(ref long, long)"/> (~5 ns, zero allocations).
/// </summary>
public static class SeasonCostMeter
{
    private static long _bytesIn;
    private static long _bytesOut;
    private static long _botTicks;
    private static long _monsterTicks;
    private static long _playerTicks;
    private static long _dbSaveTicks;

    /// <summary>Records measured inbound network bytes.</summary>
    /// <param name="bytes">Byte count (non-positive values are ignored).</param>
    public static void RecordBytesIn(long bytes)
    {
        if (bytes > 0)
        {
            Interlocked.Add(ref _bytesIn, bytes);
        }
    }

    /// <summary>Records measured outbound network bytes.</summary>
    /// <param name="bytes">Byte count (non-positive values are ignored).</param>
    public static void RecordBytesOut(long bytes)
    {
        if (bytes > 0)
        {
            Interlocked.Add(ref _bytesOut, bytes);
        }
    }

    /// <summary>Records measured <see cref="Stopwatch"/> ticks spent on bot processing.</summary>
    /// <param name="elapsedTicks">Elapsed ticks from <see cref="Stopwatch.GetTimestamp"/> delta.</param>
    public static void RecordBotTicks(long elapsedTicks)
    {
        if (elapsedTicks > 0)
        {
            Interlocked.Add(ref _botTicks, elapsedTicks);
        }
    }

    /// <summary>Records measured <see cref="Stopwatch"/> ticks spent on monster processing.</summary>
    /// <param name="elapsedTicks">Elapsed ticks from <see cref="Stopwatch.GetTimestamp"/> delta.</param>
    public static void RecordMonsterTicks(long elapsedTicks)
    {
        if (elapsedTicks > 0)
        {
            Interlocked.Add(ref _monsterTicks, elapsedTicks);
        }
    }

    /// <summary>Records measured <see cref="Stopwatch"/> ticks spent on player processing.</summary>
    /// <param name="elapsedTicks">Elapsed ticks from <see cref="Stopwatch.GetTimestamp"/> delta.</param>
    public static void RecordPlayerTicks(long elapsedTicks)
    {
        if (elapsedTicks > 0)
        {
            Interlocked.Add(ref _playerTicks, elapsedTicks);
        }
    }

    /// <summary>Records measured <see cref="Stopwatch"/> ticks spent saving to the database.</summary>
    /// <param name="elapsedTicks">Elapsed ticks from <see cref="Stopwatch.GetTimestamp"/> delta.</param>
    public static void RecordDbSaveTicks(long elapsedTicks)
    {
        if (elapsedTicks > 0)
        {
            Interlocked.Add(ref _dbSaveTicks, elapsedTicks);
        }
    }

    /// <summary>Takes a cumulative snapshot of all counters.</summary>
    /// <returns>The snapshot.</returns>
    public static SeasonCostRawSnapshot Snapshot() => new(
        Stopwatch.GetTimestamp(),
        Volatile.Read(ref _bytesIn),
        Volatile.Read(ref _bytesOut),
        Volatile.Read(ref _botTicks),
        Volatile.Read(ref _monsterTicks),
        Volatile.Read(ref _playerTicks),
        Volatile.Read(ref _dbSaveTicks));

    /// <summary>Computes per-second rates between two snapshots.</summary>
    /// <param name="before">Earlier snapshot.</param>
    /// <param name="after">Later snapshot.</param>
    /// <returns>Measured per-second rates (all zeros when elapsed time is non-positive).</returns>
    public static SeasonCostRates ComputeRates(SeasonCostRawSnapshot before, SeasonCostRawSnapshot after)
    {
        var elapsedTicks = after.TimestampTicks - before.TimestampTicks;
        if (elapsedTicks <= 0)
        {
            return default;
        }

        var elapsedSeconds = (double)elapsedTicks / Stopwatch.Frequency;
        var tickToMs = 1000.0 / Stopwatch.Frequency;

        static long DeltaNonNeg(long end, long start) => end > start ? end - start : 0;

        return new SeasonCostRates(
            BytesInPerSec: (long)Math.Round(DeltaNonNeg(after.BytesIn, before.BytesIn) / elapsedSeconds),
            BytesOutPerSec: (long)Math.Round(DeltaNonNeg(after.BytesOut, before.BytesOut) / elapsedSeconds),
            BotMsPerSec: Math.Round((DeltaNonNeg(after.BotTicks, before.BotTicks) * tickToMs) / elapsedSeconds, 2),
            MonsterMsPerSec: Math.Round((DeltaNonNeg(after.MonsterTicks, before.MonsterTicks) * tickToMs) / elapsedSeconds, 2),
            PlayerMsPerSec: Math.Round((DeltaNonNeg(after.PlayerTicks, before.PlayerTicks) * tickToMs) / elapsedSeconds, 2),
            DbSaveMsPerSec: Math.Round((DeltaNonNeg(after.DbSaveTicks, before.DbSaveTicks) * tickToMs) / elapsedSeconds, 2));
    }

    /// <summary>Resets all counters to zero (for deterministic unit tests).</summary>
    public static void ResetForTests()
    {
        Volatile.Write(ref _bytesIn, 0);
        Volatile.Write(ref _bytesOut, 0);
        Volatile.Write(ref _botTicks, 0);
        Volatile.Write(ref _monsterTicks, 0);
        Volatile.Write(ref _playerTicks, 0);
        Volatile.Write(ref _dbSaveTicks, 0);
    }
}
