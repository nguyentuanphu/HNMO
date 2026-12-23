// <copyright file="PlugInPointIdTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;

/// <summary>Tests the fixed ids of the plug-in points. Stored settings refer to them.</summary>
[TestFixture]
internal class PlugInPointIdTests
{
    private static readonly Dictionary<Type, string> Ids = new()
    {
        [typeof(IMovementStateResetPlugIn)] = "B8ED165D-4A63-4D24-864B-738673D82A95",
        [typeof(IWalkRequestValidationPlugIn)] = "90D91C0D-5E7D-4908-A9C6-D18A4C4EEA04",
        [typeof(IWalkStepPlugIn)] = "E89F3D6D-5C1D-4B3C-8E5B-2C1D9A7F4A61",
    };

    /// <summary>Every plug-in point has its id.</summary>
    [Test]
    public void Ids_AreFixed()
    {
        var points = typeof(IWalkStepPlugIn).Assembly.GetTypes().Where(x => x.IsDefined(typeof(PlugInPointAttribute), false));
        Assert.That(points.ToDictionary(x => x, x => x.GUID), Is.EquivalentTo(Ids.ToDictionary(x => x.Key, x => Guid.Parse(x.Value))));
    }
}
