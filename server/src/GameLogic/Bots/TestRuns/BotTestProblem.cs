// <copyright file="BotTestProblem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Threading;

/// <summary>
/// Something which went wrong during a test run.
/// </summary>
public sealed class BotTestProblem
{
    private long _lastAfterTicks;
    private int _count = 1;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotTestProblem"/> class.
    /// </summary>
    /// <param name="isError">Whether it is an error, not a warning.</param>
    /// <param name="source">Where it came from.</param>
    /// <param name="text">What happened.</param>
    /// <param name="firstAfter">How long after the start of the run it came first.</param>
    internal BotTestProblem(bool isError, string source, string text, TimeSpan firstAfter)
    {
        this.IsError = isError;
        this.Source = source;
        this.Text = text;
        this.FirstAfter = firstAfter;
        this._lastAfterTicks = firstAfter.Ticks;
    }

    /// <summary>Gets a value indicating whether it is an error, not a warning.</summary>
    public bool IsError { get; }

    /// <summary>Gets where it came from.</summary>
    public string Source { get; }

    /// <summary>Gets what happened, with the values of the first time.</summary>
    public string Text { get; }

    /// <summary>Gets how long after the start of the run it came first.</summary>
    public TimeSpan FirstAfter { get; }

    /// <summary>Gets how long after the start of the run it came last.</summary>
    public TimeSpan LastAfter => TimeSpan.FromTicks(Volatile.Read(ref this._lastAfterTicks));

    /// <summary>Gets how often it came.</summary>
    public int Count => Volatile.Read(ref this._count);

    /// <summary>
    /// Counts the same problem once more.
    /// </summary>
    /// <param name="after">How long after the start of the run.</param>
    internal void CountAgain(TimeSpan after)
    {
        Interlocked.Increment(ref this._count);
        Volatile.Write(ref this._lastAfterTicks, after.Ticks);
    }
}
