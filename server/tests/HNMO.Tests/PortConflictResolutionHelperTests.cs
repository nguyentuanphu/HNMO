// <copyright file="PortConflictResolutionHelperTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System.Collections.Generic;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="PortConflictResolutionHelper"/> (<c>HVR-110-PORT-WIZARD</c>).
/// </summary>
[TestFixture]
public sealed class PortConflictResolutionHelperTests
{
    /// <summary>Verifies clear ports, single-port conflict, multi-realm overlap, boundary checks, and EN/VI guidance.</summary>
    [Test]
    public void Analyze_DetectsConflictsAndSuggestsNextSafePortBlock()
    {
        var clear = PortConflictResolutionHelper.Analyze(
            "s6",
            new Dictionary<string, int>
            {
                ["AdminPanel"] = 11080,
                ["ConnectServer"] = 47405,
                ["GameServer"] = 48901,
            },
            new HashSet<int> { 8080, 44405, 45901 });

        Assert.That(clear.HasConflicts, Is.False);
        Assert.That(clear.Conflicts, Is.Empty);

        // Single-port + multi-realm overlap on 45901..45980 & 44405
        var occupied = new HashSet<int> { 44405, 45901, 45980 };
        var conflict = PortConflictResolutionHelper.Analyze(
            "s9",
            new Dictionary<string, int>
            {
                ["AdminPanel"] = 8080,
                ["ConnectServer"] = 44405,
                ["GameServer"] = 45901,
            },
            occupied);

        Assert.That(conflict.HasConflicts, Is.True);
        Assert.That(conflict.Conflicts, Has.Count.EqualTo(2));
        Assert.That(conflict.SuggestedBaseOffset, Is.EqualTo(100));
        Assert.That(conflict.SuggestedConnectServerPort, Is.EqualTo(44505));
        Assert.That(conflict.SuggestedGameServerStartPort, Is.EqualTo(46001));
        Assert.That(conflict.GuidanceEn, Does.Contain("offset +100"));
        Assert.That(conflict.GuidanceVi, Does.Contain("offset +100"));

        // Boundary range violation (port < 1024 and > 65535)
        var boundary = PortConflictResolutionHelper.Analyze(
            "classic",
            new Dictionary<string, int>
            {
                ["Privileged"] = 80,
                ["TooHigh"] = 70000,
                ["DuplicateA"] = 55901,
                ["DuplicateB"] = 55901,
            },
            new HashSet<int>());

        Assert.That(boundary.HasConflicts, Is.True);
        Assert.That(boundary.Conflicts, Has.Count.EqualTo(3));
    }
}
