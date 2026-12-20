// <copyright file="ExternalDatabaseConfigTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using Npgsql;

/// <summary>
/// Unit tests for external PostgreSQL connection overrides, SSL/TLS settings, shared DB env wiring, and validation.
/// </summary>
[TestFixture]
public sealed class ExternalDatabaseConfigTests
{
    /// <summary>
    /// Verifies <see cref="DatabaseConnectionStringHelper.ApplyOverrides"/> overrides host, port, database,
    /// non-default username/password, SSL mode, and root certificate cleanly via <see cref="NpgsqlConnectionStringBuilder"/>.
    /// </summary>
    [Test]
    public void ApplyOverrides_ReplacesNonDefaultCredentialsAndAppliesSslSettings()
    {
        const string input = "Host=old-db;Port=5432;Database=old_name;Username=custom_app;Password=old_secret;";

        var updated = DatabaseConnectionStringHelper.ApplyOverrides(
            input,
            host: "pg.internal.example",
            portRaw: "6432",
            database: "hnmo_prod",
            username: "hnmo_admin",
            password: "new_secret;with=chars",
            sslModeRaw: "VerifyFull",
            rootCertificate: "/etc/ssl/certs/rds-ca.pem");

        var parsed = new NpgsqlConnectionStringBuilder(updated);
        Assert.Multiple(() =>
        {
            Assert.That(parsed.Host, Is.EqualTo("pg.internal.example"));
            Assert.That(parsed.Port, Is.EqualTo(6432));
            Assert.That(parsed.Database, Is.EqualTo("hnmo_prod"));
            Assert.That(parsed.Username, Is.EqualTo("hnmo_admin"));
            Assert.That(parsed.Password, Is.EqualTo("new_secret;with=chars"));
            Assert.That(parsed.SslMode, Is.EqualTo(SslMode.VerifyFull));
            Assert.That(parsed.RootCertificate, Is.EqualTo("/etc/ssl/certs/rds-ca.pem"));
        });
    }

    /// <summary>Verifies <see cref="DatabaseConnectionStringHelper.ApplyOverrides"/> leaves string untouched when no overrides are given.</summary>
    [Test]
    public void ApplyOverrides_NoOverrides_ReturnsInputUnchanged()
    {
        const string input = "Host=localhost;Port=55432;Database=hnmo;Username=postgres;Password=admin";
        Assert.That(DatabaseConnectionStringHelper.ApplyOverrides(input), Is.EqualTo(input));
    }

    /// <summary>Verifies <see cref="ConnectionConfigurator.SharedDatabaseConnectionString"/> honors <c>HNMO_SHARED_DB_NAME</c>.</summary>
    [Test]
    public void SharedDatabaseConnectionString_HonorsEnvVarOverride()
    {
        var previous = Environment.GetEnvironmentVariable(DatabaseConnectionStringHelper.SharedDbNameVariableName);
        try
        {
            Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.SharedDbNameVariableName, "hnmo_shared_custom");
            var result = ConnectionConfigurator.SharedDatabaseConnectionString(
                "Host=pg.internal;Port=5432;Database=hnmo_s9;Username=u;Password=p",
                hostSetsPoolSize: false);
            var builder = new NpgsqlConnectionStringBuilder(result);
            Assert.That(builder.Database, Is.EqualTo("hnmo_shared_custom"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.SharedDbNameVariableName, previous);
        }
    }

    /// <summary>Verifies <see cref="HostSettings.ResolveSharedHostDatabaseName"/> fallback order.</summary>
    [Test]
    public void ResolveSharedHostDatabaseName_UsesSharedThenDatabaseThenDefault()
    {
        Assert.That(new HostSettings { SharedHostDatabaseName = "custom_shared", DatabaseName = "db1" }.ResolveSharedHostDatabaseName(), Is.EqualTo("custom_shared"));
        Assert.That(new HostSettings { SharedHostDatabaseName = "  ", DatabaseName = "db1" }.ResolveSharedHostDatabaseName(), Is.EqualTo("db1"));
        Assert.That(new HostSettings { SharedHostDatabaseName = string.Empty, DatabaseName = " " }.ResolveSharedHostDatabaseName(), Is.EqualTo("hnmo"));
    }

    /// <summary>Verifies <see cref="HostSettingsValidator"/> accepts valid external DB settings and rejects invalid modes, hosts, SSL modes, and traversal cert paths.</summary>
    [Test]
    public void HostSettingsValidator_ValidatesExternalDatabaseSettings()
    {
        var valid = new HostSettings
        {
            DatabaseMode = "external",
            DatabaseHost = "db.example.internal",
            DatabasePort = 5432,
            DatabaseUser = "hnmo_user",
            DatabasePassword = "secret",
            DatabaseSslMode = "VerifyFull",
            DatabaseRootCertPath = "/etc/ssl/certs/ca.pem",
        };
        Assert.That(HostSettingsValidator.Validate(valid), Is.Empty);

        var badMode = new HostSettings { DatabaseMode = "clustered" };
        Assert.That(HostSettingsValidator.Validate(badMode), Has.Some.Contains("DatabaseMode"));

        var badHost = new HostSettings { DatabaseMode = "external", DatabaseHost = "not a host!!" };
        Assert.That(HostSettingsValidator.Validate(badHost), Has.Some.Contains("DatabaseHost"));

        var badSsl = new HostSettings { DatabaseMode = "external", DatabaseHost = "10.0.0.5", DatabaseSslMode = "AlwaysEncrypt" };
        Assert.That(HostSettingsValidator.Validate(badSsl), Has.Some.Contains("DatabaseSslMode"));

        var badCert = new HostSettings { DatabaseMode = "external", DatabaseHost = "10.0.0.5", DatabaseRootCertPath = "../secret/ca.pem" };
        Assert.That(HostSettingsValidator.Validate(badCert), Has.Some.Contains("DatabaseRootCertPath"));

        var newlineCert = new HostSettings { DatabaseMode = "external", DatabaseHost = "10.0.0.5", DatabaseRootCertPath = "/etc/ca.pem\nrm" };
        Assert.That(HostSettingsValidator.Validate(newlineCert), Has.Some.Contains("DatabaseRootCertPath"));

        Assert.Multiple(() =>
        {
            Assert.That(HostSettingsValidator.IsValidDatabaseRootCertPath("/etc/ssl/certs/ca.crt"), Is.True);
            Assert.That(HostSettingsValidator.IsValidDatabaseRootCertPath("relative/ca.pem"), Is.False);
            Assert.That(HostSettingsValidator.IsValidDatabaseRootCertPath("/etc/ssl/certs/ca.txt"), Is.False);
            Assert.That(HostSettingsValidator.IsValidDatabaseRootCertPath(@"\\server\share\ca.pem"), Is.False);
            Assert.That(HostSettingsValidator.IsValidDatabaseRootCertPath("/etc/passwd"), Is.False);
            Assert.That(HostSettingsValidator.IsValidDatabaseRootCertPath("/proc/self/environ"), Is.False);
        });
    }

    /// <summary>Verifies remote PostgreSQL hosts default to <see cref="SslMode.Require"/> unless SSL mode is explicitly specified.</summary>
    [Test]
    public void ApplyOverrides_DefaultsRemoteHostToRequireTlsUnlessExplicitlyDisabled()
    {
        const string input = "Host=localhost;Port=5432;Database=hnmo;Username=u;Password=p;";
        var remoteDefault = new NpgsqlConnectionStringBuilder(DatabaseConnectionStringHelper.ApplyOverrides(input, host: "pg.remote.internal"));
        var remoteDisabled = new NpgsqlConnectionStringBuilder(DatabaseConnectionStringHelper.ApplyOverrides(input, host: "pg.remote.internal", sslModeRaw: "Disable"));
        var remoteExplicit = new NpgsqlConnectionStringBuilder(DatabaseConnectionStringHelper.ApplyOverrides("Host=pg.remote.internal;Port=5432;Database=hnmo;Username=u;Password=p;SSL Mode=Prefer;"));

        Assert.Multiple(() =>
        {
            Assert.That(remoteDefault.SslMode, Is.EqualTo(SslMode.Require));
            Assert.That(remoteDisabled.SslMode, Is.EqualTo(SslMode.Disable));
            Assert.That(remoteExplicit.SslMode, Is.EqualTo(SslMode.Prefer));
        });
    }

    /// <summary>Verifies <see cref="DatabaseConnectionStringHelper.TryParseSslMode"/> handles both Npgsql and libpq spellings.</summary>
    [Test]
    public void TryParseSslMode_AcceptsExpectedValuesAndRejectsUnknown()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DatabaseConnectionStringHelper.TryParseSslMode("Disable", out var disable) && disable == SslMode.Disable, Is.True);
            Assert.That(DatabaseConnectionStringHelper.TryParseSslMode("verify-ca", out var verifyCa) && verifyCa == SslMode.VerifyCA, Is.True);
            Assert.That(DatabaseConnectionStringHelper.TryParseSslMode("VerifyFull", out var verifyFull) && verifyFull == SslMode.VerifyFull, Is.True);
            Assert.That(DatabaseConnectionStringHelper.TryParseSslMode("bogus", out _), Is.False);
            Assert.That(DatabaseConnectionStringHelper.TryParseSslMode(string.Empty, out _), Is.False);
        });
    }
}
