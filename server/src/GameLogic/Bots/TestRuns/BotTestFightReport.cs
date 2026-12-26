// <copyright file="BotTestFightReport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// How the fights between two classes went.
/// </summary>
/// <param name="FirstClass">The first class.</param>
/// <param name="SecondClass">The second class.</param>
/// <param name="Planned">How many fights they have in the whole run.</param>
/// <param name="FirstWins">How often the first class won.</param>
/// <param name="SecondWins">How often the second class won.</param>
/// <param name="Undecided">How often nobody won in time, or both fell.</param>
/// <param name="Time">How long all their fights took together.</param>
/// <param name="FirstDamage">The damage which the first class did in all of them.</param>
/// <param name="SecondDamage">The damage which the second class did in all of them.</param>
public sealed record BotTestFightReport(string FirstClass, string SecondClass, int Planned, int FirstWins, int SecondWins, int Undecided, TimeSpan Time, long FirstDamage, long SecondDamage)
{
    /// <summary>Gets how many fights are over.</summary>
    public int Fights => this.FirstWins + this.SecondWins + this.Undecided;

    /// <summary>Gets how long a fight took on average.</summary>
    public TimeSpan AverageTime => this.Fights == 0 ? TimeSpan.Zero : this.Time / this.Fights;

    /// <summary>Gets the damage of the first class in one second of fighting.</summary>
    public double FirstDamagePerSecond => this.FirstDamage / Math.Max(1, this.Time.TotalSeconds);

    /// <summary>Gets the damage of the second class in one second of fighting.</summary>
    public double SecondDamagePerSecond => this.SecondDamage / Math.Max(1, this.Time.TotalSeconds);
}
