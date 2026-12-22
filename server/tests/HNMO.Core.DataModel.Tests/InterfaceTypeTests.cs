// <copyright file="InterfaceTypeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.Reflection;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>Tests what the data model takes from the interfaces and the plug-ins.</summary>
[TestFixture]
internal class InterfaceTypeTests
{
    /// <summary>DM-041 for the settings of the connect server.</summary>
    [Test]
    public void MissingSettingsAreTold()
    {
        IConnectServerSettings settings = new ConnectServerDefinition();
        Assert.That(() => settings.Client, Throws.InvalidOperationException.With.Message.EqualTo("ConnectServerDefinition.Client not initialized."));
        Assert.That(() => settings.CurrentPatchVersion, Throws.InvalidOperationException.With.Message.EqualTo("Patch Version is not initialized"));

        var client = new GameClientDefinition();
        var definition = new ConnectServerDefinition { Id = Guid.NewGuid(), Client = client };
        definition.InitializeDefaults();
        settings = definition;
        Assert.That(settings.Client, Is.SameAs(client));
        Assert.That(settings.CurrentPatchVersion, Is.SameAs(definition.CurrentPatchVersion));
        Assert.That(settings.ConfigurationId, Is.EqualTo(definition.Id));
        definition.CurrentPatchVersion = [];
        Assert.That(settings.CurrentPatchVersion, Is.Empty, "An empty version isn't missing.");
    }

    /// <summary>DM-041 for the version of the client.</summary>
    [Test]
    public void MissingClientVersionIsTold()
    {
        var client = new GameClientDefinition { Season = 6, Episode = 3, Description = "Client" };
        IGameClientVersion version = client;
        Assert.That(() => version.Version, Throws.InvalidOperationException.With.Message.EqualTo("Version not initialized."));
        Assert.That(() => version.Serial, Throws.InvalidOperationException.With.Message.EqualTo("Serial not initialized."));
        client.Version = [1, 2];
        client.Serial = [3];
        Assert.That(version.Version, Is.SameAs(client.Version));
        Assert.That(version.Serial, Is.SameAs(client.Serial));
        client.Version = [];
        client.Serial = [];
        Assert.That((version.Version.Length, version.Serial.Length), Is.EqualTo((0, 0)), "An empty version isn't missing.");
        Assert.That((version.Season, version.Episode, version.Description), Is.EqualTo(((byte)6, (byte)3, "Client")));
    }

    /// <summary>What nobody may read is marked, so that pages, protocols and logs can leave it out, and the text of an account doesn't have it.</summary>
    [Test]
    public void SecretsOfAnAccountAreNotShown()
    {
        var account = new Account { LoginName = "tester", EMail = "mail" };
        var secrets = typeof(Account).GetProperties().Where(x => x.IsDefined(typeof(SecretAttribute))).ToList();
        Assert.That(secrets.Select(x => x.Name), Is.EquivalentTo(new[] { nameof(Account.PasswordHash), nameof(Account.SecurityCode), nameof(Account.VaultPassword) }));
        secrets.ForEach(x => x.SetValue(account, "hidden " + x.Name));

        foreach (var text in new[] { account.ToString(), $"{account}", string.Format("{0}", account) })
        {
            Assert.That(text, Is.EqualTo("tester"));
        }

        Assert.That(typeof(Account).GetCustomAttributes<System.Diagnostics.DebuggerDisplayAttribute>(), Is.Empty);
        var others = typeof(Account).Assembly.GetExportedTypes().Where(x => x != typeof(Account)).SelectMany(x => x.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        Assert.That(others.Where(x => x.PropertyType == typeof(string)).Where(x => x.Name.Contains("Password", StringComparison.Ordinal) || x.Name.Contains("SecurityCode", StringComparison.Ordinal)), Is.Empty);
    }

    /// <summary>A guild is a guild of the interfaces.</summary>
    [Test]
    public void GuildHasAName()
    {
        var guild = new DataModel.Entities.Guild();
        Assert.That(guild.ToString(), Is.EqualTo("<Guild>"));
        guild.Name = string.Empty;
        Assert.That(guild.ToString(), Is.Empty, "An empty name isn't missing.");
        guild.Name = "Testers";
        Assert.That(guild.ToString(), Is.EqualTo("Testers"));
        Assert.That(guild, Is.InstanceOf<Interfaces.Guild>());
        Assert.That(new GuildMember { Status = GuildPosition.GuildMaster }.Status, Is.EqualTo(GuildPosition.GuildMaster));
    }

    /// <summary>The text of a letter is the one of its header.</summary>
    [Test]
    public void LetterShowsItsHeader()
    {
        Assert.That(new LetterBody { Header = new ShownHeader() }.ToString(), Is.EqualTo("the header"));
        Assert.That(new LetterBody().ToString(), Is.Empty);
        var header = new LetterHeader { Subject = "Subject" };
        Assert.That(new LetterBody { Header = header }.ToString(), Is.EqualTo(header.ToString()));
    }

    private sealed class ShownHeader : LetterHeader
    {
        public override string ToString() => "the header";
    }
}
