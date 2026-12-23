// <copyright file="SkillDelayTableTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Skills;

using HNMO.GameLogic.Skills;

/// <summary>Tests for the times between two uses of a skill.</summary>
[TestFixture]
internal sealed class SkillDelayTableTests
{
    /// <summary>The times of the specification. The skills of a line share them.</summary>
    /// <param name="milliseconds">The time.</param>
    /// <param name="skills">The numbers of the skills.</param>
    [TestCase(200, 441)]
    [TestCase(700, 264, 560, 561)]
    [TestCase(1200, 270)]
    [TestCase(1500, 76)]
    [TestCase(3000, 265, 564, 566)]
    [TestCase(3000, 425)]
    [TestCase(3000, 430, 433)]
    [TestCase(4000, 221, 459)]
    [TestCase(4000, 222, 460)]
    [TestCase(4000, 223)]
    [TestCase(4000, 224)]
    [TestCase(4000, 225)]
    [TestCase(5000, 65, 519)]
    [TestCase(5000, 217)]
    [TestCase(5000, 218, 469, 470, 472)]
    [TestCase(10000, 62, 512, 516)]
    [TestCase(10000, 344, 346)]
    [TestCase(10000, 426, 429)]
    [TestCase(10000, 427, 434)]
    [TestCase(10000, 461, 463)]
    [TestCase(10000, 495, 497)]
    [TestCase(30000, 63)]
    [TestCase(60000, 521, 524)]
    [TestCase(60000, 618)]
    [TestCase(60000, 619)]
    [TestCase(60000, 621)]
    [TestCase(120000, 565, 567)]
    [TestCase(120000, 620)]
    public void Times(int milliseconds, params int[] skills)
    {
        var known = skills.Select(x => SkillDelayTable.Get((short)x)!.Value).ToList();
        Assert.That(known.Select(x => x.Delay), Has.All.EqualTo(TimeSpan.FromMilliseconds(milliseconds)));
        var all = Enumerable.Range(0, 1000).Where(x => SkillDelayTable.Get((short)x)?.Group == known[0].Group);
        Assert.That(all, Is.EquivalentTo(skills));
    }

    /// <summary>SKILL-COOLDOWN-GROUP-001 and SKILL-S9-SHIELDBURN-001 of the vectors: four fifths of the time are enough.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="elapsed">The time since the last use.</param>
    /// <param name="isOver">Whether it can be used again.</param>
    [TestCase((short)429, 7500, false)]
    [TestCase((short)429, 7999, false)]
    [TestCase((short)429, 8000, true)]
    [TestCase((short)429, 8100, true)]
    [TestCase((short)621, 47999, false)]
    [TestCase((short)621, 48000, true)]
    public void Tolerance(short skill, int elapsed, bool isOver)
        => Assert.That(SkillDelayTable.IsOver(TimeSpan.FromMilliseconds(elapsed), SkillDelayTable.Get(skill)!.Value.Delay), Is.EqualTo(isOver));
}
