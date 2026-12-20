// <copyright file="DataProtectionKeyStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Xml.Linq;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;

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
}
