// <copyright file="HostBrandAssetValidatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HostBrandAssetValidator"/> (<c>HVR-110-HOST-BRANDING-PACKAGER</c>).
/// </summary>
[TestFixture]
public sealed class HostBrandAssetValidatorTests
{
    /// <summary>Verifies valid PNG/ICO pass, wrong magic/oversize/path-traversal refusal, and clean fallback.</summary>
    [Test]
    public void Validate_CoversValidAssetsSpoofedMagicOversizeAndPathTraversal()
    {
        byte[] validPng = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01 };

        // 1. Valid custom branding passes
        var ok = HostBrandAssetValidator.Validate(new HostBrandAssetInput(
            "HNMO Dragon",
            "assets/logo.png",
            validPng,
            "Season 6 Launch"));
        Assert.That(ok.IsValid, Is.True);
        Assert.That(ok.UsedDefaultFallback, Is.False);
        Assert.That(ok.EffectiveIconPath, Is.EqualTo("assets/logo.png"));
        Assert.That(ok.BrandManifestJson, Does.Contain("HNMO Dragon"));

        // 2. Corrupt/spoofed magic bytes fails + falls back cleanly
        var badMagic = HostBrandAssetValidator.Validate(new HostBrandAssetInput(
            "HNMO Dragon",
            "assets/logo.png",
            new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x01, 0x02, 0x03, 0x04 },
            "Hello"));
        Assert.That(badMagic.IsValid, Is.False);
        Assert.That(badMagic.UsedDefaultFallback, Is.True);
        Assert.That(badMagic.EffectiveIconPath, Is.Null);
        Assert.That(badMagic.ErrorsEn, Has.Some.Contains("magic bytes"));
        Assert.That(badMagic.ErrorsVi, Has.Some.Contains("không khớp"));

        // 3. Oversized > 256 KB fails
        byte[] oversized = new byte[HostBrandAssetValidator.MaxIconBytes + 1];
        Array.Copy(validPng, oversized, validPng.Length);
        var tooBig = HostBrandAssetValidator.Validate(new HostBrandAssetInput("HNMO", "logo.png", oversized, "Hi"));
        Assert.That(tooBig.IsValid, Is.False);
        Assert.That(tooBig.ErrorsEn, Has.Some.Contains("256 KB"));

        // 4. Path traversal rejected
        var traversal = HostBrandAssetValidator.Validate(new HostBrandAssetInput("HNMO", "../secret.ico", new byte[] { 0, 0, 1, 0 }, "Hi"));
        Assert.That(traversal.IsValid, Is.False);
        Assert.That(traversal.EffectiveIconPath, Is.Null);
    }
}
