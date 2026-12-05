// <copyright file="FeaturePageCaptionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using HNMO.DataModel;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Services;

/// <summary>
/// Every setting on the plug-in pages of #506 Phase 2 (i047) has a written caption in English and Vietnamese, not the
/// property name split into words ("Is WCoin (C) Allowed", "Price Items").
/// </summary>
[TestFixture]
public sealed class FeaturePageCaptionsTests
{
    /// <summary>The settings types shown on the pages, with the element types of their lists.</summary>
    private static IEnumerable<Type> SettingsTypes()
    {
        var seen = new HashSet<Type>();
        var plugIns = new[]
        {
            typeof(HNMO.GameLogic.Resets.StatResetFeaturePlugIn), typeof(HNMO.GameLogic.PlugIns.MonsterAttributeScaler),
            typeof(HNMO.GameLogic.PlugIns.ServerAnnouncementsPlugIn), typeof(HNMO.GameLogic.PlugIns.MaximumConnectionsPerIpPlugIn),
            typeof(HNMO.GameLogic.PlugIns.LoginTimeoutPlugIn), typeof(HNMO.GameLogic.CashShop.GoblinPointsForPlayTimePlugIn),
            typeof(HNMO.GameLogic.PlayerShopCurrencies.PlayerShopCurrenciesFeaturePlugIn),
        };
        Assert.That(plugIns.Select(t => t.GUID), Is.EquivalentTo(PlugInPages.All.Keys), "the list follows the plug-in pages");
        var queue = new Queue<Type>(plugIns.Select(t => t.GetCustomConfigurationType()).OfType<Type>());
        while (queue.Count > 0)
        {
            var type = queue.Dequeue();
            if (!seen.Add(type))
            {
                continue;
            }

            yield return type;
            foreach (var property in Settable(type))
            {
                var element = property.PropertyType.IsGenericType ? property.PropertyType.GetGenericArguments()[0] : null;
                if (element is { IsClass: true } && element != typeof(string) && element.Namespace?.StartsWith("HNMO.GameLogic", StringComparison.Ordinal) == true)
                {
                    queue.Enqueue(element);
                }
            }
        }
    }

    /// <summary>Every caption is written, in both languages.</summary>
    [Test]
    public void EverySettingHasWrittenCaptionsInEnglishAndVietnamese()
    {
        var missing = new List<string>();
        foreach (var type in SettingsTypes())
        {
            foreach (var property in Settable(type))
            {
                var en = Caption(type, property, "en");
                var vi = Caption(type, property, "vi");
                if ((en == SplitWords(property.Name) && en.Contains(' ', StringComparison.Ordinal)) || en.StartsWith("Is ", StringComparison.Ordinal))
                {
                    missing.Add($"{type.Name}.{property.Name} EN '{en}'");
                }

                if (vi == en)
                {
                    missing.Add($"{type.Name}.{property.Name} VI '{vi}'");
                }
            }
        }

        Assert.That(missing, Is.Empty, string.Join("\n", missing));
        Assert.That(SettingsTypes(), Does.Contain(typeof(HNMO.GameLogic.PlugIns.MonsterAttributeScalerConfiguration.MonsterMapStrength)), "the per-map list of Monster strength is checked too");
    }

    private static IEnumerable<PropertyInfo> Settable(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && (p.CanWrite || p.PropertyType != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(p.PropertyType)))
            .Where(p => p.GetCustomAttribute<System.ComponentModel.BrowsableAttribute>()?.Browsable != false && p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() is null);

    private static string Caption(Type type, PropertyInfo property, string culture)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            return property.GetCustomAttribute<DisplayAttribute>(true)?.GetName() ?? type.GetPropertyCaption(property.Name, CultureInfo.CurrentUICulture);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static string SplitWords(string name) => Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])", " ");
}
