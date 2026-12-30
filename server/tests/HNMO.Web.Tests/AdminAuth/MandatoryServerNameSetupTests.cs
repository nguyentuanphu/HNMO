// <copyright file="MandatoryServerNameSetupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System;
using System.IO;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Unit tests for mandatory custom server name validation and persistence during first-time host setup
/// (<c>ADMIN-110-MANDATORY-CUSTOM-SERVER-NAME</c>).
/// </summary>
[TestFixture]
public sealed class MandatoryServerNameSetupTests
{
    private string _tempDir = null!;
    private string _settingsPath = null!;
    private string _saveDir = null!;

    /// <summary>Creates isolated temporary directories per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-server-name-" + Guid.NewGuid().ToString("N"));
        this._saveDir = Path.Combine(this._tempDir, "save");
        Directory.CreateDirectory(this._saveDir);
        this._settingsPath = Path.Combine(this._saveDir, "host-settings.json");
    }

    /// <summary>Cleans up the temporary directories.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Rejects empty, whitespace, and default server names (case-insensitive, whitespace-normalized) in EN and VI.</summary>
    /// <param name="candidate">The candidate server name.</param>
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("HenryN Mu Online")]
    [TestCase("  henryn   mu   online  ")]
    [TestCase("HNMO")]
    [TestCase(" hnmo ")]
    public void ValidateMandatoryServerNameRejectsEmptyAndDefaultNames(string candidate)
    {
        var okEn = HostSetupEndpoints.ValidateMandatoryServerName(candidate, isVi: false, out var statusEn, out var codeEn, out var msgEn, out _);
        var okVi = HostSetupEndpoints.ValidateMandatoryServerName(candidate, isVi: true, out var statusVi, out var codeVi, out var msgVi, out _);

        Assert.Multiple(() =>
        {
            Assert.That(okEn, Is.False);
            Assert.That(statusEn, Is.EqualTo("InvalidServerName"));
            Assert.That(codeEn, Is.EqualTo("invalid-server-name"));
            Assert.That(msgEn, Is.EqualTo("Please choose your own server name (cannot use the default 'HenryN Mu Online')."));

            Assert.That(okVi, Is.False);
            Assert.That(statusVi, Is.EqualTo("InvalidServerName"));
            Assert.That(codeVi, Is.EqualTo("invalid-server-name"));
            Assert.That(msgVi, Is.EqualTo("Vui lòng đặt tên riêng cho máy chủ của bạn (không dùng tên mặc định 'HenryN Mu Online')."));
        });
    }

    /// <summary>Rejects server names shorter than 3, longer than 40, or containing XSS/HTML/control characters.</summary>
    [Test]
    public void ValidateMandatoryServerNameRejectsOutOfRangeAndXssChars()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HostSetupEndpoints.ValidateMandatoryServerName("AB", isVi: false, out _, out var shortCode, out _, out _), Is.False);
            Assert.That(shortCode, Is.EqualTo("invalid-server-name-length"));
            Assert.That(HostSetupEndpoints.ValidateMandatoryServerName(new string('A', 41), isVi: false, out _, out var longCode, out _, out _), Is.False);
            Assert.That(longCode, Is.EqualTo("invalid-server-name-length"));

            Assert.That(HostSetupEndpoints.ValidateMandatoryServerName("<script>alert(1)</script>", isVi: false, out _, out var xssCode, out _, out _), Is.False);
            Assert.That(xssCode, Is.EqualTo("invalid-server-name-chars"));
            Assert.That(HostSetupEndpoints.ValidateMandatoryServerName("<b>Saigon</b>", isVi: true, out _, out var htmlCode, out var htmlMsgVi, out _), Is.False);
            Assert.That(htmlCode, Is.EqualTo("invalid-server-name-chars"));
            Assert.That(htmlMsgVi, Does.Contain("ký tự"));
            Assert.That(HostSetupEndpoints.ValidateMandatoryServerName("Bad\nName", isVi: false, out _, out var ctrlCode, out _, out _), Is.False);
            Assert.That(ctrlCode, Is.EqualTo("invalid-server-name-chars"));

            Assert.That(HostSetupEndpoints.ValidateMandatoryServerName("ABC", isVi: false, out _, out _, out _, out var minNorm), Is.True);
            Assert.That(minNorm, Is.EqualTo("ABC"));
            Assert.That(HostSetupEndpoints.ValidateMandatoryServerName(new string('M', 40), isVi: false, out _, out _, out _, out var maxNorm), Is.True);
            Assert.That(maxNorm, Has.Length.EqualTo(40));
        });
    }

    /// <summary>Normalizes and persists a valid custom server name into HostSettingsStore branding config.</summary>
    [Test]
    public void ValidCustomServerNameIsNormalizedAndPersistedToBrandingConfig()
    {
        var ok = HostSetupEndpoints.ValidateMandatoryServerName("  Saigon   MU  ", isVi: false, out _, out _, out _, out var normalized);
        Assert.That(ok, Is.True);
        Assert.That(normalized, Is.EqualTo("Saigon MU"));

        using var provider = new ServiceCollection().BuildServiceProvider();
        var (_, brandSaved, brandError) = HostSetupEndpoints.PersistFirstHostSetupMetadata(
            provider,
            this._settingsPath,
            this._saveDir,
            loginName: "hostadmin",
            hostAdminUserId: Guid.NewGuid(),
            rawHostName: null,
            rawHostContact: null,
            rawHeardFrom: null,
            gameAddress: string.Empty,
            gameAddressRefreshSeconds: null,
            hasBrand: true,
            brandName: normalized,
            brandDesc: string.Empty,
            brandAccent: string.Empty,
            isVi: false,
            websiteKey: null,
            logger: NullLogger.Instance);

        var loaded = HostSettingsStore.TryLoad(this._settingsPath);
        Assert.Multiple(() =>
        {
            Assert.That(brandSaved, Is.True);
            Assert.That(brandError, Is.Null);
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.Brand.Name, Is.EqualTo("Saigon MU"));
        });
    }

    /// <summary>Verifies CreateHostAccount.razor, createHostAccount.ts, and createHostAccount.js include the mandatory #haServerName field.</summary>
    [Test]
    public void CreateHostAccountMarkupAndScriptsContainMandatoryServerNameField()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Pages", "CreateHostAccount.razor")))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null);
        var razor = File.ReadAllText(Path.Combine(dir!.FullName, "server", "src", "Web", "AdminPanel", "Pages", "CreateHostAccount.razor"));
        var ts = File.ReadAllText(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Scripts", "createHostAccount.ts"));
        var js = File.ReadAllText(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "wwwroot", "js", "createHostAccount.js"));

        Assert.Multiple(() =>
        {
            Assert.That(razor, Does.Contain("id=\"haServerName\""));
            Assert.That(razor, Does.Contain("minlength=\"3\""));
            Assert.That(razor, Does.Contain("maxlength=\"40\""));
            Assert.That(ts, Does.Contain("readValidatedServerName"));
            Assert.That(ts, Does.Contain("haServerNameRequired"));
            Assert.That(js, Does.Contain("readValidatedServerName"));
            Assert.That(js, Does.Contain("haServerNameRequired"));
        });
    }
}
