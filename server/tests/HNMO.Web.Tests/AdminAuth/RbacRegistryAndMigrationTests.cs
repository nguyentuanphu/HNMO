// <copyright file="RbacRegistryAndMigrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using HNMO.Persistence.AdminAuth;

/// <summary>
/// Unit tests for <see cref="AdminPermissionRegistry"/> built-in roles, 4 templates, and additive permission merging.
/// </summary>
[TestFixture]
public class RbacRegistryAndMigrationTests
{
    /// <summary>Built-in roles and the 4 starter templates allow and deny the expected categories.</summary>
    [Test]
    public void BuiltInRolesAndTemplatesAllowAndDenyExpectedCategories()
    {
        var viewer = AdminPermissionRegistry.FromCsvRoles(AdminRoles.Viewer);
        Assert.That(viewer[AdminPermissionRegistry.Server], Is.EqualTo(AdminPermissionLevel.View));
        Assert.That(viewer.GetValueOrDefault(AdminPermissionRegistry.CashShop, AdminPermissionLevel.None), Is.EqualTo(AdminPermissionLevel.None));
        Assert.That(viewer.GetValueOrDefault(AdminPermissionRegistry.Team, AdminPermissionLevel.None), Is.EqualTo(AdminPermissionLevel.None));

        var admin = AdminPermissionRegistry.FromCsvRoles(AdminRoles.Administrator);
        foreach (var perm in AdminPermissionRegistry.All)
        {
            Assert.That(admin[perm.Id], Is.EqualTo(AdminPermissionLevel.Change));
        }

        var opAndCash = AdminPermissionRegistry.FromCsvRoles($"{AdminRoles.Operator},{AdminRoles.CashShop}");
        Assert.That(opAndCash[AdminPermissionRegistry.Server], Is.EqualTo(AdminPermissionLevel.Change));
        Assert.That(opAndCash[AdminPermissionRegistry.CashShop], Is.EqualTo(AdminPermissionLevel.Change));
        Assert.That(opAndCash.GetValueOrDefault(AdminPermissionRegistry.Team, AdminPermissionLevel.None), Is.EqualTo(AdminPermissionLevel.None));

        Assert.That(AdminPermissionRegistry.Templates.Select(t => t.Key), Is.EqualTo(new[] { "support", "moderator", "event-manager", "accountant" }));

        var accountant = AdminPermissionRegistry.Templates.Single(t => t.Key == "accountant").Grants;
        Assert.That(accountant[AdminPermissionRegistry.Economy], Is.EqualTo(AdminPermissionLevel.Change));
        Assert.That(accountant[AdminPermissionRegistry.CashShop], Is.EqualTo(AdminPermissionLevel.Change));
        Assert.That(accountant.GetValueOrDefault(AdminPermissionRegistry.Team, AdminPermissionLevel.None), Is.EqualTo(AdminPermissionLevel.None));
    }

    /// <summary>Additive merge picks the highest level across assigned roles.</summary>
    [Test]
    public void AdditiveMergeTakesHighestLevel()
    {
        var support = AdminPermissionRegistry.Templates.Single(t => t.Key == "support").Grants;
        var accountant = AdminPermissionRegistry.Templates.Single(t => t.Key == "accountant").Grants;
        var merged = AdminPermissionRegistry.MergeAdditive([support, accountant]);

        Assert.That(merged[AdminPermissionRegistry.Players], Is.EqualTo(AdminPermissionLevel.Change));
        Assert.That(merged[AdminPermissionRegistry.Economy], Is.EqualTo(AdminPermissionLevel.Change));
        Assert.That(merged[AdminPermissionRegistry.CashShop], Is.EqualTo(AdminPermissionLevel.Change));
        Assert.That(merged[AdminPermissionRegistry.Server], Is.EqualTo(AdminPermissionLevel.View));
    }
}
