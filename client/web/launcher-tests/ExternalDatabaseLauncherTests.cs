// <copyright file="ExternalDatabaseLauncherTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Diagnostics;
using HNMO.Interfaces;
using HNMO.Web;
using NUnit.Framework;

/// <summary>
/// Unit tests for external PostgreSQL launcher options, environment propagation, and SSL settings.
/// </summary>
[TestFixture]
public sealed class ExternalDatabaseLauncherTests
{
    /// <summary>Verifies external mode detection and child process environment variable propagation including SSL/TLS and shared DB name.</summary>
    [Test]
    public void ApplyDatabaseEnvironment_PropagatesExternalConnectionAndSslVariables()
    {
        var options = new LauncherOptions
        {
            DatabaseMode = "external",
            DatabaseHost = "pg.standby.internal",
            DatabasePort = 5433,
            DatabaseUser = "hnmo_owner",
            DatabasePassword = "pw",
            DatabaseSslMode = "VerifyFull",
            DatabaseRootCertPath = "/etc/ssl/pg-ca.pem",
            SharedHostDatabaseName = "hnmo_shared",
        };

        Assert.That(GameLauncher.IsExternalDatabase(options), Is.True);
        Assert.That(GameLauncher.IsExternalDatabase(new LauncherOptions()), Is.False);

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        GameLauncher.ApplyDatabaseEnvironment(env, options);

        Assert.Multiple(() =>
        {
            Assert.That(env["DB_HOST"], Is.EqualTo("pg.standby.internal"));
            Assert.That(env["DB_PORT"], Is.EqualTo("5433"));
            Assert.That(env["DB_ADMIN_USER"], Is.EqualTo("hnmo_owner"));
            Assert.That(env["DB_ADMIN_PW"], Is.EqualTo("pw"));
            Assert.That(env["HNMO_SHARED_DB_NAME"], Is.EqualTo("hnmo_shared"));
            Assert.That(env["DB_SSL_MODE"], Is.EqualTo("VerifyFull"));
            Assert.That(env["PGSSLMODE"], Is.EqualTo("verify-full"));
            Assert.That(env["DB_SSL_ROOT_CERT"], Is.EqualTo("/etc/ssl/pg-ca.pem"));
            Assert.That(env["PGSSLROOTCERT"], Is.EqualTo("/etc/ssl/pg-ca.pem"));
        });
    }

    /// <summary>Verifies <see cref="DatabaseRestoreCoordinator.ApplyPgSslEnvironment"/> normalizes libpq SSL mode names.</summary>
    [Test]
    public void ApplyPgSslEnvironment_NormalizesVerifyCaAndRootCert()
    {
        var psi = new ProcessStartInfo("psql");
        DatabaseRestoreCoordinator.ApplyPgSslEnvironment(psi, sslMode: "VerifyCA", rootCertPath: "/certs/root.pem");

        Assert.Multiple(() =>
        {
            Assert.That(psi.Environment["PGSSLMODE"], Is.EqualTo("verify-ca"));
            Assert.That(psi.Environment["PGSSLROOTCERT"], Is.EqualTo("/certs/root.pem"));
        });
    }

    /// <summary>Verifies <see cref="GameLauncher.ApplyDatabaseEnvironment"/> prefers live <see cref="HostSettings"/> over cached options.</summary>
    [Test]
    public void ApplyDatabaseEnvironment_PrefersLiveHostSettings()
    {
        var options = new LauncherOptions { DatabaseHost = "old", DatabasePort = 55432, DatabaseUser = "postgres" };
        var live = new HostSettings
        {
            DatabaseMode = "external",
            DatabaseHost = "new-db.internal",
            DatabasePort = 5432,
            DatabaseUser = "ext_admin",
            DatabasePassword = "ext_pw",
            DatabaseSslMode = "Require",
            SharedHostDatabaseName = "hnmo_global",
        };

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        GameLauncher.ApplyDatabaseEnvironment(env, options, live);

        Assert.Multiple(() =>
        {
            Assert.That(env["DB_HOST"], Is.EqualTo("new-db.internal"));
            Assert.That(env["DB_PORT"], Is.EqualTo("5432"));
            Assert.That(env["DB_ADMIN_USER"], Is.EqualTo("ext_admin"));
            Assert.That(env["PGSSLMODE"], Is.EqualTo("require"));
            Assert.That(env["HNMO_SHARED_DB_NAME"], Is.EqualTo("hnmo_global"));
        });
    }

    /// <summary>Verifies clearing SSL mode, root cert, and password in live settings removes stale env vars and overrides cached options.</summary>
    [Test]
    public void ApplyDatabaseEnvironment_ClearsSslVarsAndHonorsClearedLivePassword()
    {
        var options = new LauncherOptions
        {
            DatabaseMode = "external",
            DatabaseHost = "old-db.internal",
            DatabasePort = 5432,
            DatabaseUser = "old_user",
            DatabasePassword = "old_password",
            DatabaseSslMode = "VerifyFull",
            DatabaseRootCertPath = "/etc/ssl/old.pem",
        };
        var live = new HostSettings
        {
            DatabaseMode = "local",
            DatabaseHost = "127.0.0.1",
            DatabasePort = 55432,
            DatabaseUser = "postgres",
            DatabasePassword = string.Empty,
            DatabaseSslMode = string.Empty,
            DatabaseRootCertPath = string.Empty,
        };

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["DB_SSL_MODE"] = "VerifyFull",
            ["PGSSLMODE"] = "verify-full",
            ["DB_SSL_ROOT_CERT"] = "/etc/ssl/old.pem",
            ["PGSSLROOTCERT"] = "/etc/ssl/old.pem",
        };

        GameLauncher.ApplyDatabaseEnvironment(env, options, live);

        Assert.Multiple(() =>
        {
            Assert.That(GameLauncher.IsExternalDatabase(options, live), Is.False);
            Assert.That(env["DB_ADMIN_PW"], Is.EqualTo(string.Empty));
            Assert.That(env.ContainsKey("DB_SSL_MODE"), Is.False);
            Assert.That(env.ContainsKey("PGSSLMODE"), Is.False);
            Assert.That(env.ContainsKey("DB_SSL_ROOT_CERT"), Is.False);
            Assert.That(env.ContainsKey("PGSSLROOTCERT"), Is.False);
        });
    }
}
