// <copyright file="TranslationCoverageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Localization;

using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;
using Bunit;
using Microsoft.AspNetCore.Components.QuickGrid;
using HNMO.GameLogic.PlugIns;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;

/// <summary>Verifies plugin metadata and the shared controls which previously fell back to English.</summary>
[TestFixture]
[NonParallelizable]
public class TranslationCoverageTests
{
    /// <summary>Checks format arguments of existing translations, allowing English fallback.</summary>
    /// <param name="culture">The culture of the translations.</param>
    [TestCase("zh-CN")]
    [TestCase("de")]
    [TestCase("vi")]
    public void ExistingResourcesMatchNeutralPlaceholders(string culture)
    {
        var sets = new (Type Anchor, string Resource)[]
        {
            (typeof(HNMO.DataModel.Configuration.GameConfiguration), "ModelResources"),
            (typeof(HNMO.DataModel.Configuration.GameConfiguration), "Resources"),
            (typeof(HNMO.Interfaces.LocalizedString), "ModelResources"),
            (typeof(MaximumConnectionsPerIpPlugInConfiguration), "ModelResources"),
            (typeof(MaximumConnectionsPerIpPlugInConfiguration), "PlugInResources"),
            (typeof(HNMO.GameServer.GameServer), "PlugInResources"),
            (typeof(HNMO.Network.IpResolverType), "Resources"),
            (typeof(HNMO.Network.IpResolverType), "PlugInResources"),
            (typeof(HNMO.Persistence.Initialization.DataInitializationBase), "PlugInResources"),
            (typeof(HNMO.Web.AdminPanel.Auth.RoleCaption), "Resources"),
            (typeof(HNMO.Web.Map.Properties.Resources), "Resources"),
            (typeof(FieldCaption), "Resources"),
            (typeof(FieldCaption), "PlugInPointResources"),
        };
        foreach (var (anchor, resource) in sets)
        {
            var assembly = anchor.Assembly;
            var name = $"{assembly.GetName().Name}.Properties.{resource}";
            var manager = new ResourceManager(name, assembly);
            using var neutral = manager.GetResourceSet(CultureInfo.InvariantCulture, true, false)!;
            using var translated = manager.GetResourceSet(CultureInfo.GetCultureInfo(culture), true, false)!;
            Assert.That(translated, Is.Not.Null, name);
            AssertExistingTranslations(neutral, translated, name);
        }
    }

    /// <summary>Checks format arguments of the German player messages, which are formatted with game data.</summary>
    [Test]
    public void GermanPlayerMessagesMatchNeutralPlaceholders()
    {
        var manager = HNMO.GameLogic.Properties.PlayerMessage.ResourceManager;
        using var neutral = manager.GetResourceSet(CultureInfo.InvariantCulture, true, false)!;
        using var german = manager.GetResourceSet(CultureInfo.GetCultureInfo("de"), true, false)!;
        Assert.That(german, Is.Not.Null, manager.BaseName);
        AssertExistingTranslations(neutral, german, manager.BaseName);
    }

    /// <summary>Checks that the player messages of a culture are complete and keep the format arguments of the neutral resources.</summary>
    /// <param name="culture">The culture of the translations.</param>
    [TestCase("pt")]
    public void PlayerMessagesAreCompleteAndMatchNeutralPlaceholders(string culture)
    {
        // A separate manager, so that disposing the sets doesn't affect the shared one.
        var manager = new ResourceManager(typeof(HNMO.GameLogic.Properties.PlayerMessage));
        using var neutral = manager.GetResourceSet(CultureInfo.InvariantCulture, true, false)!;
        using var translated = manager.GetResourceSet(CultureInfo.GetCultureInfo(culture), true, false)!;
        Assert.That(translated, Is.Not.Null, manager.BaseName);
        AssertExistingTranslations(neutral, translated, manager.BaseName);
        var missing = neutral.Cast<DictionaryEntry>()
            .Where(entry => entry.Value is string)
            .Select(entry => (string)entry.Key)
            .Where(key => translated.GetString(key) is null)
            .ToList();
        Assert.That(missing, Is.Empty, $"{manager.BaseName}.{culture}");
    }

    /// <summary>Checks that the player messages are resolved in the culture of the player.</summary>
    /// <param name="culture">The culture of the player.</param>
    /// <param name="expected">The expected message.</param>
    [TestCase("pt", "O assistente de jogo automático requer 1000 zen.")]
    public void PlayerMessageIsResolvedInCulture(string culture, string expected)
    {
        var format = HNMO.GameLogic.Properties.PlayerMessage.ResourceManager.GetString(nameof(HNMO.GameLogic.Properties.PlayerMessage.MuHelperRequiresMoney), CultureInfo.GetCultureInfo(culture));
        Assert.That(string.Format(CultureInfo.InvariantCulture, format!, 1000), Is.EqualTo(expected));
    }

    /// <summary>A new English-only key remains usable without requiring a Chinese translation.</summary>
    [Test]
    public void MissingChineseKeyFallsBackToEnglish()
    {
        var manager = new ResourceManager("HNMO.Web.Tests.Localization.FallbackResources", typeof(TranslationCoverageTests).Assembly);
        var culture = CultureInfo.GetCultureInfo("zh-CN");
        using var neutral = manager.GetResourceSet(CultureInfo.InvariantCulture, true, false)!;
        using var chinese = manager.GetResourceSet(culture, true, false)!;
        AssertExistingTranslations(neutral, chinese, manager.BaseName);
        Assert.That(chinese.GetString("EnglishOnly"), Is.Null);
        Assert.That(manager.GetString("EnglishOnly", culture), Is.EqualTo("New English text {0}"));
        Assert.That(manager.GetString("Translated", culture), Is.EqualTo("中文 {0}"));
    }

    /// <summary>Ensures all built-in display attributes resolve valid resource properties.</summary>
    [Test]
    public void BuiltInPluginDisplayResourcesResolveInAllLanguages()
    {
        var assemblies = new[]
        {
            typeof(MaximumConnectionsPerIpPlugInConfiguration).Assembly,
            typeof(HNMO.GameServer.GameServer).Assembly,
            typeof(HNMO.Network.IpResolverType).Assembly,
            typeof(HNMO.Persistence.Initialization.DataInitializationBase).Assembly,
        };
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in new[] { "en", "zh-CN", "de" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                foreach (var type in assemblies.SelectMany(assembly => assembly.GetTypes()))
                {
                    foreach (var member in new MemberInfo[] { type }.Concat(type.GetProperties()))
                    {
                        if (member.GetCustomAttribute<DisplayAttribute>() is not { } display)
                        {
                            continue;
                        }

                        Assert.DoesNotThrow(() => display.GetName(), $"{language}: {type.FullName}.{member.Name} name");
                        Assert.DoesNotThrow(() => display.GetDescription(), $"{language}: {type.FullName}.{member.Name} description");
                    }
                }
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>Checks actual paging and refreshes when the total changes, without replacing pagination state.</summary>
    [Test]
    public async Task ChinesePaginatorUsesTheOriginalGridStateAsync()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
            using var context = new BunitContext();
            var state = new PaginationState { ItemsPerPage = 10 };
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            var items = Enumerable.Range(1, 21).ToList();
            var grid = context.Render<QuickGrid<int>>(parameters => parameters
                .Add(p => p.Items, items.AsQueryable())
                .Add(p => p.Pagination, state));
            var component = context.Render<LocalizedPaginator>(parameters => parameters.Add(p => p.State, state));
            Assert.That(component.Find("div").TextContent, Does.Contain("共 21 条"));
            var next = component.FindAll("button").Single(b => b.TextContent == "下一页");
            next.Click();
            Assert.That(state.CurrentPageIndex, Is.EqualTo(1));
            Assert.That(component.Find("div").TextContent, Does.Contain("第 2 页，共 3 页"));
            component.FindAll("button").Single(b => b.TextContent == "末页").Click();
            Assert.That(state.CurrentPageIndex, Is.EqualTo(2));
            Assert.That(component.FindAll("button").Single(b => b.TextContent == "下一页").HasAttribute("disabled"), Is.True);
            component.FindAll("button").Single(b => b.TextContent == "首页").Click();
            items.Clear();
            await grid.InvokeAsync(() => grid.Instance.RefreshDataAsync());
            component.WaitForAssertion(() => Assert.That(component.Find("div").TextContent, Does.Contain("共 0 条")));
            Assert.That(component.Find("div").TextContent, Does.Contain("第 1 页，共 1 页"));
            Assert.That(component.FindAll("button").All(button => button.HasAttribute("disabled")), Is.True);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>Checks localized validation labels and extension point names without changing identifiers.</summary>
    [Test]
    public void MetadataCaptionsUseChineseResources()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
            var model = new MaximumConnectionsPerIpPlugInConfiguration();
            Assert.That(FieldCaption.Get(new(model, nameof(model.MaximumConnectionsPerIp))), Is.EqualTo("每个 IP 的最大同时连接数"));
            Assert.That(PlugInPointCaption.Get("Periodic Tasks"), Is.EqualTo("定时任务"));
            Assert.That(PlugInPointCaption.Get("External plugin"), Is.EqualTo("External plugin"));
            Assert.That(HNMO.Web.AdminPanel.Auth.RoleCaption.Get("Administrator,Viewer"), Is.EqualTo("管理员, 只读用户"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>Verifies that every GameLogic plug-in and chat command has a Vietnamese name/description in PlugInResources.</summary>
    [Test]
    public void AllGameLogicPlugInsAndCommandsHaveVietnameseText()
    {
        var vi = CultureInfo.GetCultureInfo("vi");
        var missing = new List<string>();
        var plugInTypes = typeof(HNMO.GameLogic.PlugIns.BufferNpc.BufferNpcPlugIn).Assembly
            .GetTypes()
            .Where(t => !t.IsAbstract && t.GetCustomAttributes(inherit: false).Any(a => a.GetType().Name == "PlugInAttribute"));

        foreach (var type in plugInTypes)
        {
            var display = type.GetCustomAttribute<DisplayAttribute>();
            if (display is null)
            {
                continue;
            }

            var hasNeutral = !string.IsNullOrWhiteSpace(display.Name) || !string.IsNullOrWhiteSpace(display.Description);
            if (!hasNeutral)
            {
                continue;
            }

            if (display.ResourceType is null)
            {
                missing.Add($"{type.Name}: DisplayAttribute is missing ResourceType");
                continue;
            }

            var previousCulture = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = vi;
                if (display.ResourceType == typeof(HNMO.GameLogic.Properties.PlugInResources))
                {
                    var manager = new ResourceManager(display.ResourceType);
                    using var viSet = manager.GetResourceSet(vi, true, false);
                    if (!string.IsNullOrWhiteSpace(display.Name) && string.IsNullOrWhiteSpace(viSet?.GetString(display.Name)))
                    {
                        missing.Add($"{type.Name}: missing vi resource for Name '{display.Name}'");
                    }

                    if (!string.IsNullOrWhiteSpace(display.Description) && string.IsNullOrWhiteSpace(viSet?.GetString(display.Description)))
                    {
                        missing.Add($"{type.Name}: missing vi resource for Description '{display.Description}'");
                    }
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(display.Name) && string.IsNullOrWhiteSpace(display.GetName()))
                    {
                        missing.Add($"{type.Name}: empty vi Name '{display.Name}'");
                    }

                    if (!string.IsNullOrWhiteSpace(display.Description) && string.IsNullOrWhiteSpace(display.GetDescription()))
                    {
                        missing.Add($"{type.Name}: empty vi Description '{display.Description}'");
                    }
                }
            }
            finally
            {
                CultureInfo.CurrentUICulture = previousCulture;
            }
        }

        Assert.That(missing, Is.Empty, "Plug-ins or chat commands missing Vietnamese resources:\n" + string.Join("\n", missing));
    }

    /// <summary>Verifies that GameServer HNMO plug-ins and localized update plug-ins have Vietnamese names/descriptions in PlugInResources.</summary>
    [Test]
    public void AllGameServerHnmoPlugInsHaveVietnameseText()
    {
        var vi = CultureInfo.GetCultureInfo("vi");
        var missing = new List<string>();
        var requiredNamedTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "ResetCharacterPointHandlerPlugIn",
            "ItemRepairHandlerPlugIn075",
            "SyncSkillCooldownsPlugIn",
            "FixClassicChatServerClientUpdatePlugIn",
            "RestoreClassicConnectServerUpdatePlugIn",
        };

        var plugInTypes = new[]
            {
                typeof(HNMO.GameServer.GameServer).Assembly,
                typeof(HNMO.Persistence.Initialization.DataInitializationBase).Assembly,
            }
            .SelectMany(a => a.GetTypes())
            .Where(t => !t.IsAbstract && t.GetCustomAttributes(inherit: false).Any(a => a.GetType().Name == "PlugInAttribute"));

        foreach (var type in plugInTypes)
        {
            var display = type.GetCustomAttribute<DisplayAttribute>();
            if (display is null)
            {
                continue;
            }

            var mustHaveResource = type.Name.StartsWith("Hnmo", StringComparison.Ordinal) || requiredNamedTypes.Contains(type.Name);
            if (display.ResourceType is null)
            {
                if (mustHaveResource)
                {
                    missing.Add($"{type.Name}: DisplayAttribute is missing ResourceType");
                }

                continue;
            }

            var manager = new ResourceManager(display.ResourceType);
            using var viSet = manager.GetResourceSet(vi, true, false);
            if (!string.IsNullOrWhiteSpace(display.Name) && string.IsNullOrWhiteSpace(viSet?.GetString(display.Name)))
            {
                missing.Add($"{type.Name}: missing vi resource for Name '{display.Name}'");
            }

            if (!string.IsNullOrWhiteSpace(display.Description) && string.IsNullOrWhiteSpace(viSet?.GetString(display.Description)))
            {
                missing.Add($"{type.Name}: missing vi resource for Description '{display.Description}'");
            }
        }

        Assert.That(missing, Is.Empty, "GameServer or Initialization plug-ins missing Vietnamese resources:\n" + string.Join("\n", missing));
    }

    /// <summary>Verifies that every chat command argument parameter has a Vietnamese label in ChatCommands.</summary>
    [Test]
    public void AllChatCommandParametersHaveVietnameseLabel()
    {
        var missing = new List<string>();
        var commandTypes = typeof(HNMO.GameLogic.PlugIns.BufferNpc.BufferNpcPlugIn).Assembly
            .GetTypes()
            .Where(t => !t.IsAbstract && t.GetCustomAttributes(inherit: false).Any(a => a.GetType().Name == "ChatCommandHelpAttribute"));

        foreach (var type in commandTypes)
        {
            foreach (var attr in type.GetCustomAttributes(inherit: false).Where(a => a.GetType().Name == "ChatCommandHelpAttribute"))
            {
                var argsType = attr.GetType().GetProperty("ArgumentsType")?.GetValue(attr) as Type;
                if (argsType is null)
                {
                    continue;
                }

                foreach (var prop in argsType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (prop.GetCustomAttributes(inherit: false).Any(a => a.GetType().Name == "ArgumentAttribute")
                        && !HNMO.Web.AdminPanel.Pages.ChatCommands.VietnameseParameterNames.ContainsKey(prop.Name))
                    {
                        missing.Add($"{type.Name}.{prop.Name}");
                    }
                }
            }
        }

        Assert.That(missing, Is.Empty, "Chat command parameters missing Vietnamese labels:\n" + string.Join("\n", missing));
    }

    /// <summary>Verifies that <see cref="HNMO.Interfaces.HnmoTime.FormatDisplayLabel"/> uses the active DST offset in summer time.</summary>
    [Test]
    public void FormatDisplayLabelUsesDstOffsetInSummerTime()
    {
        var vi = CultureInfo.GetCultureInfo("vi");
        var zone = HNMO.Interfaces.HnmoTime.BuiltInSydneyFallbackZone;
        var summer = new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc);
        var winter = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc);

        Assert.That(HNMO.Interfaces.HnmoTime.FormatDisplayLabel(zone, vi, summer), Is.EqualTo("Sydney (UTC+11:00)"));
        Assert.That(HNMO.Interfaces.HnmoTime.FormatDisplayLabel(zone, vi, winter), Is.EqualTo("Sydney (UTC+10:00)"));
    }

    private static void AssertExistingTranslations(ResourceSet neutral, ResourceSet translations, string name)
    {
        // Missing translated keys intentionally use ResourceManager's normal English fallback.
        foreach (DictionaryEntry entry in neutral)
        {
            var key = (string)entry.Key;
            var original = (string)entry.Value!;
            var translated = translations.GetString(key);
            if (translated is null)
            {
                continue;
            }

            if (original.Length > 0)
            {
                Assert.That(translated, Is.Not.Empty, $"{name}.{key}");
            }

            var originalArguments = Regex.Matches(original, @"\{[^{}]+\}").Select(match => match.Value);
            var translatedArguments = Regex.Matches(translated, @"\{[^{}]+\}").Select(match => match.Value);
            Assert.That(translatedArguments, Is.EquivalentTo(originalArguments), $"{name}.{key}");
        }
    }
}
