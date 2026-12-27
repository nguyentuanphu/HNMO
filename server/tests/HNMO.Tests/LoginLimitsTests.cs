// <copyright file="LoginLimitsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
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

    /// <summary>Too many windows of one computer are only marked unless the host chose to block them; the limit per IP keeps its own choice.</summary>
    /// <param name="ipMode">What happens over the limit per IP.</param>
    /// <param name="pcMode">What happens over the limit per PC, or null for a host who never chose.</param>
    /// <param name="otherSameIp">Other windows of the address.</param>
    /// <param name="isAllowed">Whether the player may enter.</param>
    /// <param name="reason">What the reason names.</param>
    [TestCase("block", null, 3, true, "per PC")]
    [TestCase("block", "log", 3, true, "per PC")]
    [TestCase("log", "block", 3, false, "per PC")]
    [TestCase("log", "block", 5, false, "per PC")]
    [TestCase("block", "log", 5, false, "per IP")]
    [TestCase("block", "block", 5, false, "per IP")]
    [TestCase("log", "log", 5, true, "per IP")]
    public void EachLimitHasItsOwnMode(string ipMode, string? pcMode, int otherSameIp, bool isAllowed, string reason)
    {
        var settings = new LoginLimitsSettings { MaxWindowsPerIp = 5, MaxWindowsPerPc = 3, OverLimitMode = ipMode };
        if (pcMode is not null)
        {
            settings.PcOverLimitMode = pcMode;
        }

        var decision = LoginLimitsStore.Evaluate(settings, "198.51.100.10", "pc-1", otherSameIp, 3);
        Assert.That(decision.Exceeded, Is.True);
        Assert.That(decision.Allowed, Is.EqualTo(isAllowed));
        Assert.That(decision.ReasonEn, Does.Contain(reason));
        Assert.That(decision.ReasonVi, Does.Contain(reason == "per PC" ? "máy tính" : "địa chỉ IP"));
    }

    /// <summary>A settings file from before the choice per PC doesn't start to block players after an update; the choice is kept once made.</summary>
    [Test]
    public void OldSettingsFileOnlyMarksPerPc()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-i224-limits-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{"MaxWindowsPerIp":10,"MaxWindowsPerPc":3,"OverLimitMode":"block","ExemptHostPc":true,"Exceptions":[]}""");
            var settings = LoginLimitsStore.Load(path);
            Assert.That(settings.MaxWindowsPerIp, Is.EqualTo(10), "the file was read");
            var decision = LoginLimitsStore.Evaluate(settings, "198.51.100.10", "pc-1", 3, 3);
            Assert.That(decision.Exceeded, Is.True);
            Assert.That(decision.Allowed, Is.True);

            settings.PcOverLimitMode = "block";
            LoginLimitsStore.Save(path, settings);
            Assert.That(LoginLimitsStore.Evaluate(LoginLimitsStore.Load(path), "198.51.100.10", "pc-1", 3, 3).Allowed, Is.False);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Without a choice of the host, the limit per IP only marks: no file, and a file without a (known) choice. A saved choice stays.</summary>
    /// <param name="json">The saved file, or null for none.</param>
    /// <param name="mode">The expected mode.</param>
    /// <param name="isAllowed">Whether the player over the limit may enter.</param>
    [TestCase(null, "log", true)]
    [TestCase("""{"MaxWindowsPerIp":3}""", "log", true)]
    [TestCase("""{"MaxWindowsPerIp":3,"OverLimitMode":null}""", "log", true)]
    [TestCase("""{"MaxWindowsPerIp":3,"OverLimitMode":"something"}""", "log", true)]
    [TestCase("""{"MaxWindowsPerIp":3,"OverLimitMode":"log"}""", "log", true)]
    [TestCase("""{"MaxWindowsPerIp":3,"OverLimitMode":"block"}""", "block", false)]
    [TestCase("""{"MaxWindowsPerIp":3,"OverLimitMode":"Block"}""", "block", false)]
    public void PerIpOnlyMarksUnlessTheHostSavedBlock(string? json, string mode, bool isAllowed)
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-i224-ip-{Guid.NewGuid():N}.json");
        try
        {
            if (json is not null)
            {
                File.WriteAllText(path, json);
            }

            var settings = LoginLimitsStore.Load(path);
            Assert.That(settings.OverLimitMode, Is.EqualTo(mode));
            var fourth = LoginLimitsStore.Evaluate(settings, "198.51.100.10", null, 3);
            Assert.That((fourth.Exceeded, fourth.Allowed), Is.EqualTo((true, isAllowed)));

            LoginLimitsStore.Save(path, settings);
            Assert.That(LoginLimitsStore.Load(path).OverLimitMode, Is.EqualTo(mode));
        }
        finally
        {
            File.Delete(path);
        }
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
