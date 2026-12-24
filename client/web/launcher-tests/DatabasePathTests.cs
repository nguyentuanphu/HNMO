// The database of a folder whose path has letters PostgreSQL can't read: it's reached through a folder link.
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class DatabasePathTests
{
    private string _root = string.Empty;
    private string _linkFolder = string.Empty;
    private int _made;
    private readonly HashSet<string> _foreign = [];

    [SetUp]
    public void SetUp()
    {
        this._root = Directory.CreateTempSubdirectory("hnmo-database-path").FullName;
        this._linkFolder = Directory.CreateDirectory(Path.Combine(this._root, "links")).FullName;
        this._made = 0;
        this._foreign.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._linkFolder))
        {
            foreach (var link in Directory.GetDirectories(this._linkFolder).Where(l => new DirectoryInfo(l).LinkTarget is not null))
            {
                Directory.Delete(link, recursive: false);
            }
        }

        Directory.Delete(this._root, recursive: true);
    }

    [Test]
    public void APlainPathStaysAsItIsAndNoLinkIsMade()
    {
        var folder = Directory.CreateDirectory(Path.Combine(this._root, "My HNMO", "save")).FullName;
        Assert.That(this.Links().For(folder), Is.EqualTo(folder));
        Assert.That(this._made, Is.Zero);
    }

    [Test]
    public void AFolderWithVietnameseLettersIsReachedThroughOneLink()
    {
        var top = Directory.CreateDirectory(Path.Combine(this._root, "Trò chơi của Phú")).FullName;
        var save = Directory.CreateDirectory(Path.Combine(top, "HNMO", "save", "database")).FullName;
        var links = this.Links();

        var database = links.For(save);
        var log = links.For(Path.Combine(top, "HNMO", "save", "logs", "not-there-yet.log"));

        Assert.That(System.Text.Ascii.IsValid(database), Is.True, database);
        Assert.That(System.Text.Ascii.IsValid(log), Is.True, log);
        File.WriteAllText(Path.Combine(database, "PG_VERSION"), "16");
        Assert.That(File.ReadAllText(Path.Combine(save, "PG_VERSION")), Is.EqualTo("16"), "the same folder");
        Assert.That(this._made, Is.EqualTo(1));
        Assert.That(this.Links().For(save), Is.EqualTo(database), "the next start uses the same link");
        Assert.That(this._made, Is.EqualTo(1));
    }

    [Test]
    public void ALinkRemovedWhileHnmoRunsIsMadeAgain()
    {
        var folder = Directory.CreateDirectory(Path.Combine(this._root, "Máy chủ")).FullName;
        var links = this.Links();
        var link = links.For(folder);
        Directory.Delete(link, recursive: false);
        Assert.That(links.For(folder), Is.EqualTo(link));
        Assert.That(Directory.Exists(link), Is.True);
    }

    [Test]
    public void ANameTakenBySomethingElseIsLeftAlone()
    {
        var folder = Directory.CreateDirectory(Path.Combine(this._root, "Máy chủ")).FullName;
        var first = this.Links().For(folder);
        Directory.Delete(first, recursive: false);
        Directory.CreateDirectory(first);
        File.WriteAllText(Path.Combine(first, "mine.txt"), "kept");

        var second = this.Links().For(folder);

        Assert.That(second, Is.Not.EqualTo(first));
        Assert.That(new DirectoryInfo(second).LinkTarget, Is.Not.Null);
        Assert.That(File.Exists(Path.Combine(first, "mine.txt")), Is.True);
    }

    [Test]
    public void ALinkOfAnotherUserIsNeitherUsedNorRemoved()
    {
        var folder = Directory.CreateDirectory(Path.Combine(this._root, "Máy chủ")).FullName;
        var foreign = this.Links().For(folder);
        this._foreign.Add(foreign);
        var own = this.Links().For(folder);
        Assert.That(own, Is.Not.EqualTo(foreign));

        Directory.Delete(folder);
        this.Links().RemoveLeftOver(NullLogger.Instance);
        Assert.That(new DirectoryInfo(foreign).LinkTarget, Is.Not.Null);
        Assert.That(new DirectoryInfo(own).LinkTarget, Is.Null);
    }

    [Test]
    public void AFolderOnAnotherComputerNeverGetsALink()
    {
        var folder = Directory.CreateDirectory(Path.Combine(this._root, "Máy chủ")).FullName;
        Action<string, string> never = (_, _) => Assert.Fail("a link was made");
        Assert.That(new DatabasePath.DatabasePathLinks(() => this._linkFolder, never, _ => true, _ => false, _ => true).For(folder), Is.EqualTo(folder));
        Assert.Throws<InvalidOperationException>(() => new DatabasePath.DatabasePathLinks(() => this._linkFolder, never, _ => false, _ => false, _ => true).For(folder));
    }

    [Test]
    public void ALinkWhichLeadsNowhereIsNotUsed()
    {
        var folder = Directory.CreateDirectory(Path.Combine(this._root, "Máy chủ")).FullName;
        var gone = Path.Combine(this._root, "Đi đâu");
        var links = new DatabasePath.DatabasePathLinks(() => this._linkFolder, (link, _) => Directory.CreateSymbolicLink(link, gone), _ => false, _ => true, _ => true);
        Assert.Throws<InvalidOperationException>(() => links.For(folder));
    }

    [Test]
    public void OnlyLinksWhoseFolderIsGoneAreRemoved()
    {
        var gone = Directory.CreateDirectory(Path.Combine(this._root, "Đã xóa")).FullName;
        var kept = Directory.CreateDirectory(Path.Combine(this._root, "Còn đây")).FullName;
        var links = this.Links();
        var goneLink = links.For(gone);
        var keptLink = links.For(kept);
        File.WriteAllText(Path.Combine(kept, "save.txt"), "kept");
        var folder = Directory.CreateDirectory(Path.Combine(this._linkFolder, "HNMO-link-folder")).FullName;
        Directory.Delete(gone);

        links.RemoveLeftOver(NullLogger.Instance);

        Assert.That(new DirectoryInfo(goneLink).LinkTarget, Is.Null);
        Assert.That(File.ReadAllText(Path.Combine(keptLink, "save.txt")), Is.EqualTo("kept"));
        Assert.That(Directory.Exists(folder), Is.True);
    }

    [Test]
    public void WithoutALinkAReadablePathIsUsedAndAnUnreadableOneTellsTheHostWhatToDo()
    {
        var folder = Directory.CreateDirectory(Path.Combine(this._root, "Máy chủ")).FullName;
        Action<string, string> refuse = (_, _) => throw new UnauthorizedAccessException("refused");

        Assert.That(new DatabasePath.DatabasePathLinks(() => this._linkFolder, refuse, _ => true, _ => true, _ => true).For(folder), Is.EqualTo(folder));
        var error = Assert.Throws<InvalidOperationException>(() => new DatabasePath.DatabasePathLinks(() => this._linkFolder, refuse, _ => false, _ => true, _ => true).For(folder));
        Assert.That(error!.Message, Does.Contain("move the whole HNMO folder").And.Contain("chuyển cả thư mục HNMO").And.Contain("refused"));
    }

    [Test]
    public void TheJunctionDataHasTheSystemsLayout()
    {
        var target = string.Join('\\', "C:", "Trò");
        var data = DatabasePath.JunctionData(target);
        Assert.That(BitConverter.ToUInt32(data, 0), Is.EqualTo(0xA0000003));
        Assert.That(BitConverter.ToUInt16(data, 4), Is.EqualTo(data.Length - 8));
        var systemLength = BitConverter.ToUInt16(data, 10);
        Assert.That(System.Text.Encoding.Unicode.GetString(data, 16, systemLength), Is.EqualTo(@"\??\" + target));
        Assert.That(System.Text.Encoding.Unicode.GetString(data, 16 + BitConverter.ToUInt16(data, 12), BitConverter.ToUInt16(data, 14)), Is.EqualTo(target));
    }

    [Test]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public void OnWindowsARealJunctionIsMade()
    {
        var folder = Directory.CreateDirectory(Path.Combine(this._root, "Trò chơi", "save")).FullName;
        File.WriteAllText(Path.Combine(folder, "PG_VERSION"), "16");
        var path = DatabasePath.For(folder);
        Assert.That(System.Text.Ascii.IsValid(path), Is.True, path);
        Assert.That(File.ReadAllText(Path.Combine(path, "PG_VERSION")), Is.EqualTo("16"));
        Directory.Delete(Path.Combine(this._root, "Trò chơi"), recursive: true);
        DatabasePath.RemoveLeftOverLinks(NullLogger.Instance);
        Assert.That(new DirectoryInfo(Path.GetDirectoryName(path)!).LinkTarget, Is.Null);
    }

    private DatabasePath.DatabasePathLinks Links() => new(
        () => this._linkFolder,
        (link, target) =>
        {
            this._made++;
            Directory.CreateSymbolicLink(link, target);
        },
        _ => false,
        _ => true,
        link => !this._foreign.Contains(link));
}
