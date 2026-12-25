// <copyright file="TestAccountListTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Trades;

using System.IO;

/// <summary>Tests for <see cref="TestAccountList"/>.</summary>
[TestFixture]
internal sealed class TestAccountListTests
{
    private string _path = string.Empty;

    /// <summary>Chooses a file.</summary>
    [SetUp]
    public void SetUp() => this._path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");

    /// <summary>Removes it.</summary>
    [TearDown]
    public void TearDown() => File.Delete(this._path);

    /// <summary>Only the names in the file count, and a change of the file counts at once.</summary>
    [Test]
    public void Names()
    {
        var list = new TestAccountList(this._path);
        Assert.That(list.Contains("test0"), Is.False);
        File.WriteAllText(this._path, """["Test1", "gmtest"]""");
        Assert.That((list.Contains("test0"), list.Contains("tEST1"), list.Contains("gmtest")), Is.EqualTo((false, true, true)));
        File.WriteAllText(this._path, """["test0"]""");
        Assert.That((list.Contains("test0"), list.Contains("test1")), Is.EqualTo((true, false)));
        File.WriteAllText(this._path, "[]");
        Assert.That(list.Contains("test0"), Is.False);
    }

    /// <summary>The file survives a restart. Without it there are no test accounts.</summary>
    [Test]
    public void Restart()
    {
        File.WriteAllText(this._path, """["test1"]""");
        var list = new TestAccountList(this._path);
        Assert.That(list.Contains("test1"), Is.True);
        File.Delete(this._path);
        Assert.That(list.Contains("test1"), Is.False);
    }

    /// <summary>A file which is only half written doesn't change anything.</summary>
    /// <param name="content">What is in it.</param>
    [TestCase("""["test2", """)]
    [TestCase("")]
    [TestCase("""{"test2": 1}""")]
    public void BrokenFile(string content)
    {
        File.WriteAllText(this._path, """["test1"]""");
        var list = new TestAccountList(this._path);
        Assert.That(list.Contains("test1"), Is.True);
        File.WriteAllText(this._path, content);
        Assert.That((list.Contains("test1"), list.Contains("test2")), Is.EqualTo((true, false)));
        File.WriteAllText(this._path, """["test2", "test3"]""");
        Assert.That((list.Contains("test1"), list.Contains("test2")), Is.EqualTo((false, true)));
    }

    /// <summary>The rules ask the list, not the name.</summary>
    [Test]
    public void Restrictions()
    {
        File.WriteAllText(this._path, """["somebody"]""");
        var rules = new PlayerRestrictions(new TestAccountList(this._path));
        Assert.That(new[] { "test0", "gm", "quest1", "somebody" }.Where(x => rules.IsTestAccount(new Persistence.BasicModel.Account { LoginName = x })), Is.EqualTo(new[] { "somebody" }));
        Assert.That(rules.IsTestAccount(null), Is.False);
        Assert.That(PlayerRestrictions.Instance.IsTestAccount(new Persistence.BasicModel.Account { LoginName = "somebody" }), Is.False);
    }
}
