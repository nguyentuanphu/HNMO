// <copyright file="UxUndo27Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.IO;
using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>
/// UX-UNDO-27 tests for <see cref="PanelMultiFileSaveCoordinator"/>:
/// all-succeed atomic commit, fail-on-second-file rollback parity, partial-permission failure, and EN/VI error parity.
/// </summary>
[TestFixture]
public class UxUndo27Tests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-ux-undo-27-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (!Directory.Exists(this._tempDir))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(this._tempDir, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(this._tempDir, recursive: true);
    }

    [Test]
    public void AllSucceed_CommitsEveryFileAtomically_WithoutLeftoverTempFiles()
    {
        var realmFile = Path.Combine(this._tempDir, "realm.json");
        var ratesFile = Path.Combine(this._tempDir, "rates.json");
        var shopsFile = Path.Combine(this._tempDir, "shops.json");

        File.WriteAllText(realmFile, "{\"Name\":\"Old\"}");
        File.WriteAllText(ratesFile, "{\"Exp\":1}");

        var result = PanelMultiFileSaveCoordinator.ExecuteTransaction(
        [
            new(realmFile, "{\"Name\":\"Season6\"}"),
            new(ratesFile, "{\"Exp\":5}"),
            new(shopsFile, "{\"Tax\":0.1}"),
        ]);

        Assert.That(result.Succeeded, Is.True);
        Assert.That(result.FilesCommitted, Is.EqualTo(3));
        Assert.That(result.RolledBack, Is.False);
        Assert.That(File.ReadAllText(realmFile), Is.EqualTo("{\"Name\":\"Season6\"}"));
        Assert.That(File.ReadAllText(ratesFile), Is.EqualTo("{\"Exp\":5}"));
        Assert.That(File.ReadAllText(shopsFile), Is.EqualTo("{\"Tax\":0.1}"));
        Assert.That(Directory.GetFiles(this._tempDir, ".*.tmp"), Is.Empty);
    }

    [Test]
    public void FailOnSecondFile_RollsBackFirstFile_ToExactPreSaveSnapshot()
    {
        var file1 = Path.Combine(this._tempDir, "realm.json");
        var file2 = Path.Combine(this._tempDir, "rates.json");
        var file3 = Path.Combine(this._tempDir, "shops.json");

        File.WriteAllText(file1, "{\"Name\":\"OriginalRealm\"}");
        File.WriteAllText(file2, "{\"Exp\":1}");
        File.SetAttributes(file2, FileAttributes.ReadOnly);

        var result = PanelMultiFileSaveCoordinator.ExecuteTransaction(
        [
            new(file1, "{\"Name\":\"NewRealm\"}"),
            new(file2, "{\"Exp\":99}"),
            new(file3, "{\"Tax\":0.2}"),
        ]);

        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.RolledBack, Is.True);
        Assert.That(result.FilesCommitted, Is.EqualTo(0));
        Assert.That(result.FailedPath, Is.EqualTo(file2));
        Assert.That(result.MessageEn, Does.Contain("rolled back 1").And.Contain("rates.json"));
        Assert.That(result.MessageVi, Does.Contain("đã khôi phục 1").And.Contain("rates.json"));

        // File #1 rolled back to exact original, file #2 untouched, file #3 not created.
        Assert.That(File.ReadAllText(file1), Is.EqualTo("{\"Name\":\"OriginalRealm\"}"));
        Assert.That(File.ReadAllText(file2), Is.EqualTo("{\"Exp\":1}"));
        Assert.That(File.Exists(file3), Is.False);
        Assert.That(Directory.GetFiles(this._tempDir, ".*.tmp"), Is.Empty);
    }

    [Test]
    public void PartialPermissionFailure_WhenFirstFileIsNewAndSecondIsReadOnly_DeletesNewFirstFile()
    {
        var newFile1 = Path.Combine(this._tempDir, "new-override.json");
        var lockedFile2 = Path.Combine(this._tempDir, "locked.json");

        File.WriteAllText(lockedFile2, "{\"Locked\":true}");
        File.SetAttributes(lockedFile2, FileAttributes.ReadOnly);

        var result = PanelMultiFileSaveCoordinator.ExecuteTransaction(
        [
            new(newFile1, "{\"Override\":1}"),
            new(lockedFile2, "{\"Locked\":false}"),
        ]);

        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.RolledBack, Is.True);
        Assert.That(File.Exists(newFile1), Is.False);
        Assert.That(File.ReadAllText(lockedFile2), Is.EqualTo("{\"Locked\":true}"));
    }
}
