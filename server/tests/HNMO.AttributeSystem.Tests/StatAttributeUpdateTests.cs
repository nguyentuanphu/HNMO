// <copyright file="StatAttributeUpdateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem.Tests;

using System.Threading;

/// <summary>
/// Tests for <see cref="StatAttribute.Update"/>.
/// </summary>
[TestFixture]
public class StatAttributeUpdateTests
{
    /// <summary>
    /// Tests that no change of several threads gets lost, and that each of them gets its own values before and after its change.
    /// </summary>
    [Test]
    public void NoChangeGetsLost()
    {
        const int count = 100_000;
        var attribute = new StatAttribute(new AttributeDefinition(Guid.NewGuid(), "Test", string.Empty), 0);
        var ownChanges = 0;

        Parallel.For(0, count, _ =>
        {
            var (previous, current) = attribute.Update(value => value + 1);
            Interlocked.Add(ref ownChanges, (int)(current - previous));
        });

        Assert.That(attribute.Value, Is.EqualTo(count));
        Assert.That(ownChanges, Is.EqualTo(count));
    }

    /// <summary>
    /// Tests that the value doesn't exceed the maximum of the definition, and that the event is only raised for real changes.
    /// </summary>
    [Test]
    public void RespectsTheMaximumValue()
    {
        var attribute = new StatAttribute(new AttributeDefinition(Guid.NewGuid(), "Test", string.Empty) { MaximumValue = 100 }, 90);
        var raised = 0;
        attribute.ValueChanged += (_, _) => raised++;

        Assert.That(attribute.Update(value => value + 50), Is.EqualTo((90f, 100f)));
        Assert.That(attribute.Update(value => value + 50), Is.EqualTo((100f, 100f)));
        Assert.That(raised, Is.EqualTo(1));
    }
}
