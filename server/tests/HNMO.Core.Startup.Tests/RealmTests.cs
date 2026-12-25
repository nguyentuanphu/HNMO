// <copyright file="RealmTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.IO;
using HNMO.GameLogic;

/// <summary>Tests for <see cref="RealmCheck"/> and <see cref="RealmProfile"/>.</summary>
[TestFixture]
internal class RealmTests
{
    [TestCase("SEA-01")]
    [TestCase("SEA-02")]
    [TestCase("SEA-03")]
    [TestCase("SEA-04")]
    public void NameOfTheRealm(string id)
    {
        var name = Cases.Input(id).GetProperty("HNMO_SEASON").GetString();
        using var error = new StringWriter();
        Assert.That(RealmCheck.GetExitCode(name, error), Is.Null);
        Assert.That(error.ToString(), Is.Empty);
        var realm = new RealmProfile(name);
        Assert.That(realm.Season, Is.EqualTo(Cases.Expected(id).GetProperty("season").GetString()));
        Assert.That(realm.IsSecondary, Is.EqualTo(Cases.Expected(id).GetProperty("isSecondary").GetBoolean()));
    }

    [TestCase("")]
    [TestCase("  ")]
    [TestCase("s6")]
    public void FirstRealm(string name)
    {
        using var error = new StringWriter();
        Assert.That(RealmCheck.GetExitCode(name, error), Is.Null);
        Assert.That(new RealmProfile(name).IsSecondary, Is.False);
    }

    [Test]
    public void UnknownRealm()
    {
        using var error = new StringWriter();
        var name = Cases.Input("SEA-05").GetProperty("HNMO_SEASON").GetString();
        Assert.That(RealmCheck.GetExitCode(name, error), Is.EqualTo(Cases.Expected("SEA-05").GetProperty("exitCode").GetInt32()));
        var lines = error.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.That(lines, Has.Length.EqualTo(2));
        Assert.That(lines[0], Does.Contain("Allowed values"));
        Assert.That(lines[1], Does.Contain("Các giá trị được phép"));
        foreach (var allowed in Cases.Expected("SEA-05").Texts("containsAllowedValues"))
        {
            Assert.That(lines, Is.All.Contains(allowed));
        }

        Assert.That(lines, Is.All.Contains(name!));
        Assert.Throws<ArgumentException>(() => _ = new RealmProfile(name));
    }

    [TestCase("RLM-01", RealmKind.SeasonSix)]
    [TestCase("RLM-02", RealmKind.SeasonNine)]
    [TestCase("RLM-03", RealmKind.Arena)]
    [TestCase("RLM-04", RealmKind.Classic)]
    public void TableOfRealms(string id, RealmKind kind)
    {
        var (input, expected) = (Cases.Input(id), Cases.Expected(id));
        var realm = new RealmProfile(input.GetProperty("season").GetString());
        Assert.Multiple(() =>
        {
            Assert.That(realm.Kind, Is.EqualTo(kind));
            Assert.That(realm.DatabaseName, Is.EqualTo(expected.GetProperty("databaseName").GetString()));
            Assert.That(realm.PortOffset, Is.EqualTo(expected.GetProperty("portOffset").GetInt32()));
            Assert.That(input.GetProperty("baseConnectPort").GetInt32() + realm.PortOffset, Is.EqualTo(expected.GetProperty("connectPort").GetInt32()));
            Assert.That(input.GetProperty("baseChatPort").GetInt32() + realm.PortOffset, Is.EqualTo(expected.GetProperty("chatPort").GetInt32()));
            Assert.That(realm.AdminPortOffset, Is.EqualTo(expected.GetProperty("adminPortOffset").GetInt32()));
            Assert.That(input.GetProperty("baseAdminPort").GetInt32() + realm.AdminPortOffset, Is.EqualTo(expected.GetProperty("adminPort").GetInt32()));
            Assert.That(realm.GetLogPath(), Is.EqualTo(expected.GetProperty("serilogPath").GetString()));
            Assert.That(realm.DefaultDataVersion, Is.EqualTo(expected.GetProperty("defaultDataVersion").GetString()).IgnoreCase);
        });
    }

    [TestCase("logs/other.txt", "logs/other.txt")]
    [TestCase("/var/hnmo/logs/log.txt", "/var/hnmo/logs/log-s9.txt")]
    [TestCase("logs\\log.txt", "logs\\log-s9.txt")]
    public void OnlyTheUsualLogMoves(string path, string expected)
    {
        Assert.That(new RealmProfile("s9").GetLogPath(path), Is.EqualTo(expected));
        Assert.That(new RealmProfile("s6").GetLogPath(path), Is.EqualTo(path));
    }
}
