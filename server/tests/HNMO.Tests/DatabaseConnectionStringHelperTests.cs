// <copyright file="DatabaseConnectionStringHelperTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Npgsql;

/// <summary>
/// Tests for <see cref="DatabaseConnectionStringHelper.ApplyEnvironmentVariables(string)"/> and
/// <see cref="ConfigFileDatabaseConnectionStringProvider.ApplyConfiguration"/> with raw and
/// <see cref="NpgsqlConnectionStringBuilder"/>-normalized connection strings.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DatabaseConnectionStringHelperTests
{
    private string? _previousHost;
    private string? _previousUser;
    private string? _previousPassword;
    private string? _previousSeason;
    private string? _previousSeasonUser;
    private string? _previousSeasonPassword;
    private string? _previousPortOffset;

    /// <summary>Captures environment variables modified by tests.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousHost = Environment.GetEnvironmentVariable(DatabaseConnectionStringHelper.DbHostVariableName);
        this._previousUser = Environment.GetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminUserVariableName);
        this._previousPassword = Environment.GetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminPasswordVariableName);
        this._previousSeason = Environment.GetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName);
        this._previousSeasonUser = Environment.GetEnvironmentVariable(SeasonDatabaseLogins.SeasonUserVariableName);
        this._previousSeasonPassword = Environment.GetEnvironmentVariable(SeasonDatabaseLogins.SeasonPasswordVariableName);
        this._previousPortOffset = Environment.GetEnvironmentVariable(DeveloperFolderPortPlanner.EnvironmentVariableName);
    }

    /// <summary>Restores environment variables after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbHostVariableName, this._previousHost);
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminUserVariableName, this._previousUser);
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminPasswordVariableName, this._previousPassword);
        Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, this._previousSeason);
        Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonUserVariableName, this._previousSeasonUser);
        Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonPasswordVariableName, this._previousSeasonPassword);
        Environment.SetEnvironmentVariable(DeveloperFolderPortPlanner.EnvironmentVariableName, this._previousPortOffset);
    }

    /// <summary>
    /// <c>DB_HOST</c>, <c>DB_ADMIN_USER</c>, and <c>DB_ADMIN_PW</c> apply to both raw XML-style connection strings
    /// (<c>Server=...;User Id=...;</c>) and <see cref="NpgsqlConnectionStringBuilder"/>-normalized strings
    /// (<c>Host=...;Username=...;</c>).
    /// </summary>
    /// <param name="normalized">Whether the input connection string has been normalized through <see cref="NpgsqlConnectionStringBuilder"/>.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void ApplyEnvironmentVariables_AppliesToRawAndNpgsqlNormalizedAdminConnectionStrings(bool normalized)
    {
        const string raw = "Server=localhost;Port=5432;User Id=postgres;Password=admin;Database=hnmo;Command Timeout=120;";
        var input = normalized ? new NpgsqlConnectionStringBuilder(raw).ToString() : raw;

        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbHostVariableName, "db.internal");
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminUserVariableName, "hnmo_admin");
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminPasswordVariableName, "s3cret-pw");

        var updated = new NpgsqlConnectionStringBuilder(DatabaseConnectionStringHelper.ApplyEnvironmentVariables(input));
        Assert.Multiple(() =>
        {
            Assert.That(updated.Host, Is.EqualTo("db.internal"));
            Assert.That(updated.Username, Is.EqualTo("hnmo_admin"));
            Assert.That(updated.Password, Is.EqualTo("s3cret-pw"));
            Assert.That(updated.Database, Is.EqualTo("hnmo"));
            Assert.That(updated.Port, Is.EqualTo(5432));
            Assert.That(updated.CommandTimeout, Is.EqualTo(120));
        });
    }

    /// <summary>
    /// Non-admin context connection strings (such as <c>account</c>) receive <c>DB_HOST</c> while keeping their own
    /// username and password, and custom non-<c>admin</c> passwords on <c>postgres</c> are preserved.
    /// </summary>
    /// <param name="normalized">Whether the input connection string is Npgsql-normalized.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void ApplyEnvironmentVariables_PreservesNonPostgresUserAndCustomPassword(bool normalized)
    {
        const string rawAccount = "Server=localhost;Port=5432;User Id=account;Password=account;Database=hnmo;Command Timeout=120;";
        const string rawCustomPw = "Server=localhost;Port=5432;User Id=postgres;Password=custom_pw;Database=hnmo;";
        var accountInput = normalized ? new NpgsqlConnectionStringBuilder(rawAccount).ToString() : rawAccount;
        var customPwInput = normalized ? new NpgsqlConnectionStringBuilder(rawCustomPw).ToString() : rawCustomPw;

        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbHostVariableName, "pg-host");
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminUserVariableName, "hnmo_admin");
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminPasswordVariableName, "s3cret-pw");

        var accountBuilder = new NpgsqlConnectionStringBuilder(DatabaseConnectionStringHelper.ApplyEnvironmentVariables(accountInput));
        var customPwBuilder = new NpgsqlConnectionStringBuilder(DatabaseConnectionStringHelper.ApplyEnvironmentVariables(customPwInput));
        Assert.Multiple(() =>
        {
            Assert.That(accountBuilder.Host, Is.EqualTo("pg-host"));
            Assert.That(accountBuilder.Username, Is.EqualTo("account"));
            Assert.That(accountBuilder.Password, Is.EqualTo("account"));

            Assert.That(customPwBuilder.Host, Is.EqualTo("pg-host"));
            Assert.That(customPwBuilder.Username, Is.EqualTo("hnmo_admin"));
            Assert.That(customPwBuilder.Password, Is.EqualTo("custom_pw"));
        });
    }

    /// <summary>
    /// When <see cref="HostSettings"/> round-trips the connection string through <see cref="NpgsqlConnectionStringBuilder"/>
    /// in <see cref="ConfigFileDatabaseConnectionStringProvider.ApplyConfiguration"/>, environment variables still override
    /// host, admin user, and default password across all four seasons.
    /// </summary>
    /// <param name="season">The season instance key.</param>
    /// <param name="expectedEntityDb">The expected database name for <see cref="EntityDataContext"/>.</param>
    [TestCase(HnmoSeasonInstance.SeasonSix, "hnmo")]
    [TestCase(HnmoSeasonInstance.SeasonNine, "hnmo_s9")]
    [TestCase(HnmoSeasonInstance.Arena, "hnmo_arena")]
    [TestCase(HnmoSeasonInstance.Classic, "hnmo_classic")]
    public void ConfigProviderPipeline_AppliesEnvVarsAfterHostSettingsRoundTripAcrossAllSeasons(string season, string expectedEntityDb)
    {
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbHostVariableName, "docker-db");
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminUserVariableName, "env_admin");
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminPasswordVariableName, "env_pw");

        var hostSettings = new HostSettings
        {
            DatabaseHost = "saved-host",
            DatabasePort = 5433,
            DatabaseName = "hnmo",
            DatabaseUser = "saved_user",
            DatabasePassword = "saved_pw",
        };

        var entitySetting = new ConnectionSetting
        {
            ContextTypeName = typeof(EntityDataContext).FullName,
            ConnectionString = "Server=localhost;Port=5432;User Id=postgres;Password=admin;Database=hnmo;Command Timeout=120;",
            DatabaseEngine = DatabaseEngine.Npgsql,
        };
        var adminSetting = new ConnectionSetting
        {
            ContextTypeName = typeof(AdminPanelContext).FullName,
            ConnectionString = "Server=localhost;Port=5432;User Id=postgres;Password=admin;Database=hnmo;Command Timeout=120;",
            DatabaseEngine = DatabaseEngine.Npgsql,
        };
        var accountSetting = new ConnectionSetting
        {
            ContextTypeName = typeof(AccountContext).FullName,
            ConnectionString = "Server=localhost;Port=5432;User Id=account;Password=account;Database=hnmo;Command Timeout=120;",
            DatabaseEngine = DatabaseEngine.Npgsql,
        };

        ConfigFileDatabaseConnectionStringProvider.ApplyConfiguration(entitySetting, typeof(EntityDataContext), hostSettings, season);
        ConfigFileDatabaseConnectionStringProvider.ApplyConfiguration(adminSetting, typeof(AdminPanelContext), hostSettings, season);
        ConfigFileDatabaseConnectionStringProvider.ApplyConfiguration(accountSetting, typeof(AccountContext), hostSettings, season);

        var entityBuilder = new NpgsqlConnectionStringBuilder(entitySetting.ConnectionString);
        var adminBuilder = new NpgsqlConnectionStringBuilder(adminSetting.ConnectionString);
        var accountBuilder = new NpgsqlConnectionStringBuilder(accountSetting.ConnectionString);
        Assert.Multiple(() =>
        {
            Assert.That(entityBuilder.Host, Is.EqualTo("docker-db"));
            Assert.That(entityBuilder.Port, Is.EqualTo(5433));
            Assert.That(entityBuilder.Username, Is.EqualTo("env_admin"));
            Assert.That(entityBuilder.Password, Is.EqualTo("env_pw"));
            Assert.That(entityBuilder.Database, Is.EqualTo(expectedEntityDb));

            Assert.That(adminBuilder.Host, Is.EqualTo("docker-db"));
            Assert.That(adminBuilder.Username, Is.EqualTo("env_admin"));
            Assert.That(adminBuilder.Password, Is.EqualTo("env_pw"));
            Assert.That(adminBuilder.Database, Is.EqualTo("hnmo"));

            Assert.That(accountBuilder.Host, Is.EqualTo("docker-db"));
            Assert.That(accountBuilder.Username, Is.EqualTo("account"));
            Assert.That(accountBuilder.Password, Is.EqualTo("account"));
            Assert.That(accountBuilder.Database, Is.EqualTo(expectedEntityDb));
        });
    }

    /// <summary>
    /// Verifies that <see cref="ConfigFileDatabaseConnectionStringProvider.ApplyConfiguration"/> replaces non-postgres
    /// legacy roles (<c>config</c>, <c>account</c>, <c>friend</c>, <c>guild</c>) when <c>DB_SEASON_USER</c> and
    /// <c>DB_SEASON_PW</c> are set.
    /// </summary>
    /// <param name="legacyUser">The legacy connection string user from <c>ConnectionSettings.xml</c>.</param>
    [TestCase("config")]
    [TestCase("account")]
    [TestCase("friend")]
    [TestCase("guild")]
    public void ConfigProvider_AppliesSeasonLoginOverrideToAllNonAdminConnectionSettingsContexts(string legacyUser)
    {
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminUserVariableName, null);
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminPasswordVariableName, null);
        Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonUserVariableName, "hnmo_s9_1234abcd");
        Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonPasswordVariableName, "season-runtime-secret");

        var setting = new ConnectionSetting
        {
            ContextTypeName = typeof(ConfigurationContext).FullName,
            ConnectionString = $"Server=127.0.0.1;Port=5432;User Id={legacyUser};Password={legacyUser};Database=hnmo;Command Timeout=60;",
            DatabaseEngine = DatabaseEngine.Npgsql,
        };

        ConfigFileDatabaseConnectionStringProvider.ApplyConfiguration(
            setting,
            typeof(ConfigurationContext),
            new HostSettings
            {
                DatabaseHost = "127.0.0.1",
                DatabasePort = 5432,
                DatabaseName = "hnmo",
                DatabaseUser = "postgres",
                DatabasePassword = "admin",
            },
            HnmoSeasonInstance.SeasonNine);

        var applied = new NpgsqlConnectionStringBuilder(setting.ConnectionString!);
        Assert.Multiple(() =>
        {
            Assert.That(applied.Username, Is.EqualTo("hnmo_s9_1234abcd"));
            Assert.That(applied.Password, Is.EqualTo("season-runtime-secret"));
            Assert.That(applied.Database, Is.EqualTo("hnmo_s9"));
        });
    }

    /// <summary>
    /// Verifies that <see cref="HostSettings.PortOffset"/> shifts the database port in
    /// <see cref="ConfigFileDatabaseConnectionStringProvider.ApplyConfiguration"/> when <c>HNMO_PORT_OFFSET</c> is unset.
    /// </summary>
    [Test]
    public void ConfigProvider_AppliesHostSettingsPortOffsetToDatabasePort()
    {
        Environment.SetEnvironmentVariable(DeveloperFolderPortPlanner.EnvironmentVariableName, null);

        var setting = new ConnectionSetting
        {
            ContextTypeName = typeof(ConfigurationContext).FullName,
            ConnectionString = "Server=127.0.0.1;Port=55432;User Id=postgres;Password=admin;Database=hnmo;",
            DatabaseEngine = DatabaseEngine.Npgsql,
        };

        ConfigFileDatabaseConnectionStringProvider.ApplyConfiguration(
            setting,
            typeof(ConfigurationContext),
            new HostSettings
            {
                DatabaseHost = "127.0.0.1",
                DatabasePort = 55432,
                PortOffset = 2000,
                DatabaseName = "hnmo",
                DatabaseUser = "postgres",
                DatabasePassword = "admin",
            },
            HnmoSeasonInstance.SeasonSix);

        var applied = new NpgsqlConnectionStringBuilder(setting.ConnectionString!);
        Assert.That(applied.Port, Is.EqualTo(57432));
    }

    /// <summary>
    /// Verifies that <c>HNMO_PORT_OFFSET</c> overrides <see cref="HostSettings.PortOffset"/> without double-shifting.
    /// </summary>
    [Test]
    public void ConfigProvider_EnvPortOffsetOverridesHostSettingsPortOffset()
    {
        Environment.SetEnvironmentVariable(DeveloperFolderPortPlanner.EnvironmentVariableName, "3000");

        var setting = new ConnectionSetting
        {
            ContextTypeName = typeof(ConfigurationContext).FullName,
            ConnectionString = "Server=127.0.0.1;Port=55432;User Id=postgres;Password=admin;Database=hnmo;",
            DatabaseEngine = DatabaseEngine.Npgsql,
        };

        ConfigFileDatabaseConnectionStringProvider.ApplyConfiguration(
            setting,
            typeof(ConfigurationContext),
            new HostSettings
            {
                DatabaseHost = "127.0.0.1",
                DatabasePort = 55432,
                PortOffset = 2000,
                DatabaseName = "hnmo",
                DatabaseUser = "postgres",
                DatabasePassword = "admin",
            },
            HnmoSeasonInstance.SeasonSix);

        var applied = new NpgsqlConnectionStringBuilder(setting.ConnectionString!);
        Assert.That(applied.Port, Is.EqualTo(58432));
    }
}
