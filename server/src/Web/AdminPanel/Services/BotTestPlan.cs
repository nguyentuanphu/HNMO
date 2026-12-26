// <copyright file="BotTestPlan.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Threading;
using HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// A test run which waits for its time, or for its turn while another season has one.
/// </summary>
public sealed class BotTestPlan
{
    private readonly CancellationTokenSource _cancel = new();
    private volatile bool _isOver;
    private volatile bool _isWaitingForTurn;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotTestPlan"/> class.
    /// </summary>
    /// <param name="settings">What the host chose.</param>
    /// <param name="speed">How many times faster than normal.</param>
    /// <param name="startsAtUtc">When it starts at the earliest.</param>
    internal BotTestPlan(BotTestSettings settings, int speed, DateTime startsAtUtc)
    {
        this.Settings = settings;
        this.Speed = speed;
        this.StartsAtUtc = startsAtUtc;
        this.CancellationToken = this._cancel.Token;
    }

    /// <summary>Gets what the host chose.</summary>
    public BotTestSettings Settings { get; }

    /// <summary>Gets how many times faster than normal it will run.</summary>
    public int Speed { get; }

    /// <summary>Gets when it starts at the earliest.</summary>
    public DateTime StartsAtUtc { get; }

    /// <summary>Gets a value indicating whether it started, was taken back or couldn't start.</summary>
    public bool IsOver => this._isOver;

    /// <summary>Gets a value indicating whether its time came and another season still has a run.</summary>
    public bool IsWaitingForTurn
    {
        get => this._isWaitingForTurn;
        internal set => this._isWaitingForTurn = value;
    }

    /// <summary>Gets why it couldn't start.</summary>
    public Exception? Failure { get; internal set; }

    /// <summary>Gets the token which takes it back.</summary>
    internal CancellationToken CancellationToken { get; }

    /// <summary>Takes it back.</summary>
    internal void Cancel()
    {
        if (!this._isOver)
        {
            this._cancel.Cancel();
        }
    }

    /// <summary>It doesn't wait any more.</summary>
    internal void End() => this._isOver = true;
}
