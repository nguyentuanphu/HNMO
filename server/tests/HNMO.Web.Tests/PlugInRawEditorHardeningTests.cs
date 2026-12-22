// <copyright file="PlugInRawEditorHardeningTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.ComponentModel;
using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Models;

/// <summary>
/// Verifies generic admin editors cannot expose or mutate plugin source or external assembly fields.
/// </summary>
[TestFixture]
public class PlugInRawEditorHardeningTests
{
    /// <summary>
    /// Verifies <see cref="PlugInConfiguration.CustomPlugInSource"/> and <see cref="PlugInConfiguration.ExternalAssemblyName"/>
    /// are marked non-browsable so auto-generated forms exclude them.
    /// </summary>
    [TestCase(nameof(PlugInConfiguration.CustomPlugInSource))]
    [TestCase(nameof(PlugInConfiguration.ExternalAssemblyName))]
    public void PlugInCodeAndAssemblyPropertiesAreNotBrowsable(string propertyName)
    {
        var property = typeof(PlugInConfiguration).GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
        Assert.That(property, Is.Not.Null);
        var browsable = property!.GetCustomAttribute<BrowsableAttribute>();
        Assert.That(browsable?.Browsable, Is.False);
    }

    /// <summary>
    /// Verifies <see cref="PlugInConfigurationViewItem.CustomPlugInSource"/> and
    /// <see cref="PlugInConfigurationViewItem.ExternalAssemblyName"/> are also marked non-browsable.
    /// </summary>
    [TestCase(nameof(PlugInConfigurationViewItem.CustomPlugInSource))]
    [TestCase(nameof(PlugInConfigurationViewItem.ExternalAssemblyName))]
    public void PlugInViewItemCodeAndAssemblyPropertiesAreNotBrowsable(string propertyName)
    {
        var property = typeof(PlugInConfigurationViewItem).GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
        Assert.That(property, Is.Not.Null);
        var browsable = property!.GetCustomAttribute<BrowsableAttribute>();
        Assert.That(browsable?.Browsable, Is.False);
    }

    /// <summary>
    /// Verifies generic raw editor type resolution excludes <see cref="PlugInConfiguration"/> while keeping other config types.
    /// </summary>
    [Test]
    public void RawEditorsExcludePlugInConfiguration()
    {
        var editBaseMethod = typeof(EditBase).GetMethod("DetermineTypeByTypeString", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var editGridMethod = typeof(EditConfigGrid).GetMethod("DetermineTypeByTypeString", BindingFlags.Instance | BindingFlags.NonPublic)!;

        var editTypeString = typeof(EditBase).GetProperty(nameof(EditBase.TypeString), BindingFlags.Instance | BindingFlags.Public)!;
        var gridTypeString = typeof(EditConfigGrid).GetProperty(nameof(EditConfigGrid.TypeString), BindingFlags.Instance | BindingFlags.Public)!;
        var editConfig = new EditConfig();
        var editGrid = new EditConfigGrid();
        editTypeString.SetValue(editConfig, typeof(PlugInConfiguration).FullName!);
        gridTypeString.SetValue(editGrid, typeof(PlugInConfiguration).FullName!);
        Assert.That(editBaseMethod.Invoke(editConfig, null), Is.Null);
        Assert.That(editGridMethod.Invoke(editGrid, null), Is.Null);

        editTypeString.SetValue(editConfig, typeof(PlugInConfigurationSubclass).FullName!);
        gridTypeString.SetValue(editGrid, typeof(PlugInConfigurationSubclass).FullName!);
        Assert.That(editBaseMethod.Invoke(editConfig, null), Is.Null);
        Assert.That(editGridMethod.Invoke(editGrid, null), Is.Null);

        editTypeString.SetValue(editConfig, typeof(GameConfiguration).FullName!);
        gridTypeString.SetValue(editGrid, typeof(GameConfiguration).FullName!);
        Assert.That(editBaseMethod.Invoke(editConfig, null), Is.EqualTo(typeof(GameConfiguration)));
        Assert.That(editGridMethod.Invoke(editGrid, null), Is.EqualTo(typeof(GameConfiguration)));
    }

    private sealed class PlugInConfigurationSubclass : PlugInConfiguration
    {
    }
}
