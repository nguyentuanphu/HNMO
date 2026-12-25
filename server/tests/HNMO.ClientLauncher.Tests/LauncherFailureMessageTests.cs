// <copyright file="LauncherFailureMessageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using HNMO.ClientLauncher.Core;
using NUnit.Framework;
using CoreLocalization = HNMO.ClientLauncher.Core.LauncherLocalization;

/// <summary>
/// Verifies that player launcher failures produce clear EN and VI messages explaining what happened and what to do next.
/// </summary>
[TestFixture]
public sealed class LauncherFailureMessageTests
{
    private const int HResultDiskFull = unchecked((int)0x80070070);

    /// <summary>No internet / connection error gives bilingual message with next step.</summary>
    [Test]
    public void NoInternet_ReturnsBilingualActionableMessage()
    {
        var ex = new HttpRequestException("Name or service not known");
        var en = LauncherFailureMessages.FormatException(ex, LauncherLanguage.English);
        var vi = LauncherFailureMessages.FormatException(ex, LauncherLanguage.Vietnamese);

        Assert.That(en, Does.Contain("internet connection"));
        Assert.That(en, Does.Contain("try again"));
        Assert.That(vi, Does.Contain("kết nối mạng"));
        Assert.That(vi, Does.Contain("thử lại"));
    }

    /// <summary>Sign-in refused gives bilingual message telling the player to sign in on the website again.</summary>
    [Test]
    public void SignInRefused_ReturnsBilingualActionableMessage()
    {
        var en = LauncherFailureMessages.SignInRefused(LauncherLanguage.English);
        var vi = LauncherFailureMessages.SignInRefused(LauncherLanguage.Vietnamese);

        Assert.That(en, Does.Contain("Sign in on the website again"));
        Assert.That(vi, Does.Contain("đăng nhập lại trên trang web"));
    }

    /// <summary>Incomplete or refused update file gives bilingual message telling the player to run Repair.</summary>
    [Test]
    public void UpdateIncompleteOrRefused_ReturnsBilingualActionableMessage()
    {
        var ex = new CryptographicException("Invalid Ed25519 signature");
        var en = LauncherFailureMessages.FormatException(ex, LauncherLanguage.English);
        var vi = LauncherFailureMessages.FormatException(ex, LauncherLanguage.Vietnamese);

        Assert.That(en, Does.Contain("Repair files"));
        Assert.That(vi, Does.Contain("Sửa lỗi tệp game"));
    }

    /// <summary>Disk full IOException gives bilingual message telling the player to free disk space.</summary>
    [Test]
    public void DiskFull_ReturnsBilingualActionableMessage()
    {
        var ex = new IOException("There is not enough space on the disk.") { HResult = HResultDiskFull };
        var en = LauncherFailureMessages.FormatException(ex, LauncherLanguage.English);
        var vi = LauncherFailureMessages.FormatException(ex, LauncherLanguage.Vietnamese);

        Assert.That(en, Does.Contain("disk space"));
        Assert.That(en, Does.Contain("Free up space"));
        Assert.That(vi, Does.Contain("dung lượng trống"));
        Assert.That(vi, Does.Contain("dọn thêm"));
    }

    /// <summary>Folder not writable gives bilingual message telling the player how to fix permissions.</summary>
    [Test]
    public void FolderNotWritable_ReturnsBilingualActionableMessage()
    {
        var ex = new UnauthorizedAccessException("Access to the path is denied.");
        var en = LauncherFailureMessages.FormatException(ex, LauncherLanguage.English);
        var vi = LauncherFailureMessages.FormatException(ex, LauncherLanguage.Vietnamese);

        Assert.That(en, Does.Contain("writable folder"));
        Assert.That(vi, Does.Contain("quyền ghi"));
    }

    /// <summary>Server offline gives bilingual message telling the player to retry or choose another server.</summary>
    [Test]
    public void ServerOffline_ReturnsBilingualActionableMessage()
    {
        var en = LauncherFailureMessages.ServerOffline(LauncherLanguage.English);
        var vi = LauncherFailureMessages.ServerOffline(LauncherLanguage.Vietnamese);

        Assert.That(en, Does.Contain("Check connection again"));
        Assert.That(vi, Does.Contain("Kiểm tra kết nối lại"));
    }

    /// <summary>Mac/Core missing game file message tells the player to repair or reinstall.</summary>
    [Test]
    public void GameFileMissing_CoreLocalization_IncludesNextStep()
    {
        var en = CoreLocalization.Get("ErrorGameMissing", LauncherLanguage.English);
        var vi = CoreLocalization.Get("ErrorGameMissing", LauncherLanguage.Vietnamese);

        Assert.That(en, Does.Contain("Verify & repair game files"));
        Assert.That(vi, Does.Contain("Kiểm tra & sửa tệp game"));
    }

    /// <summary>File in use (sharing/lock violation) tells the player to close the game and retry.</summary>
    /// <param name="hresult">The Windows sharing or lock violation HRESULT.</param>
    [TestCase(unchecked((int)0x80070020))]
    [TestCase(unchecked((int)0x80070021))]
    public void FileInUse_ReturnsBilingualCloseGameMessage(int hresult)
    {
        var ex = new IOException("The process cannot access the file because it is being used by another process.") { HResult = hresult };
        var en = LauncherFailureMessages.FormatException(ex, LauncherLanguage.English, Path.Combine(Path.GetTempPath(), "hnmo-test-err.log"));
        var vi = LauncherFailureMessages.FormatException(ex, LauncherLanguage.Vietnamese, Path.Combine(Path.GetTempPath(), "hnmo-test-err.log"));

        Assert.That(en, Does.Contain("still open").And.Contain("Close the game"));
        Assert.That(vi, Does.Contain("đang mở").And.Contain("đóng game"));
    }

    /// <summary>HTTP responses with 404, 5xx, or 403 return distinct bilingual messages instead of "cannot reach the server".</summary>
    [Test]
    public void HttpServerStatus_ReturnsSpecificBilingualMessage()
    {
        var log = Path.Combine(Path.GetTempPath(), "hnmo-test-err.log");

        var ex404 = new HttpRequestException("Not Found", null, HttpStatusCode.NotFound);
        Assert.That(LauncherFailureMessages.FormatException(ex404, LauncherLanguage.English, log), Does.Contain("404").And.Contain("Ask the server host"));
        Assert.That(LauncherFailureMessages.FormatException(ex404, LauncherLanguage.Vietnamese, log), Does.Contain("404").And.Contain("chủ máy chủ"));

        var ex503 = new HttpRequestException("Service Unavailable", null, HttpStatusCode.ServiceUnavailable);
        Assert.That(LauncherFailureMessages.FormatException(ex503, LauncherLanguage.English, log), Does.Contain("503").And.Contain("Try again later"));
        Assert.That(LauncherFailureMessages.FormatException(ex503, LauncherLanguage.Vietnamese, log), Does.Contain("503").And.Contain("thử lại sau"));

        var ex403 = new HttpRequestException("Forbidden", null, HttpStatusCode.Forbidden);
        Assert.That(LauncherFailureMessages.FormatException(ex403, LauncherLanguage.English, log), Does.Contain("403").And.Contain("refused"));
        Assert.That(LauncherFailureMessages.FormatException(ex403, LauncherLanguage.Vietnamese, log), Does.Contain("403").And.Contain("từ chối"));
    }

    /// <summary>Formatting an exception writes the original exception details to the launcher log file.</summary>
    [Test]
    public void FormatException_LogsOriginalException()
    {
        var tempLog = Path.Combine(Path.GetTempPath(), $"hnmo-launcher-err-{Guid.NewGuid():N}.log");
        try
        {
            var ex = new InvalidOperationException("Underlying diagnostic token XYZ-123");
            var shown = LauncherFailureMessages.FormatException(ex, LauncherLanguage.English, tempLog);

            Assert.That(File.Exists(tempLog), Is.True);
            var logged = File.ReadAllText(tempLog);
            Assert.That(logged, Does.Contain("InvalidOperationException"));
            Assert.That(logged, Does.Contain("Underlying diagnostic token XYZ-123"));
            Assert.That(shown, Does.Not.Contain("\n"));
        }
        finally
        {
            if (File.Exists(tempLog))
            {
                File.Delete(tempLog);
            }
        }
    }
}
