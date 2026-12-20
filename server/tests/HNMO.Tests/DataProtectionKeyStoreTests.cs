// <copyright file="DataProtectionKeyStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Xml.Linq;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Startup;
using HNMO.Web.AdminPanel.Auth;

/// <summary>
/// Unit tests verifying PostgreSQL DataProtection key ring opt-in policy, logged DDL, bootstrap locking,
/// and XML element serialization round-trip.
/// </summary>
[TestFixture]
public sealed class DataProtectionKeyStoreTests
{
    /// <summary>Verifies <c>hnmo.data_protection_keys</c> is logged (no <c>UNLOGGED</c>) and initializes under the bootstrap advisory lock.</summary>
    [Test]
    public async Task KeyStore_UsesLoggedTableAndBootstrapLockAsync()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PostgresDataProtectionKeyStore.CreateTableSql, Does.Contain("CREATE TABLE IF NOT EXISTS hnmo.data_protection_keys"));
            Assert.That(PostgresDataProtectionKeyStore.CreateTableSql, Does.Not.Contain("UNLOGGED").IgnoreCase);
        });

        var lockCalls = 0;
        await PostgresDataProtectionKeyStore.EnsureTableWithBootstrapLockAsync(
            "Host=pg.internal;Port=5432;Database=hnmo;Username=u;Password=p",
            (_, _, _) =>
            {
                lockCalls++;
                return Task.CompletedTask;
            });
        Assert.That(lockCalls, Is.EqualTo(1));
    }

    /// <summary>Verifies <see cref="PostgresDataProtectionKeyStore.ShouldStoreKeysInDatabase"/> stays opt-in for local installs.</summary>
    [Test]
    public void ShouldStoreKeysInDatabase_RespectsModeAndEnvOverride()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PostgresDataProtectionKeyStore.ShouldStoreKeysInDatabase("local", null), Is.False);
            Assert.That(PostgresDataProtectionKeyStore.ShouldStoreKeysInDatabase("local", "0"), Is.False);
            Assert.That(PostgresDataProtectionKeyStore.ShouldStoreKeysInDatabase("local", "1"), Is.True);
            Assert.That(PostgresDataProtectionKeyStore.ShouldStoreKeysInDatabase("local", "true"), Is.True);
            Assert.That(PostgresDataProtectionKeyStore.ShouldStoreKeysInDatabase("external", null), Is.True);
            Assert.That(PostgresDataProtectionKeyStore.ShouldStoreKeysInDatabase("external", "false"), Is.False);
        });
    }

    /// <summary>Verifies XML element formatting round-trips cleanly and <see cref="HostSettingsValidator"/> validates <c>FailoverUrls</c>.</summary>
    [Test]
    public void KeyXmlRoundTripAndFailoverUrlValidation()
    {
        var original = new XElement("key", new XAttribute("id", Guid.NewGuid()), new XElement("secret", "test"));
        var serialized = original.ToString(SaveOptions.DisableFormatting);
        var parsed = XElement.Parse(serialized);
        Assert.That(parsed.Attribute("id")?.Value, Is.EqualTo(original.Attribute("id")?.Value));

        var valid = new HostSettings { FailoverUrls = ["https://primary.example", "https://standby.example"] };
        Assert.That(HostSettingsValidator.Validate(valid), Is.Empty);

        var invalid = new HostSettings { FailoverUrls = ["ftp://not-http.example"] };
        Assert.That(HostSettingsValidator.Validate(invalid), Has.Some.Contains("FailoverUrls"));
    }

    /// <summary>Verifies <see cref="HostSettingsValidator"/> accepts hyphenated SSL modes and strictly validates failover URLs.</summary>
    [Test]
    public void HostSettingsValidator_AcceptsHyphenatedSslModesAndRejectsUnsafeFailoverUrls()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HostSettingsValidator.IsValidDatabaseSslMode("verify-ca"), Is.True);
            Assert.That(HostSettingsValidator.IsValidDatabaseSslMode("verify-full"), Is.True);
            Assert.That(HostSettingsValidator.IsValidDatabaseSslMode("VerifyCA"), Is.True);
            Assert.That(HostSettingsValidator.IsValidDatabaseSslMode("VerifyFull"), Is.True);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://standby.example"), Is.True);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("http://standby.example"), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("http://127.0.0.1:8080"), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("http://127.0.0.1:8080", allowLoopbackHttp: true), Is.True);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("http://localhost:8080", allowLoopbackHttp: true), Is.True);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://user:pass@standby.example"), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://standby.example/path"), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://standby.example?q=1"), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://standby.example#frag"), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://10.0.0.1", allowLoopbackHttp: true), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://172.16.0.1"), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://192.168.1.1"), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://169.254.169.254"), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://[::ffff:169.254.169.254]"), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://[fc00::1]"), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://metadata.google.internal"), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://metadata.google.internal."), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://localhost."), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("http://sub.localhost:8080", allowLoopbackHttp: true), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://2130706433", allowLoopbackHttp: true), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://0x7f000001", allowLoopbackHttp: true), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://127.1", allowLoopbackHttp: true), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://0177.0.0.1", allowLoopbackHttp: true), Is.False);
            Assert.That(HostSettingsValidator.IsValidFailoverUrl("https://0.0.0.0"), Is.False);
        });
    }

    /// <summary>Verifies malformed or empty XML rows in the shared key table are skipped without failing key ring load.</summary>
    [Test]
    public void ParseDataProtectionXmlElements_SkipsMalformedAndBlankEntries()
    {
        var first = new XElement("key", new XAttribute("id", "k1")).ToString(SaveOptions.DisableFormatting);
        var second = new XElement("key", new XAttribute("id", "k2")).ToString(SaveOptions.DisableFormatting);

        var parsed = AdminPanelAuthExtensions.ParseDataProtectionXmlElements([first, string.Empty, "   ", "<broken", second]);
        Assert.That(parsed.Select(x => x.Attribute("id")?.Value), Is.EqualTo(new[] { "k1", "k2" }));
    }

    /// <summary>Verifies <see cref="Program.ConfigureDataProtectionKeyStoreIfEnabled"/> configures the registry ahead of AdminPanel registration across modes.</summary>
    [Test]
    [NonParallelizable]
    public void ConfigureDataProtectionKeyStoreIfEnabled_RespectsModeAndEnvOverride()
    {
        const string conn = "Host=pg.internal;Port=5432;Database=hnmo;Username=u;Password=p";
        var previous = DataProtectionKeyStoreRegistry.Current;
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(Program.ConfigureDataProtectionKeyStoreIfEnabled(conn, hostSetsPoolSize: false, new HostSettings { DatabaseMode = "local" }, null), Is.False);
                Assert.That(DataProtectionKeyStoreRegistry.Current, Is.Null);

                Assert.That(Program.ConfigureDataProtectionKeyStoreIfEnabled(conn, hostSetsPoolSize: false, new HostSettings { DatabaseMode = "external" }, null), Is.True);
                Assert.That(DataProtectionKeyStoreRegistry.Current, Is.InstanceOf<PostgresDataProtectionKeyStore>());

                Assert.That(Program.ConfigureDataProtectionKeyStoreIfEnabled(conn, hostSetsPoolSize: false, new HostSettings { DatabaseMode = "external" }, "false"), Is.False);
                Assert.That(DataProtectionKeyStoreRegistry.Current, Is.Null);

                Assert.That(Program.ConfigureDataProtectionKeyStoreIfEnabled(conn, hostSetsPoolSize: false, new HostSettings { DatabaseMode = "local" }, "1"), Is.True);
                Assert.That(DataProtectionKeyStoreRegistry.Current, Is.InstanceOf<PostgresDataProtectionKeyStore>());
            });
        }
        finally
        {
            DataProtectionKeyStoreRegistry.Configure(previous);
        }
    }
}
