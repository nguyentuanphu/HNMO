// <copyright file="StartupDevPresetTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Generic;
using HNMO.Startup;

/// <summary>
/// Tests for <see cref="StartupDevPreset"/> (<c>i230</c> fast-startup developer preset).
/// Default and production invocations must stay untouched unless explicitly opted in.
/// </summary>
[TestFixture]
public sealed class StartupDevPresetTests
{
    /// <summary>When neither <c>-devfast</c> nor <c>HNMO_DEV_FAST</c> is set, args pass through unchanged.</summary>
    [Test]
    public void UnsetLeavesArgumentsUntouched()
    {
        var original = new[] { "-adminpanel:enabled" };
        var result = StartupDevPreset.NormalizeArgs(original, _ => null);

        Assert.Multiple(() =>
        {
            Assert.That(StartupDevPreset.IsEnabled(original, _ => null), Is.False);
            Assert.That(result, Is.SameAs(original));
        });
    }

    /// <summary>Truthiness checks for <c>HNMO_DEV_FAST</c> accept 1/true/yes/on and reject false/0/empty.</summary>
    /// <param name="envValue">Environment variable value.</param>
    /// <param name="expected">Expected activation state.</param>
    [TestCase("1", true)]
    [TestCase("true", true)]
    [TestCase("YES", true)]
    [TestCase("on", true)]
    [TestCase("0", false)]
    [TestCase("false", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void DetectsEnvironmentVariable(string? envValue, bool expected)
    {
        var enabled = StartupDevPreset.IsEnabled([], key => key == StartupDevPreset.EnvVar ? envValue : null);
        Assert.That(enabled, Is.EqualTo(expected));
    }

    /// <summary>With <c>-devfast</c>, loopback IP resolution and autostart are added when missing.</summary>
    [Test]
    public void AddsLoopbackAndAutostartWhenDevFastEnabled()
    {
        var result = StartupDevPreset.NormalizeArgs([StartupDevPreset.Flag], _ => null);

        Assert.That(result, Is.EqualTo(new[] { "-devfast", "-resolveIP:loopback", "-autostart" }));
    }

    /// <summary>Explicit resolver or <c>-noautostart</c> overrides are preserved cleanly.</summary>
    [Test]
    public void RespectsExplicitResolverAndNoAutoStart()
    {
        var withArgs = StartupDevPreset.NormalizeArgs(
            ["-devfast", "-resolveIP:local", "-noautostart"],
            _ => null);
        Assert.That(withArgs, Is.EqualTo(new[] { "-devfast", "-resolveIP:local", "-noautostart" }));

        var envMap = new Dictionary<string, string?>
        {
            [StartupDevPreset.EnvVar] = "1",
            ["RESOLVE_IP"] = "public",
        };
        var withEnvResolver = StartupDevPreset.NormalizeArgs([], key => envMap.GetValueOrDefault(key));
        Assert.That(withEnvResolver, Is.EqualTo(new[] { "-autostart" }));
    }
}
