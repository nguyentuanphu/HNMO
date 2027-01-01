// <copyright file="StartFailureTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Globalization;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using HNMO.Tray;
using HNMO.Web;
using NUnit.Framework;

/// <summary>
/// Tests that a failed start leaves its reason behind in plain words, and that the save folder gets the rights the database needs.
/// </summary>
[TestFixture]
public class StartFailureTests
{
    private static readonly CultureInfo English = new("en");
    private static readonly CultureInfo Vietnamese = new("vi");
    private string _root = string.Empty;

    /// <summary>Makes a folder for the test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), "hnmo-start-failure-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._root);
    }

    /// <summary>Removes what the test made.</summary>
    [TearDown]
    public void TearDown()
    {
        Directory.Delete(this._root, recursive: true);
        if (File.Exists(StartFailure.FallbackPath(this._root)))
        {
            File.Delete(StartFailure.FallbackPath(this._root));
        }
    }

    /// <summary>The window shows the reason of this start, in the host's language, and the log has the whole error.</summary>
    [Test]
    public void TheReasonReachesTheWindowAndTheLog()
    {
        var started = DateTimeOffset.UtcNow;
        var save = Path.Combine(this._root, "save");
        StartFailure.Report(save, StartFailure.FallbackPath(this._root), new InvalidOperationException("The settings are odd."), started.AddSeconds(1));

        Assert.That(TrayState.ReadStartError(this._root, started, English), Does.Contain("The settings are odd."));
        Assert.That(TrayState.ReadStartError(this._root, started, Vietnamese), Does.StartWith("HNMO dừng vì gặp lỗi"));
        Assert.That(File.ReadAllText(Path.Combine(save, "logs", "launcher.log")), Does.Contain("The settings are odd.").And.Contain(nameof(InvalidOperationException)));

        var (text, log) = TrayState.StoppedMessage(-532462766, TrayState.ReadStartError(this._root, started, English), English);
        Assert.That(text, Does.Contain("The settings are odd.").And.Not.Contain("532462766"));
        Assert.That(log, Is.EqualTo("launcher.log"));
    }

    /// <summary>The reason of an earlier start is not shown for this one; without a reason the number stays.</summary>
    [Test]
    public void TheReasonOfAnEarlierStartIsNotShown()
    {
        var earlier = DateTimeOffset.UtcNow.AddHours(-1);
        StartFailure.Report(Path.Combine(this._root, "save"), StartFailure.FallbackPath(this._root), new InvalidOperationException("Old."), earlier);

        var reason = TrayState.ReadStartError(this._root, DateTimeOffset.UtcNow, English);

        Assert.That(reason, Is.Null);
        Assert.That(TrayState.StoppedMessage(-532462766, reason, English).Text, Does.Contain("532462766"));
    }

    /// <summary>When the save folder can't be written, the window finds the reason in the folder for temporary files.</summary>
    [Test]
    public void TheReasonIsKeptWhenTheSaveFolderCannotBeWritten()
    {
        // A file with the name of the folder: nothing can be written below it.
        var save = Path.Combine(this._root, "save");
        File.WriteAllText(save, "not a folder");
        var started = DateTimeOffset.UtcNow;

        StartFailure.Report(save, StartFailure.FallbackPath(this._root), new UnauthorizedAccessException("Access to the path is denied."), started);

        Assert.That(TrayState.StartErrorFallbackPath(this._root), Is.EqualTo(StartFailure.FallbackPath(this._root)));
        Assert.That(TrayState.ReadStartError(this._root, started, English), Does.Contain("may not write to its folder"));
        Assert.That(TrayState.ReadStartError(this._root, started, Vietnamese), Does.Contain("không có quyền ghi"));
    }

    /// <summary>The two errors a host can solve are explained with the way out; any other keeps its own text.</summary>
    [Test]
    public void ErrorsAHostCanSolveAreExplained()
    {
        var database = new InvalidOperationException("initdb.exe failed: initdb: error: could not change permissions of directory: Permission denied");
        Assert.That(StartFailure.Explain(database, "X")?.En, Does.Contain("may not write to its folder X"));
        Assert.That(StartFailure.Explain(new InvalidOperationException("outer", new UnauthorizedAccessException()), "X")?.Vi, Does.Contain("không có quyền ghi"));
        Assert.That(StartFailure.Explain(new IOException("full", unchecked((int)0x80070070)), "X")?.En, Does.Contain("is full"));
        Assert.That(StartFailure.Explain(new IOException("write: No space left on device"), "X")?.Vi, Does.Contain("đã đầy"));
        Assert.That(StartFailure.Explain(new InvalidOperationException("could not create semaphores: No space left on device"), "X"), Is.Null);
        Assert.That(StartFailure.Explain(new InvalidOperationException("Something else."), "X"), Is.Null);

        var admin = StartFailure.Explain(new InvalidOperationException("Execution of PostgreSQL by a user with administrative permissions is not permitted."), "X");
        Assert.That(admin?.En, Does.Contain("Administrator or SYSTEM").And.Not.Contain("16"));
        Assert.That(admin?.Vi, Does.Contain("Administrator hoặc SYSTEM").And.Not.Contain("16"));

        var stalePid = StartFailure.Explain(new InvalidOperationException("FATAL: lock file \"postmaster.pid\" already exists"), "X");
        Assert.That(stalePid?.En, Does.Contain("postmaster.pid").And.Contain("Restart the computer").And.Not.Contain("16").And.Not.Contain("remove"));
        Assert.That(stalePid?.Vi, Does.Contain("postmaster.pid").And.Contain("khởi động lại máy tính").And.Not.Contain("16").And.Not.Contain("xóa"));

        var portRefused = StartFailure.Explain(new InvalidOperationException("Failed to connect to 127.0.0.1:55432 (SocketException (10061))"), "X");
        Assert.That(portRefused?.En, Does.Contain("55432").And.Not.Contain("16"));
        Assert.That(portRefused?.Vi, Does.Contain("55432").And.Not.Contain("16"));

        // Harmless log mentioning the database port must NOT be treated as a port-bind failure.
        Assert.That(
            StartFailure.Explain(new InvalidOperationException("Listening on 127.0.0.1:55432"), "X"),
            Is.Null);

        // Configured DatabasePort is used instead of hardcoded 55432.
        var customPortRefused = StartFailure.Explain(new InvalidOperationException("Failed to connect to 127.0.0.1:55499 (SocketException (10061))"), "X", 55499);
        Assert.That(customPortRefused?.En, Does.Contain("55499").And.Not.Contain("55432"));
        Assert.That(customPortRefused?.Vi, Does.Contain("55499").And.Not.Contain("55432"));

        // Taken web port must NOT be misattributed to PostgreSQL.
        Assert.That(
            StartFailure.Explain(new InvalidOperationException("Only one usage of each socket address (protocol/network address/port) is normally permitted. (127.0.0.1:8080)"), "X"),
            Is.Null);
    }

    /// <summary>
    /// The web port is taken by another program: HNMO ends with code 1 before it has a log of its own. The window still names
    /// the port, the program and both ways out, in the host's language, and there is a log to open.
    /// </summary>
    [Test]
    public void ATakenWebPortReachesTheWindowAndTheLog()
    {
        var started = DateTimeOffset.UtcNow;
        var save = Path.Combine(this._root, "save");
        var (en, vi) = StartFailure.ExplainTakenWebPort(8080, "nginx (PID 1234)");
        StartFailure.Report(save, StartFailure.FallbackPath(this._root), en, vi, null, started);

        var reason = TrayState.ReadStartError(this._root, started, English);
        Assert.That(reason, Does.Contain("8080").And.Contain("nginx (PID 1234)").And.Contain("WebUrls").And.Contain("hnmo-settings.json"));
        Assert.That(TrayState.ReadStartError(this._root, started, Vietnamese), Does.Contain("cổng 8080: nginx (PID 1234)").And.Contain("WebPort"));
        var (text, log) = TrayState.StoppedMessage(1, reason, English);
        Assert.That(text, Does.StartWith(reason!).And.Not.Contain("code 1"));
        Assert.That(File.ReadAllText(Path.Combine(save, "logs", log)), Does.Contain(en).And.Contain(vi));
        Assert.That(StartFailure.ExplainTakenWebPort(8080, null).En, Does.StartWith("Another program uses port 8080. "));
    }

    /// <summary>Without a log the window doesn't offer to open one, and says what may have ended HNMO.</summary>
    [Test]
    public void WithoutALogTheWindowSaysWhatToDo()
    {
        Assert.That(TrayState.StoppedWithoutLogMessage(1, null, English), Does.Contain("code 1").And.Contain("antivirus").And.Not.Contain("Open the log"));
        Assert.That(TrayState.StoppedWithoutLogMessage(1, null, Vietnamese), Does.Contain("mã 1").And.Contain("diệt virus").And.Not.Contain("Mở nhật ký"));
        Assert.That(TrayState.StoppedWithoutLogMessage(1, "The reason.", English), Is.EqualTo("The reason."));
    }

    /// <summary>Both programs use the same file.</summary>
    [Test]
    public void TheWindowReadsTheFileTheLauncherWrites() => Assert.That(TrayState.StartErrorFileName, Is.EqualTo(StartFailure.FileName));

    /// <summary>
    /// A folder which only administrators and the system may write to: the database would fail there. The user gets rights of
    /// their own, everybody else keeps theirs, and a second call changes nothing.
    /// </summary>
    [Test]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public void AFolderForAdministratorsOnlyGetsTheUsersOwnRights()
    {
        var save = Directory.CreateDirectory(Path.Combine(this._root, "save"));
        var user = WindowsIdentity.GetCurrent().User!;
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags Below = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(administrators, FileSystemRights.FullControl, Below, PropagationFlags.None, AccessControlType.Allow));
        save.SetAccessControl(security);
        Assert.That(FolderRights.HasOwnRights(save.GetAccessControl(AccessControlSections.Access), user), Is.False);

        Assert.That(FolderRights.EnsureForCurrentUser(save.FullName), Is.True);

        var after = save.GetAccessControl(AccessControlSections.Access);
        Assert.That(FolderRights.HasOwnRights(after, user), Is.True);
        Assert.That(
            after.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r => r.IdentityReference.Equals(administrators)),
            Is.True);
        File.WriteAllText(Path.Combine(save.FullName, "a.txt"), "a");
        Assert.That(FolderRights.EnsureForCurrentUser(save.FullName), Is.False);
    }
}
