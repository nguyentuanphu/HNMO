// <copyright file="HostAgreementRecordingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>Behavioral tests for <see cref="HostAgreementRecording"/>.</summary>
[TestFixture]
public sealed class HostAgreementRecordingTests
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-host-agreement-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(this._tempDir))
            {
                Directory.Delete(this._tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Test]
    public void TryAnnounceAndConfirm_WithoutService_WritesPendingThenConfirmedLines()
    {
        var services = new ServiceCollection()
            .AddSingleton(CreateSettings(this._tempDir))
            .BuildServiceProvider();

        var recording = new HostAgreementRecording(services, "en", HostAgreementVia.Offline, isOpened: true, NullLogger.Instance);
        Assert.That(recording.TryAnnounce("admin-one"), Is.True);

        var logPath = Path.Combine(this._tempDir, HostAgreementLog.FileName);
        Assert.That(File.Exists(logPath), Is.True);
        var pendingLines = File.ReadAllLines(logPath);
        Assert.That(pendingLines, Has.Length.EqualTo(1));
        Assert.That(pendingLines[0], Does.Contain("admin-one"));

        recording.Confirm();
        var confirmedLines = File.ReadAllLines(logPath);
        Assert.That(confirmedLines, Has.Length.EqualTo(2));
    }

    [Test]
    public void Confirm_WithHostAgreementService_UpdatesCurrentAcceptance()
    {
        var collection = new ServiceCollection();
        collection.AddSingleton(CreateSettings(this._tempDir));
        collection.AddSingleton(sp => new HostAgreementService(sp, NullLogger<HostAgreementService>.Instance));
        var services = collection.BuildServiceProvider();

        var recording = new HostAgreementRecording(services, "en", HostAgreementVia.Google, isOpened: true, NullLogger.Instance);
        Assert.That(recording.TryAnnounce("host-admin"), Is.True);
        recording.Confirm();

        var agreementService = services.GetRequiredService<HostAgreementService>();
        Assert.That(agreementService.Current, Is.Not.Null);
        Assert.That(agreementService.Current!.AccountName, Is.EqualTo("host-admin"));
        Assert.That(agreementService.Current.Via, Is.EqualTo(HostAgreementVia.Google));
    }

    [Test]
    public void TryAnnounce_WhenSavePathIsFile_ReturnsFalseInsteadOfThrowing()
    {
        var blockingFile = Path.Combine(this._tempDir, "not-a-directory");
        File.WriteAllText(blockingFile, "occupied");
        var services = new ServiceCollection()
            .AddSingleton(CreateSettings(blockingFile))
            .BuildServiceProvider();

        var recording = new HostAgreementRecording(services, "en", HostAgreementVia.Offline, isOpened: false, NullLogger.Instance);
        Assert.That(recording.TryAnnounce("admin-blocked"), Is.False);
    }

    private static IHostSettingsService CreateSettings(string saveDir)
    {
        var mock = new Mock<IHostSettingsService>();
        mock.SetupGet(s => s.SettingsFilePath).Returns(Path.Combine(saveDir, "host-settings.json"));
        mock.Setup(s => s.Load()).Returns(new HostSettings());
        return mock.Object;
    }
}
