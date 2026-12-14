// <copyright file="LoginLimitsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// C5 tests for unified login limits: block mode, log mode, IP exceptions, and host PC exemption.
/// </summary>
[TestFixture]
public class LoginLimitsTests
{
    [Test]
    public void BlockModeRefusesFourthWindowWithMessage()
    {
        var settings = new LoginLimitsSettings
        {
            MaxWindowsPerIp = 3,
            MaxWindowsPerPc = 3,
            OverLimitMode = "block",
            ExemptHostPc = true,
        };

        for (var existing = 0; existing < 3; existing++)
        {
            var ok = LoginLimitsStore.Evaluate(settings, "198.51.100.10", "pc-1", existing, existing);
            Assert.That(ok.Allowed, Is.True, $"Window {existing + 1} should be allowed");
            Assert.That(ok.Exceeded, Is.False);
        }

        var fourth = LoginLimitsStore.Evaluate(settings, "198.51.100.10", "pc-1", 3, 3);
        Assert.That(fourth.Allowed, Is.False);
        Assert.That(fourth.Exceeded, Is.True);
        Assert.That(fourth.ShouldLog, Is.True);
        Assert.That(fourth.ReasonEn, Does.Contain("3"));
        Assert.That(fourth.ReasonVi, Does.Contain("3"));
    }

    [Test]
    public void LogModeAllowsAndLogsOverLimit()
    {
        var settings = new LoginLimitsSettings
        {
            MaxWindowsPerIp = 3,
            MaxWindowsPerPc = 3,
            OverLimitMode = "log",
            ExemptHostPc = true,
        };

        var decision = LoginLimitsStore.Evaluate(settings, "198.51.100.10", "pc-1", 3, 3);
        Assert.That(decision.Allowed, Is.True);
        Assert.That(decision.Exceeded, Is.True);
        Assert.That(decision.ShouldLog, Is.True);
    }

    [Test]
    public void ExceptionAllowsEightWindowsForConfiguredIp()
    {
        var settings = new LoginLimitsSettings
        {
            MaxWindowsPerIp = 3,
            MaxWindowsPerPc = 3,
            OverLimitMode = "block",
            ExemptHostPc = true,
            Exceptions =
            [
                new LoginLimitException { Ip = "203.0.113.5", Limit = 8, Note = "Gaming cafe" },
            ],
        };

        var seventh = LoginLimitsStore.Evaluate(settings, "203.0.113.5", "pc-cafe", 6, 6);
        var eighth = LoginLimitsStore.Evaluate(settings, "203.0.113.5", "pc-cafe", 7, 7);
        var ninth = LoginLimitsStore.Evaluate(settings, "203.0.113.5", "pc-cafe", 8, 8);
        var normalFourth = LoginLimitsStore.Evaluate(settings, "198.51.100.10", "pc-home", 3, 3);

        Assert.That(seventh.Allowed, Is.True);
        Assert.That(eighth.Allowed, Is.True);
        Assert.That(ninth.Allowed, Is.False);
        Assert.That(normalFourth.Allowed, Is.False);
    }

    [Test]
    public void HostOwnPcIsExempt()
    {
        var settings = new LoginLimitsSettings
        {
            MaxWindowsPerIp = 3,
            MaxWindowsPerPc = 3,
            OverLimitMode = "block",
            ExemptHostPc = true,
        };

        var loopback = LoginLimitsStore.Evaluate(settings, "127.0.0.1", "host-pc", 10, 10);
        var hostFlag = LoginLimitsStore.Evaluate(settings, "192.168.1.10", "host-pc", 10, 10, isHostMachine: true);
        Assert.That(loopback.Allowed, Is.True);
        Assert.That(hostFlag.Allowed, Is.True);
    }
}
