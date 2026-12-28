// <copyright file="WeightedValueTableExtensionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using Moq;
using NUnit.Framework;

/// <summary>Tests for <see cref="WeightedValueTableExtensions"/>.</summary>
[TestFixture]
public sealed class WeightedValueTableExtensionsTests
{
    [Test]
    public void SelectRandomValueReturnsNullWhenEmptyOrZeroWeightOrOutOfRange()
    {
        var rand = new Mock<IRandomizer>();
        rand.Setup(r => r.NextDouble()).Returns(0.5);

        var empty = new Persistence.BasicModel.WeightedValueTable();
        Assert.That(empty.SelectRandomValue(rand.Object, 0, 100), Is.Null);

        var zeroWeight = new Persistence.BasicModel.WeightedValueTable();
        zeroWeight.Values.Add(new Persistence.BasicModel.WeightedValue { Value = 5, Weight = 0 });
        zeroWeight.Values.Add(new Persistence.BasicModel.WeightedValue { Value = 10, Weight = -1 });
        Assert.That(zeroWeight.SelectRandomValue(rand.Object, 0, 100), Is.Null);

        var outOfRange = new Persistence.BasicModel.WeightedValueTable();
        outOfRange.Values.Add(new Persistence.BasicModel.WeightedValue { Value = 5, Weight = 10 });
        outOfRange.Values.Add(new Persistence.BasicModel.WeightedValue { Value = 25, Weight = 10 });
        Assert.That(outOfRange.SelectRandomValue(rand.Object, 10, 20), Is.Null);
    }

    [Test]
    public void SelectRandomValueSelectsByWeightWithinInclusiveBounds()
    {
        var table = new Persistence.BasicModel.WeightedValueTable();
        table.Values.Add(new Persistence.BasicModel.WeightedValue { Value = 1, Weight = 100 });
        table.Values.Add(new Persistence.BasicModel.WeightedValue { Value = 10, Weight = 10 });
        table.Values.Add(new Persistence.BasicModel.WeightedValue { Value = 20, Weight = 30 });
        table.Values.Add(new Persistence.BasicModel.WeightedValue { Value = 30, Weight = 100 });

        var low = new Mock<IRandomizer>();
        low.Setup(r => r.NextDouble()).Returns(0.0);
        Assert.That(table.SelectRandomValue(low.Object, 10, 20), Is.EqualTo(10));

        var high = new Mock<IRandomizer>();
        high.Setup(r => r.NextDouble()).Returns(0.999999);
        Assert.That(table.SelectRandomValue(high.Object, 10, 20), Is.EqualTo(20));

        var rounding = new Mock<IRandomizer>();
        rounding.Setup(r => r.NextDouble()).Returns(1.0);
        Assert.That(table.SelectRandomValue(rounding.Object, 10, 20), Is.EqualTo(20));
    }
}
