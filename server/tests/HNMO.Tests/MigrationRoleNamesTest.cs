// <copyright file="MigrationRoleNamesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Persistence.EntityFramework;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Moq;

/// <summary>Tests that the names of the database roles are quoted in the migrations.</summary>
[TestFixture]
[NonParallelizable]
public class MigrationRoleNamesTest
{
    /// <summary>Any role name of the settings is one name in every statement.</summary>
    [Test]
    public void RoleNamesAreQuoted()
    {
        var provider = new Mock<IDatabaseConnectionSettingProvider>();
        provider.Setup(p => p.GetConnectionSetting(It.IsAny<Type>())).Returns(new ConnectionSetting
        {
            DatabaseEngine = DatabaseEngine.Npgsql,
            ConnectionString = "Host=localhost;Database=hnmo;Username=my'ro\"le;Password=test",
        });
        using var settings = ConnectionConfigurator.UseTemporarily(provider.Object);
        using var context = new EntityDataContext();
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var commands = generator.Generate([new EnsureSchemaOperation { Name = "data" }, new DropSchemaOperation { Name = "data" }]).Select(c => c.CommandText).ToList();
        var sql = string.Join('\n', commands);

        Assert.Multiple(() =>
        {
            Assert.That(sql, Does.Contain("rolname = 'my''ro\"le'"));
            Assert.That(sql, Does.Contain("CREATE ROLE \"my'ro\"\"le\" WITH LOGIN"));
            Assert.That(sql, Does.Contain("TO GROUP \"my'ro\"\"le\";"));
            Assert.That(sql, Does.Contain("GRANT ALL ON TABLES TO \"my'ro\"\"le\";"));
            Assert.That(sql, Does.Contain("DROP ROLE IF EXISTS \"my'ro\"\"le\";"));
        });
    }
}
