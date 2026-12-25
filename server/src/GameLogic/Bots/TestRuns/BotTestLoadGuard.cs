// <copyright file="BotTestLoadGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// Ends a test run before the players of the real servers notice it. The run shares the program, and so its threads, with them.
/// </summary>
/// <remarks>
/// One bad look is no reason (a save or a clean-up of the memory can do that), <see cref="Patience"/> in a row are.
/// </remarks>
public sealed class BotTestLoadGuard
{
    /// <summary>How many bad looks in a row end the run.</summary>
    public const int Patience = 5;

    /// <summary>The part of the whole processor which the run may need.</summary>
    public const double MaximumShare = 0.5;

    /// <summary>How late the program may do something it planned.</summary>
    public static readonly TimeSpan MaximumDelay = TimeSpan.FromMilliseconds(250);

    private readonly double _shareBefore;
    private int _busyLooks;
    private int _slowLooks;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotTestLoadGuard"/> class.
    /// </summary>
    /// <param name="shareBefore">The part of the whole processor (0 to 1) which the program needed before the run.</param>
    public BotTestLoadGuard(double shareBefore) => this._shareBefore = shareBefore;

    /// <summary>Gets the highest part of the processor which the run needed.</summary>
    public double HighestShare { get; private set; }

    /// <summary>Gets the longest delay which was seen.</summary>
    public TimeSpan LongestDelay { get; private set; }

    /// <summary>
    /// Takes one look.
    /// </summary>
    /// <param name="share">The part of the whole processor (0 to 1) which the program needed since the last look.</param>
    /// <param name="delay">How late the look came.</param>
    /// <returns>Why the run has to end, or <see cref="BotTestEnd.None"/>.</returns>
    public BotTestEnd Look(double share, TimeSpan delay)
    {
        var own = Math.Max(0, share - this._shareBefore);
        this.HighestShare = Math.Max(this.HighestShare, own);
        this.LongestDelay = delay > this.LongestDelay ? delay : this.LongestDelay;
        this._slowLooks = delay > MaximumDelay ? this._slowLooks + 1 : 0;
        this._busyLooks = own > MaximumShare ? this._busyLooks + 1 : 0;
        return this._slowLooks >= Patience ? BotTestEnd.ServerSlow
            : this._busyLooks >= Patience ? BotTestEnd.ProcessorLimit
            : BotTestEnd.None;
    }
}
