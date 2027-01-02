// <copyright file="MacGpuSupportTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System;
using HNMO.ClientLauncher.Core;
using HNMO.ClientLauncher.MacOs;
using NUnit.Framework;

/// <summary>
/// Unit tests for macOS Metal GPU capability checks and exact EN/VI refusal wording.
/// </summary>
[TestFixture]
public sealed class MacGpuSupportTests
{
    [Test]
    public void Check_ReturnsTooOldWhenProbeReturnsFalse()
    {
        Assert.That(MacGpuSupport.Check(() => false), Is.EqualTo(MacGpuCheckResult.TooOld));
    }

    [Test]
    public void Check_ReturnsSupportedWhenProbeReturnsTrue()
    {
        Assert.That(MacGpuSupport.Check(() => true), Is.EqualTo(MacGpuCheckResult.Supported));
    }

    [Test]
    public void Check_ReturnsCheckFailedWhenProbeReturnsNullOrThrows()
    {
        Assert.Multiple(() =>
        {
            Assert.That(MacGpuSupport.Check(() => null), Is.EqualTo(MacGpuCheckResult.CheckFailed));
            Assert.That(
                MacGpuSupport.Check(() => throw new InvalidOperationException("metal unavailable")),
                Is.EqualTo(MacGpuCheckResult.CheckFailed));
        });
    }

    [Test]
    public void Localization_ContainsExactEnAndViWording()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                LauncherLocalization.Get("ErrorMacGpuTooOld", LauncherLanguage.English),
                Is.EqualTo("This Mac's graphics chip is too old for the installed game. You can play in the browser."));
            Assert.That(
                LauncherLocalization.Get("ErrorMacGpuTooOld", LauncherLanguage.Vietnamese),
                Is.EqualTo("Chip đồ họa của máy Mac này quá cũ để chạy bản cài đặt. Bạn có thể chơi trên trình duyệt."));
            Assert.That(
                LauncherLocalization.Get("ActionPlayInBrowser", LauncherLanguage.English),
                Is.EqualTo("Play in the browser"));
            Assert.That(
                LauncherLocalization.Get("ActionPlayInBrowser", LauncherLanguage.Vietnamese),
                Is.EqualTo("Chơi trên trình duyệt"));
        });
    }

    [Test]
    public void Check_RealNativeMetalProbeDoesNotThrow()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Assert.Pass("macOS-only native Metal probe.");
            return;
        }

        var result = MacGpuSupport.Check();
        Assert.That(
            result,
            Is.EqualTo(MacGpuCheckResult.Supported)
                .Or.EqualTo(MacGpuCheckResult.TooOld)
                .Or.EqualTo(MacGpuCheckResult.CheckFailed));
        TestContext.WriteLine($"Native Metal GPU check on this Mac: {result}");
    }
}
