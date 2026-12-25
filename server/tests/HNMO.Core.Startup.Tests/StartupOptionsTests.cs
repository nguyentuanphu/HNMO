// <copyright file="StartupOptionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Text.Json;
using HNMO.Interfaces;

/// <summary>Tests for <see cref="StartupOptions"/>, <see cref="StartupDevPreset"/> and <see cref="DeveloperHubAddress"/>.</summary>
[TestFixture]
internal class StartupOptionsTests
{
    [TestCase("CLI-01")]
    [TestCase("CLI-02")]
    [TestCase("CLI-03")]
    public void ArgumentsOfADeveloper(string id)
    {
        var environment = Cases.Input(id).GetProperty("env").Deserialize<Dictionary<string, string?>>()!;
        Assert.That(StartupDevPreset.NormalizeArgs(Cases.Input(id).Texts("args"), environment.GetValueOrDefault), Is.EqualTo(Cases.Expected(id).Texts("normalizedArgs")));
    }

    [TestCase("1", true)]
    [TestCase(" YES ", true)]
    [TestCase("True", true)]
    [TestCase("0", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void VariableOfADeveloper(string? value, bool isWanted)
        => Assert.That(StartupDevPreset.NormalizeArgs(["-demo"], x => x == "HNMO_DEV_FAST" ? value : null), Is.EqualTo(isWanted ? ["-demo", "-autostart", "-resolveIP:loopback"] : new[] { "-demo" }));

    [Test]
    public void ArgumentsAreNotAddedTwice()
        => Assert.That(StartupDevPreset.NormalizeArgs(["-DevFast", "-AutoStart", "-resolveip:local"], _ => null), Is.EqualTo(new[] { "-AutoStart", "-resolveip:local" }));

    [Test]
    public void Arguments()
    {
        var options = Create(["-Reinit", "-VERSION: 0.97D "]);
        Assert.That((options.IsDemo, options.Reinitialize, options.AutoStart, options.DataVersion), Is.EqualTo((false, true, false, "0.97D")));
        options = Create(["-AUTOSTART", "-version:"]);
        Assert.That((options.IsDemo, options.Reinitialize, options.AutoStart, options.DataVersion), Is.EqualTo((false, false, true, (string?)null)));
        options = Create(["-Demo"]);
        Assert.That((options.IsDemo, options.Reinitialize, options.AutoStart, options.DataVersion), Is.EqualTo((true, false, true, (string?)null)));
    }

    [TestCase(null, 0)]
    [TestCase(" ", 0)]
    [TestCase("3000", 3000)]
    [TestCase(" -5 ", -5)]
    public void OffsetOfThePorts(string? value, int expected) => Assert.That(Create([], ("HNMO_PORT_OFFSET", value)).PortOffset, Is.EqualTo(expected));

    [TestCase("many")]
    [TestCase("1.5")]
    [TestCase("99999999999")]
    public void WrongOffsetOfThePorts(string value)
        => Assert.That(() => Create([], ("HNMO_PORT_OFFSET", value)).PortOffset, Throws.TypeOf<StartupCancelledException>().With.Message.Contains(value));

    [TestCase(null, false)]
    [TestCase("0", false)]
    [TestCase("yes", false)]
    [TestCase("1", true)]
    [TestCase("TRUE", false)]
    [TestCase(" 1", false)]
    public void AccountsForTests(string? value, bool expected)
    {
        Assert.That(Create([], ("HNMO_TEST_ACCOUNTS", value)).CreateTestAccounts, Is.EqualTo(expected));
        Assert.That(Create(["-demo"], ("HNMO_TEST_ACCOUNTS", value)).CreateTestAccounts, Is.True);
    }

    /// <summary>Only in memory, and only with exactly this variable.</summary>
    /// <param name="value">The value.</param>
    /// <param name="expected">Whether they are wanted.</param>
    [TestCase(null, false)]
    [TestCase("true", false)]
    [TestCase("1", true)]
    public void AccountsForTestsOfGuilds(string? value, bool expected)
    {
        Assert.That(Create(["-demo"], ("HNMO_SOCIAL_TEST_ACCOUNTS", value)).CreateSocialTestAccounts, Is.EqualTo(expected));
        Assert.That(Create(["-reinit"], ("HNMO_SOCIAL_TEST_ACCOUNTS", value), ("HNMO_TEST_ACCOUNTS", "1")).CreateSocialTestAccounts, Is.False);
    }

    [Test]
    public void AddressOfTheHub()
        => Assert.That(Cases.Input("HUB-01").Texts("values").Select(DeveloperHubAddress.Resolve), Is.EqualTo(Cases.Expected("HUB-01").Texts("resolved")));

    [TestCase("http://127.0.0.1:80", true)]
    [TestCase("http://[::1]:80", true)]
    [TestCase("ftp://localhost", false)]
    [TestCase("hub", false)]
    [TestCase("http://192.168.0.1", false)]
    public void OnlySafeAddresses(string value, bool isAllowed)
    {
        Assert.That(() => DeveloperHubAddress.Resolve(value), isAllowed ? Is.EqualTo(value) : Throws.ArgumentException);
        Assert.That(Cases.Expected("HUB-02").GetProperty("throws").GetString(), Is.EqualTo(nameof(ArgumentException)));
        Assert.Throws<ArgumentException>(() => DeveloperHubAddress.Resolve(Cases.Input("HUB-02").GetProperty("value").GetString()));
    }

    private static StartupOptions Create(string[] args, params (string Name, string? Value)[] variables)
        => new(args, x => variables.FirstOrDefault(y => y.Name == x).Value);
}
