// <copyright file="ScriptedRandomSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Answers draws from a script and records each of them, so that tests can check number, order and range of the draws.
/// </summary>
internal sealed class ScriptedRandomSource : RandomSourceBase
{
    private readonly Queue<double> _script;

    public ScriptedRandomSource(params double[] script)
    {
        this._script = new Queue<double>(script);
    }

    public List<string> Draws { get; } = [];

    public override int NextInt(int min, int max)
    {
        this.Draws.Add($"int {min}..{max}");
        return (int)this.Next(min, max);
    }

    public override uint NextUInt(uint min, uint max)
    {
        this.Draws.Add($"uint {min}..{max}");
        return (uint)this.Next(min, max);
    }

    public override double NextDouble()
    {
        this.Draws.Add("double");
        return this._script.Dequeue();
    }

    private double Next(double min, double max)
    {
        var value = this._script.Dequeue();
        Assert.That(value == min || (value > min && value < max), Is.True, $"The script answers {value} for {min}..{max}.");
        return value;
    }
}
