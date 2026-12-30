// <copyright file="SeasonSlotAllocationPlannerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System.Collections.Generic;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="SeasonSlotAllocationPlanner"/> (<c>HVR-110-S2-PREP</c>).
/// </summary>
[TestFixture]
public sealed class SeasonSlotAllocationPlannerTests
{
    /// <summary>Verifies backward compatibility for s6/s9/arena/classic and zero port overlap across 6 seasons including s2.</summary>
    [Test]
    public void Allocate_PreservesFourSeasonsAndAllocatesZeroOverlapSlotsForS2AndBeyond()
    {
        var slots = SeasonSlotAllocationPlanner.Allocate(["s6", "s9", "arena", "classic", "s2", "s3"]);

        Assert.That(slots, Has.Count.EqualTo(6));
        Assert.That(slots[0].PortOffset, Is.EqualTo(0));
        Assert.That(slots[0].DatabaseName, Is.EqualTo("hnmo"));
        Assert.That(slots[1].PortOffset, Is.EqualTo(100));
        Assert.That(slots[1].DatabaseName, Is.EqualTo("hnmo_s9"));
        Assert.That(slots[2].PortOffset, Is.EqualTo(200));
        Assert.That(slots[2].DatabaseName, Is.EqualTo("hnmo_arena"));
        Assert.That(slots[3].PortOffset, Is.EqualTo(300));
        Assert.That(slots[3].DatabaseName, Is.EqualTo("hnmo_classic"));

        // Future s2 (5th) and s3 (6th)
        Assert.That(slots[4].PortOffset, Is.EqualTo(400));
        Assert.That(slots[4].DatabaseName, Is.EqualTo("hnmo_s2"));
        Assert.That(slots[5].PortOffset, Is.EqualTo(500));
        Assert.That(slots[5].DatabaseName, Is.EqualTo("hnmo_s3"));

        var allPorts = new HashSet<int>();
        var allDbs = new HashSet<string>();
        foreach (var s in slots)
        {
            Assert.That(allDbs.Add(s.DatabaseName), Is.True);
            Assert.That(allPorts.Add(s.AdminPort), Is.True);
            Assert.That(allPorts.Add(s.ConnectServerPort), Is.True);
            Assert.That(allPorts.Add(s.ChatPort), Is.True);
            for (var p = s.GameServerStartPort; p <= s.GameServerEndPort; p++)
            {
                Assert.That(allPorts.Add(p), Is.True);
            }
        }
    }
}
