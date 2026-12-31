// <copyright file="Batch54HostSettingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameLogic.Limits;
using HNMO.Interfaces;
using HNMO.LoginServer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Tests Batch #54 host configuration wiring for concurrent cross-season login.</summary>
[TestFixture]
internal sealed class Batch54HostSettingsTests
{
    /// <summary>Verifies <see cref="RealmServices"/> defaults <c>AllowSameAccountAcrossSeasons</c> to <c>true</c> and honors <c>false</c> from configuration.</summary>
    /// <param name="configuredValue">Optional configuration value for <c>SharedAccountStore:AllowSameAccountAcrossSeasons</c>.</param>
    /// <param name="expected">Expected resolved setting on both <see cref="ILoginRules"/> and <see cref="LoginServer"/>.</param>
    [TestCase(null, true)]
    [TestCase("true", true)]
    [TestCase("false", false)]
    public void Item7_RealmServicesWiresAllowSameAccountAcrossSeasons(string? configuredValue, bool expected)
    {
        var values = new Dictionary<string, string?>();
        if (configuredValue is not null)
        {
            values["SharedAccountStore:AllowSameAccountAcrossSeasons"] = configuredValue;
        }

        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var options = new StartupOptions(["-demo"], _ => null);
        var services = new ServiceCollection();
        services.AddRealm(new RealmProfile("s9"), ["-demo"], options, config, new HostExtensions());

        using var sp = services.BuildServiceProvider();
        var rules = sp.GetRequiredService<ILoginRules>();
        var loginServer = (LoginServer)sp.GetRequiredService<ILoginServer>();

        Assert.Multiple(() =>
        {
            Assert.That(rules.AllowSameAccountAcrossSeasons, Is.EqualTo(expected));
            Assert.That(loginServer.AllowSameAccountAcrossSeasons, Is.EqualTo(expected));
        });
    }
}
