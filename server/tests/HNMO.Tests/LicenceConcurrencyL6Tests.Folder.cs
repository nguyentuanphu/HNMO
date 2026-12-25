// <copyright file="LicenceConcurrencyL6Tests.Folder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text;
using HNMO.GameLogic;
using HNMO.Interfaces;

/// <summary>The licence is kept in the hub's state file, and the file of version 1.0.8 is taken over (i457).</summary>
public partial class LicenceConcurrencyL6Tests
{
    private string OldFile => Path.Combine(this._tempDir.FullName, "license.hnmo");

    /// <summary>The file of 1.0.8 is taken over, and it isn't needed any more after that.</summary>
    [Test]
    public void Folder_TheFileOf108IsTakenOver()
    {
        var licence = this.PlanInFile("lic-move");

        Assert.That(FolderLicence.Read([this.OldFile], out var isUnreadable), Is.EqualTo(licence));
        Assert.That(isUnreadable, Is.False);
        Assert.That(FolderLicenceFiles.IsTakenOver(DeveloperHub.StateFile!, licence), Is.True);

        File.Delete(this.OldFile);
        Assert.That(FolderLicence.Read([this.OldFile], out _), Is.EqualTo(licence));
    }

    /// <summary>A file which is no licence, or a newer content nobody took over, is never marked as done.</summary>
    [Test]
    public void Folder_AFileWhichIsNoLicenceIsLeftAlone()
    {
        File.WriteAllText(this.OldFile, "half written");

        Assert.That(FolderLicence.Read([this.OldFile], out _), Is.EqualTo(Encoding.UTF8.GetBytes("half written")), "it is still shown as a broken one");
        Assert.That(FolderLicenceFiles.IsTakenOver(DeveloperHub.StateFile!, File.ReadAllBytes(this.OldFile)), Is.False);
        Assert.That(FolderLicenceFiles.ReadStored(DeveloperHub.StateFile!), Is.Null);
    }

    /// <summary>A licence the hub gave later isn't replaced by the old file, which may still lie there.</summary>
    [Test]
    public void Folder_TheOldFileNeverReplacesANewerLicence()
    {
        this.PlanInFile("lic-newer");
        FolderLicence.Read([this.OldFile], out _);
        var newer = Encoding.UTF8.GetString(this.UsePlan("lic-from-hub"));
        FolderLicence.Store(newer);

        Assert.That(FolderLicence.Read([this.OldFile], out _), Is.EqualTo(Encoding.UTF8.GetBytes(newer)));
    }

    /// <summary>The same licence stored before the file was seen: the file counts as taken over.</summary>
    [Test]
    public void Folder_ACopyOfTheStoredLicenceIsKnown()
    {
        var licence = this.PlanInFile("lic-same");
        FolderLicence.Store(Encoding.UTF8.GetString(licence));
        Assert.That(FolderLicenceFiles.IsTakenOver(DeveloperHub.StateFile!, licence), Is.False);

        FolderLicence.Read([this.OldFile], out _);

        Assert.That(FolderLicenceFiles.IsTakenOver(DeveloperHub.StateFile!, licence), Is.True);
    }

    /// <summary>A lost or damaged state file doesn't lose the licence.</summary>
    /// <param name="isDamaged">Whether the file is damaged; else it is gone.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Folder_TheLicenceOutlivesTheStateFile(bool isDamaged)
    {
        var licence = this.UsePlan("lic-kept");
        FolderLicence.Store(Encoding.UTF8.GetString(licence));
        if (isDamaged)
        {
            File.WriteAllText(DeveloperHub.StateFile!, "{ \"Licence\": \"cut");
        }
        else
        {
            File.Delete(DeveloperHub.StateFile!);
        }

        Assert.That(FolderLicence.Read([], out _), Is.EqualTo(licence));
        DeveloperHub.ChangeState(state => state.HostName = "again");
        Assert.That(FolderLicence.Read([], out _), Is.EqualTo(licence), "also after the file was written anew without it");
    }

    /// <summary>
    /// The power went off, or the disk was full, between the write of the state file and that of the second copy: the next
    /// reading brings the copy up to date, and until then the file of 1.0.8 stays.
    /// </summary>
    /// <param name="copy">What the second copy has; <c>null</c> when it is missing.</param>
    [TestCase(null)]
    [TestCase("an older licence")]
    public void Folder_ACopyLeftBehindIsRenewed(string? copy)
    {
        var licence = this.PlanInFile("lic-copy");
        FolderLicence.Read([this.OldFile], out _);
        var copyFile = FolderLicenceFiles.CopyOf(DeveloperHub.StateFile!);
        if (copy is null)
        {
            File.Delete(copyFile);
        }
        else
        {
            File.WriteAllText(copyFile, copy);
        }

        Assert.That(FolderLicenceFiles.IsTakenOver(DeveloperHub.StateFile!, licence), Is.False, "the old file is still needed");

        Assert.That(FolderLicence.Read([this.OldFile], out _), Is.EqualTo(licence));

        Assert.That(File.ReadAllBytes(copyFile), Is.EqualTo(licence));
        Assert.That(FolderLicenceFiles.IsTakenOver(DeveloperHub.StateFile!, licence), Is.True);
    }

    /// <summary>The copy can't be written: the licence is stored all the same, and nobody is told that nothing was changed.</summary>
    [Test]
    public void Folder_ACopyWhichCannotBeWrittenDoesNotRefuseTheLicence()
    {
        var licence = this.UsePlan("lic-no-copy");
        Directory.CreateDirectory(FolderLicenceFiles.CopyOf(DeveloperHub.StateFile!));

        Assert.That(() => FolderLicence.Store(Encoding.UTF8.GetString(licence)), Throws.Nothing);

        Assert.That(FolderLicence.Read([], out _), Is.EqualTo(licence));
    }

    /// <summary>A backup never brings an older licence back, and one from 1.0.8 takes none away.</summary>
    /// <param name="restored">The state file in the backup.</param>
    [TestCase("{\"HostName\":\"old\"}")]
    [TestCase("{\"HostName\":\"old\",\"Licence\":\"an older one\",\"TakenLicenceFile\":\"AA\"}")]
    public void Folder_ARestoreKeepsTheLicenceOfNow(string restored)
    {
        var licence = Encoding.UTF8.GetString(this.UsePlan("lic-now"));
        FolderLicence.Store(licence);

        File.WriteAllBytes(DeveloperHub.StateFile!, FolderLicenceFiles.KeepLicenceOf(DeveloperHub.StateFile!, Encoding.UTF8.GetBytes(restored)));

        Assert.That(DeveloperHub.ReadState().Licence, Is.EqualTo(licence));
        Assert.That(DeveloperHub.ReadState().HostName, Is.EqualTo("old"));
    }

    /// <summary>Another program holding the state file isn't the same as having no licence.</summary>
    [Test]
    [Platform("Win", Reason = "Only Windows keeps others from reading an open file.")]
    public void Folder_AHeldStateFileIsUnreadableNotEmpty()
    {
        FolderLicence.Store(Encoding.UTF8.GetString(this.UsePlan("lic-held-state")));
        using var holder = new FileStream(DeveloperHub.StateFile!, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.That(FolderLicence.Read([], out var isUnreadable, TimeSpan.Zero), Is.Null);
        Assert.That(isUnreadable, Is.True);
    }

    private byte[] PlanInFile(string id)
    {
        var licence = this.UsePlan(id);
        File.WriteAllBytes(this.OldFile, licence);
        return licence;
    }
}
