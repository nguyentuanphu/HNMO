// <copyright file="RawEditorSafetyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Reflection;
using System.Threading;
using Bunit;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Form.Modal;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Verifies the i330 Part A safety core for raw data editors: explicit type allow-list,
/// hash-chained redacted audit diffs on all generic writes, Administrator-only account writes
/// (with Operator read-only), and audited account JSON exports.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class RawEditorSafetyTests
{
    private const string EnNotAllowed = "This data type cannot be opened in the raw editor.";
    private const string ViNotAllowed = "Loại dữ liệu này không thể mở trong trình chỉnh sửa thô.";
    private const string EnReadOnly = "Read-only view. Only an Administrator can save changes.";
    private const string ViReadOnly = "Chế độ chỉ đọc. Chỉ Quản trị viên mới được lưu thay đổi.";

    private CultureInfo _previousCulture = null!;
    private CultureInfo _previousUiCulture = null!;

    /// <summary>Saves ambient culture before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentCulture;
        this._previousUiCulture = CultureInfo.CurrentUICulture;
    }

    /// <summary>Restores ambient culture after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentCulture = this._previousCulture;
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>RootTypes contains the exact 39 explicitly linked non-player types, AllowedTypes adds only safe reachable configuration-schema types, and sensitive/entity types stay excluded.</summary>
    [Test]
    public void AllowList_ContainsExact39RootsPlusReachableConfigTypesOnly()
    {
        var navTypes = new HashSet<Type>();
        string[] groups = ["players", "shops", "events", "rules", "items", "skills", "world", "system"];
        var cfgId = Guid.NewGuid();
        foreach (var group in groups)
        {
            foreach (var entry in ConfigNavMenu.EntriesFor(group, cfgId))
            {
                var segments = entry.Href.Split('/', StringSplitOptions.RemoveEmptyEntries);
                Assert.That(segments.Length, Is.GreaterThanOrEqualTo(2), entry.Href);
                var type = AppDomain.CurrentDomain.GetAssemblies()
                    .Where(a => a.FullName?.StartsWith(nameof(HNMO), StringComparison.Ordinal) ?? false)
                    .Select(a => a.GetType(segments[1]))
                    .FirstOrDefault(t => t is not null);
                Assert.That(type, Is.Not.Null, $"Could not resolve {segments[1]}");
                navTypes.Add(type!);
            }
        }

        Assert.That(navTypes, Has.Count.EqualTo(36), "Expected 36 unique allow-listed types from ConfigNavMenu.");
        Assert.That(navTypes, Does.Not.Contain(typeof(Character)));
        navTypes.Add(typeof(HNMO.DataModel.Entities.Guild));
        navTypes.Add(typeof(GameServerDefinition));
        navTypes.Add(typeof(ChatServerDefinition));

        var reachableChildren = RawEditorTypeAllowList.AllowedTypes.Except(RawEditorTypeAllowList.RootTypes).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(RawEditorTypeAllowList.RootTypes, Has.Count.EqualTo(39));
            Assert.That(RawEditorTypeAllowList.RootTypes, Is.EquivalentTo(navTypes));
            Assert.That(reachableChildren, Has.Count.EqualTo(47));
            Assert.That(RawEditorTypeAllowList.AllowedTypes, Has.Count.EqualTo(86));
            Assert.That(reachableChildren.All(t => t.Namespace?.StartsWith("HNMO.DataModel.Entities", StringComparison.Ordinal) is not true), Is.True);
            Assert.That(reachableChildren.All(t => t.IsConfigurationType() && !t.IsAbstract), Is.True);
            Assert.That(reachableChildren.All(t => t.Assembly == typeof(GameConfiguration).Assembly || t.Assembly == typeof(HNMO.AttributeSystem.AttributeDefinition).Assembly), Is.True);
            Assert.That(reachableChildren.SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                .Any(p => Attribute.IsDefined(p, typeof(SecretAttribute), inherit: true) || AdminAuditSanitizer.IsSecretPropertyName(p.Name)), Is.False);

            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(GameConfiguration)), Is.True);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(MonsterDefinition)), Is.True);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(MonsterSpawnArea)), Is.True);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(EnterGate)), Is.True);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(ExitGate)), Is.True);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(QuestItemRequirement)), Is.True);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(QuestMonsterKillRequirement)), Is.True);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(QuestReward)), Is.True);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(PowerUpDefinition)), Is.True);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(HNMO.DataModel.Entities.Guild)), Is.True);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(GameServerDefinition)), Is.True);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(ChatServerDefinition)), Is.True);

            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(Character)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(Account)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(AdminUser)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(Item)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(ItemStorage)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(PlugInConfiguration)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(HNMO.AttributeSystem.SimpleElement)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(GuildMember)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(CastleSiegeGuild)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(CastleSiegeNpcState)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(AppearanceData)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(GensAbuse)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(CastleSiegePendingReward)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(GuildChatBinding)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(BasicModel.MonsterSpawnArea)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(BasicModel.QuestReward)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(BasicModel.Account)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(BasicModel.Character)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(typeof(BasicModel.Item)), Is.False);
            Assert.That(RawEditorTypeAllowList.IsAllowed(null), Is.False);
        });
    }

    /// <summary>Walks every ItemTable/LookupField link target from all 39 roots and every ConfigurationSearchIndexer URL, asserting config children open and account/entity/plugin types are refused.</summary>
    [Test]
    public async Task AllEditLinksFromRootsAndSearchResults_OpenOrRefuseProperlyAsync()
    {
        var disallowedTargets = new HashSet<Type>();
        var allowedTargets = new HashSet<Type>();
        foreach (var root in RawEditorTypeAllowList.RootTypes)
        {
            foreach (var prop in root.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (prop.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                var pt = prop.PropertyType;
                if (pt.IsGenericType)
                {
                    var def = pt.GetGenericTypeDefinition();
                    if (def == typeof(Nullable<>) || (typeof(System.Collections.IEnumerable).IsAssignableFrom(pt) && pt != typeof(string) && pt.GetGenericArguments().Length == 1))
                    {
                        pt = pt.GetGenericArguments()[0];
                    }
                }

                if (pt.IsValueType || pt.IsArray || pt == typeof(string) || pt == typeof(object) || pt == typeof(Type))
                {
                    continue;
                }

                if (pt.IsConfigurationType() && pt != typeof(PlugInConfiguration))
                {
                    allowedTargets.Add(pt);
                }
                else if (pt.Namespace?.StartsWith("HNMO.", StringComparison.Ordinal) is true)
                {
                    disallowedTargets.Add(pt);
                }
            }
        }

        Assert.Multiple(() =>
        {
            foreach (var target in allowedTargets)
            {
                Assert.That(RawEditorTypeAllowList.IsAllowed(target), Is.True, $"Expected link target {target.FullName} to be allowed.");
            }

            foreach (var target in disallowedTargets)
            {
                Assert.That(RawEditorTypeAllowList.IsAllowed(target), Is.False, $"Expected non-config target {target.FullName} to be refused.");
            }
        });

        // Build a populated GameConfiguration covering maps, spawns, gates, quests, crafting, buffs, power-ups, merchant storage, items, and plugins.
        var config = new BasicModel.GameConfiguration { Id = Guid.NewGuid() };
        var attr = new BasicModel.AttributeDefinition(Guid.NewGuid(), "Strength", string.Empty);
        config.Attributes.Add(attr);
        var powerUpValue = new BasicModel.PowerUpDefinitionValue { Id = Guid.NewGuid(), Value = 10, AggregateType = HNMO.AttributeSystem.AggregateType.AddRaw };
        var powerUp = new BasicModel.PowerUpDefinition { Id = Guid.NewGuid(), TargetAttribute = attr, Boost = powerUpValue };
        var magicEffect = new BasicModel.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 1, Name = "Buff" };
        magicEffect.PowerUpDefinitions.Add(powerUp);
        config.MagicEffects.Add(magicEffect);

        var itemDef = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 15, Name = "Jewel" };
        itemDef.BasePowerUpAttributes.Add(new BasicModel.ItemBasePowerUpDefinition { Id = Guid.NewGuid(), TargetAttribute = attr });
        config.Items.Add(itemDef);

        var map = new BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 0, Name = "Lorencia", BattleZone = new BasicModel.BattleZoneDefinition { Id = Guid.NewGuid() } };
        var spawn = new BasicModel.MonsterSpawnArea { Id = Guid.NewGuid(), Quantity = 1 };
        var enterGate = new BasicModel.EnterGate { Id = Guid.NewGuid(), Number = 1 };
        var exitGate = new BasicModel.ExitGate { Id = Guid.NewGuid(), IsSpawnGate = true };
        map.MonsterSpawns.Add(spawn);
        map.EnterGates.Add(enterGate);
        map.ExitGates.Add(exitGate);
        map.TerrainVariants.Add(new BasicModel.GameMapTerrainVariant { Id = Guid.NewGuid(), Number = 1, Description = "default" });
        config.Maps.Add(map);

        var rewardItem = new BasicModel.Item { Id = Guid.NewGuid(), Definition = itemDef, ItemSlot = 0 };
        var merchantStore = new BasicModel.ItemStorage { Id = Guid.NewGuid() };
        merchantStore.Items.Add(new BasicModel.Item { Id = Guid.NewGuid(), Definition = itemDef, ItemSlot = 1 });
        var npc = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 257, Designation = "Elf Soldier", MerchantStore = merchantStore };
        npc.Attributes.Add(new BasicModel.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = attr, Value = 5 });

        var quest = new BasicModel.QuestDefinition { Id = Guid.NewGuid(), Group = 1, Number = 1, Name = "Starter", QuestGiver = npc };
        var reqItem = new BasicModel.QuestItemRequirement { Id = Guid.NewGuid(), Item = itemDef, MinimumNumber = 1 };
        var reqKill = new BasicModel.QuestMonsterKillRequirement { Id = Guid.NewGuid(), Monster = npc, MinimumNumber = 2 };
        var questReward = new BasicModel.QuestReward { Id = Guid.NewGuid(), RewardType = QuestRewardType.Experience, Value = 100, ItemReward = rewardItem };
        quest.RequiredItems.Add(reqItem);
        quest.RequiredMonsterKills.Add(reqKill);
        quest.Rewards.Add(questReward);
        npc.Quests.Add(quest);

        var craftingSettings = new BasicModel.SimpleCraftingSettings { Id = Guid.NewGuid() };
        craftingSettings.RequiredItems.Add(new BasicModel.ItemCraftingRequiredItem { Id = Guid.NewGuid(), MinimumAmount = 1 });
        craftingSettings.ResultItems.Add(new BasicModel.ItemCraftingResultItem { Id = Guid.NewGuid() });
        npc.ItemCraftings.Add(new BasicModel.ItemCrafting { Id = Guid.NewGuid(), Name = "Mix", SimpleCraftingSettings = craftingSettings });
        config.Monsters.Add(npc);

        var plugIn = new BasicModel.PlugInConfiguration { Id = Guid.NewGuid(), TypeId = Guid.NewGuid() };
        config.PlugInConfigurations.Add(plugIn);

        var searchEntries = await ConfigurationSearchIndexer.BuildSearchIndexAsync(config, config.Id).ConfigureAwait(false);
        var editConfigUrls = searchEntries
            .Select(e => e.Url)
            .Where(u => u.StartsWith("/edit-config/", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        Assert.That(editConfigUrls, Is.Not.Empty);
        Assert.That(searchEntries.Any(e => e.Url == $"/plugins?id={plugIn.Id}"), Is.True, "PlugInConfiguration must link to /plugins.");

        var resolvedTypes = new HashSet<Type>();
        foreach (var url in editConfigUrls)
        {
            var path = url.Split('?')[0];
            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            Assert.That(segments.Length, Is.GreaterThanOrEqualTo(2), url);
            var typeName = segments[1];
            var type = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.FullName?.StartsWith(nameof(HNMO), StringComparison.Ordinal) ?? false)
                .Select(a => a.GetType(typeName))
                .FirstOrDefault(t => t is not null);
            Assert.That(type, Is.Not.Null, $"Search URL type did not resolve: {url}");
            Assert.That(RawEditorTypeAllowList.IsAllowed(type), Is.True, $"Search URL emitted disallowed type: {url}");
            resolvedTypes.Add(type!);
        }

        Assert.Multiple(() =>
        {
            Assert.That(resolvedTypes, Does.Contain(typeof(MonsterSpawnArea)));
            Assert.That(resolvedTypes, Does.Contain(typeof(EnterGate)));
            Assert.That(resolvedTypes, Does.Contain(typeof(ExitGate)));
            Assert.That(resolvedTypes, Does.Contain(typeof(QuestItemRequirement)));
            Assert.That(resolvedTypes, Does.Contain(typeof(QuestMonsterKillRequirement)));
            Assert.That(resolvedTypes, Does.Contain(typeof(QuestReward)));
            Assert.That(resolvedTypes, Does.Contain(typeof(SimpleCraftingSettings)));
            Assert.That(resolvedTypes, Does.Contain(typeof(ItemCraftingRequiredItem)));
            Assert.That(resolvedTypes, Does.Contain(typeof(ItemCraftingResultItem)));
            Assert.That(resolvedTypes, Does.Contain(typeof(PowerUpDefinition)));
            Assert.That(resolvedTypes, Does.Contain(typeof(PowerUpDefinitionValue)));
            Assert.That(resolvedTypes, Does.Not.Contain(typeof(ItemStorage)));
            Assert.That(resolvedTypes, Does.Not.Contain(typeof(Item)));
            Assert.That(resolvedTypes, Does.Not.Contain(typeof(Character)));
            Assert.That(resolvedTypes, Does.Not.Contain(typeof(Account)));
            Assert.That(resolvedTypes, Does.Not.Contain(typeof(PlugInConfiguration)));
            Assert.That(resolvedTypes, Does.Not.Contain(typeof(HNMO.AttributeSystem.SimpleElement)));
        });

        // Actually render EditConfig for key reachable child types and confirm they open (no refusal banner, render <form>).
        (Type Type, object Model, Guid Id)[] childSamples =
        [
            (typeof(MonsterSpawnArea), spawn, spawn.Id),
            (typeof(EnterGate), enterGate, enterGate.Id),
            (typeof(ExitGate), exitGate, exitGate.Id),
            (typeof(QuestItemRequirement), reqItem, reqItem.Id),
            (typeof(QuestMonsterKillRequirement), reqKill, reqKill.Id),
            (typeof(QuestReward), questReward, questReward.Id),
            (typeof(SimpleCraftingSettings), craftingSettings, craftingSettings.Id),
            (typeof(PowerUpDefinition), powerUp, powerUp.Id),
        ];

        foreach (var (childType, model, id) in childSamples)
        {
            var ctx = new Mock<IContext>();
            ctx.Setup(c => c.GetByIdAsync(id, childType, It.IsAny<CancellationToken>())).ReturnsAsync(model);
            var provider = new Mock<IPersistenceContextProvider>();
            provider.Setup(p => p.CreateNewTypedContext(childType, true, It.IsAny<GameConfiguration?>())).Returns(ctx.Object);
            var source = CreateConfigSourceMock(config, ctx.Object);
            source.Setup(s => s.IsSupporting(childType)).Returns(false);

            using var bunit = new BunitContext();
            bunit.JSInterop.Mode = JSRuntimeMode.Loose;
            bunit.AddAdministratorAuthorization();
            RegisterSharedServices(bunit, source.Object, provider.Object, Mock.Of<IToastService>(), new TestModalService(true), new SealedAuditRepository(), AdminRoles.Administrator);

            var cut = bunit.Render<EditConfig>(p => p
                .Add(e => e.TypeString, childType.FullName!)
                .Add(e => e.Id, id));
            cut.WaitForState(() => cut.FindAll("form").Count == 1, TimeSpan.FromSeconds(5));
            Assert.That(cut.Markup, Does.Not.Contain(EnNotAllowed), childType.FullName);
        }

        // Confirm sensitive non-config targets reached via properties are explicitly refused in EditConfig.
        foreach (var refusedType in new[] { typeof(ItemStorage), typeof(Item), typeof(Character), typeof(Account), typeof(PlugInConfiguration) })
        {
            using var bunit = new BunitContext();
            bunit.AddAdministratorAuthorization();
            var provider = new Mock<IPersistenceContextProvider>();
            RegisterSharedServices(bunit, Mock.Of<IDataSource<GameConfiguration>>(), provider.Object, Mock.Of<IToastService>(), new TestModalService(true), new SealedAuditRepository(), AdminRoles.Administrator);

            var cut = bunit.Render<EditConfig>(p => p.Add(e => e.TypeString, refusedType.FullName!));
            Assert.That(cut.Markup, Does.Contain(EnNotAllowed), refusedType.FullName);
            Assert.That(cut.FindAll("form"), Is.Empty, refusedType.FullName);
            provider.Verify(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<GameConfiguration?>()), Times.Never);
        }
    }

    /// <summary>EditConfig refuses unlisted and unknown types in EN and VI without throwing.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="typeName">Unlisted or unknown type full name.</param>
    [TestCase("en", "HNMO.DataModel.Entities.Character")]
    [TestCase("en", "HNMO.DataModel.Entities.Account")]
    [TestCase("vi", "HNMO.DataModel.Entities.Account")]
    [TestCase("en", "HNMO.Persistence.AdminAuth.AdminUser")]
    [TestCase("en", "HNMO.DataModel.Entities.GensAbuse")]
    [TestCase("en", "HNMO.DataModel.Entities.UnknownType")]
    [TestCase("vi", "HNMO.DataModel.Entities.UnknownType")]
    public void EditConfig_RefusesUnlistedOrUnknownTypeWithLocalizedError(string culture, string typeName)
    {
        SetCulture(culture);
        using var bunit = new BunitContext();
        bunit.AddAdministratorAuthorization();
        var provider = new Mock<IPersistenceContextProvider>();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        RegisterSharedServices(bunit, configSource.Object, provider.Object, Mock.Of<IToastService>(), new TestModalService(true), new SealedAuditRepository(), AdminRoles.Administrator);

        var cut = bunit.Render<EditConfig>(p => p.Add(e => e.TypeString, typeName));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain(culture == "vi" ? ViNotAllowed : EnNotAllowed));
            Assert.That(cut.FindAll("form"), Is.Empty);
            provider.Verify(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<GameConfiguration?>()), Times.Never);
        });
    }

    /// <summary>EditConfigGrid refuses unlisted and unknown types in EN and VI without throwing.</summary>
    /// <param name="culture">Culture code.</param>
    /// <param name="typeName">Unlisted or unknown type full name.</param>
    [TestCase("en", "HNMO.DataModel.Entities.Character")]
    [TestCase("en", "HNMO.DataModel.Entities.Account")]
    [TestCase("vi", "HNMO.DataModel.Entities.Account")]
    [TestCase("en", "HNMO.Persistence.AdminAuth.AdminUser")]
    [TestCase("en", "HNMO.DataModel.Entities.GensAbuse")]
    [TestCase("en", "HNMO.DataModel.Entities.UnknownType")]
    [TestCase("vi", "HNMO.DataModel.Entities.UnknownType")]
    public void EditConfigGrid_RefusesUnlistedOrUnknownTypeWithLocalizedError(string culture, string typeName)
    {
        SetCulture(culture);
        using var bunit = new BunitContext();
        bunit.AddAdministratorAuthorization();
        var provider = new Mock<IPersistenceContextProvider>();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        RegisterSharedServices(bunit, configSource.Object, provider.Object, Mock.Of<IToastService>(), new TestModalService(true), new SealedAuditRepository(), AdminRoles.Administrator);
        bunit.Services.AddSingleton<CreationPanelService>();

        var cut = bunit.Render<EditConfigGrid>(p => p.Add(e => e.TypeString, typeName));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain(culture == "vi" ? ViNotAllowed : EnNotAllowed));
            Assert.That(cut.FindAll("table"), Is.Empty);
            provider.Verify(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<GameConfiguration?>()), Times.Never);
        });
    }

    /// <summary>EditConfig saves write a hash-chained audit entry with actor, realm, entity id, and redacted diff.</summary>
    [Test]
    public async Task EditConfig_Save_WritesHashChainedRedactedAuditEntryAsync()
    {
        var config = new BasicModel.GameConfiguration { Id = Guid.NewGuid(), ExperienceRate = 3 };
        var pending = new[]
        {
            new PendingEntityChange(
                nameof(GameConfiguration),
                config.Id.ToString("D"),
                "Modified",
                [
                    new PendingPropertyChange(nameof(GameConfiguration.ExperienceRate), 3f, 7f, IsSecret: false),
                    new PendingPropertyChange("PasswordHash", "old-hash-secret", "new-hash-secret", IsSecret: false),
                    new PendingPropertyChange("SecurityCode", "old-sec-secret", "new-sec-secret", IsSecret: false),
                    new PendingPropertyChange("VaultPassword", "old-vault-secret", "new-vault-secret", IsSecret: false),
                    new PendingPropertyChange("CustomPin", "old-pin-secret", "new-pin-secret", IsSecret: true),
                ]),
        };
        var ctx = new Mock<IContext>();
        ctx.Setup(c => c.GetPendingChanges()).Returns(pending);
        ctx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var source = CreateConfigSourceMock(config, ctx.Object);
        var audit = new SealedAuditRepository();

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.AddAdministratorAuthorization();
        RegisterSharedServices(bunit, source.Object, Mock.Of<IPersistenceContextProvider>(), Mock.Of<IToastService>(), new TestModalService(true), audit, AdminRoles.Administrator, season: "s6");

        var editor = bunit.Render<EditConfig>(p => p.Add(e => e.TypeString, typeof(GameConfiguration).FullName!));
        editor.WaitForState(() => editor.FindAll("form").Count == 1);
        await editor.Find("form").SubmitAsync().ConfigureAwait(false);

        var (entries, _) = await audit.ReadAsync(0, 10, default).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            ctx.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
            Assert.That(entries, Has.Count.EqualTo(1));
            Assert.That(entries[0].Operation, Is.EqualTo("raw_editor_save"));
            Assert.That(entries[0].PrincipalName, Is.EqualTo("host-admin"));
            Assert.That(entries[0].Outcome, Is.EqualTo("Succeeded"));
            Assert.That(entries[0].EntryHash, Is.Not.Empty);
            Assert.That(entries[0].ChainSequence, Is.EqualTo(1));
            Assert.That(entries[0].ArgumentsJson, Does.Contain("\"realm\":\"s6\""));
            Assert.That(entries[0].ArgumentsJson, Does.Contain("\"entityType\":\"GameConfiguration\""));
            Assert.That(entries[0].ArgumentsJson, Does.Contain(config.Id.ToString("D")));
            Assert.That(entries[0].ArgumentsJson, Does.Contain("\"before\":3"));
            Assert.That(entries[0].ArgumentsJson, Does.Contain("\"after\":7"));
            Assert.That(entries[0].ArgumentsJson, Does.Contain("[redacted]"));
            Assert.That(entries[0].ArgumentsJson, Does.Not.Contain("hash-secret"));
            Assert.That(entries[0].ArgumentsJson, Does.Not.Contain("sec-secret"));
            Assert.That(entries[0].ArgumentsJson, Does.Not.Contain("vault-secret"));
            Assert.That(entries[0].ArgumentsJson, Does.Not.Contain("pin-secret"));
            Assert.That(AdminAuditHashChain.Verify(entries).IsValid, Is.True);
        });
    }

    /// <summary>Grid create, duplicate, and delete all write hash-chained audit entries with redacted diffs.</summary>
    [Test]
    public async Task EditConfigGrid_CreateDuplicateDelete_AllAuditWithValidChainAsync()
    {
        var config = new BasicModel.GameConfiguration { Id = Guid.NewGuid() };
        var existingMonster = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 1, Designation = "Spider" };
        var createdMonster = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 2, Designation = "Bud" };
        var duplicatedMonster = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 3, Designation = "Spider Copy" };

        var deleteCtx = new Mock<IContext>();
        deleteCtx.Setup(c => c.GetByIdAsync(existingMonster.Id, typeof(MonsterDefinition), It.IsAny<CancellationToken>())).ReturnsAsync(existingMonster);
        deleteCtx.Setup(c => c.DeleteAsync(existingMonster)).ReturnsAsync(true);
        deleteCtx.Setup(c => c.GetPendingChanges()).Returns([
            new PendingEntityChange(nameof(MonsterDefinition), existingMonster.Id.ToString("D"), "Deleted",
            [
                new PendingPropertyChange(nameof(MonsterDefinition.Designation), "Spider", null, IsSecret: false),
                new PendingPropertyChange("SecurityCode", "del-secret", null, IsSecret: false),
            ]),
        ]);
        deleteCtx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var createCtx = new Mock<IContext>();
        createCtx.Setup(c => c.CreateNew(typeof(MonsterDefinition), It.IsAny<object?[]>())).Returns(createdMonster);
        createCtx.Setup(c => c.GetPendingChanges()).Returns([
            new PendingEntityChange(nameof(MonsterDefinition), createdMonster.Id.ToString("D"), "Added",
            [
                new PendingPropertyChange(nameof(MonsterDefinition.Designation), null, "Bud", IsSecret: false),
                new PendingPropertyChange("PasswordHash", null, "create-secret", IsSecret: false),
            ]),
        ]);
        createCtx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var dupCtx = new Mock<IContext>();
        dupCtx.Setup(c => c.GetByIdAsync(existingMonster.Id, typeof(MonsterDefinition), It.IsAny<CancellationToken>())).ReturnsAsync(existingMonster);
        dupCtx.Setup(c => c.CreateNew(typeof(MonsterDefinition), It.IsAny<object?[]>())).Returns(duplicatedMonster);
        dupCtx.Setup(c => c.GetPendingChanges()).Returns([
            new PendingEntityChange(nameof(MonsterDefinition), duplicatedMonster.Id.ToString("D"), "Added",
            [
                new PendingPropertyChange(nameof(MonsterDefinition.Designation), null, "Spider Copy", IsSecret: false),
                new PendingPropertyChange("VaultPassword", null, "dup-secret", IsSecret: false),
            ]),
        ]);
        dupCtx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var provider = new Mock<IPersistenceContextProvider>();
        provider.SetupSequence(p => p.CreateNewTypedContext(typeof(MonsterDefinition), It.IsAny<bool>(), It.IsAny<GameConfiguration?>()))
            .Returns(createCtx.Object)
            .Returns(dupCtx.Object)
            .Returns(deleteCtx.Object);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.IsSupporting(typeof(MonsterDefinition))).Returns(true);
        source.Setup(s => s.GetAll(typeof(MonsterDefinition))).Returns(new[] { existingMonster });
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.As<IDataSource>().Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.Setup(s => s.ForceDiscardChangesAsync()).Returns(ValueTask.CompletedTask);

        var audit = new SealedAuditRepository();
        var modal = new TestModalService(true);
        var creationPanel = new CreationPanelService(modal);

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.AddAdministratorAuthorization();
        RegisterSharedServices(bunit, source.Object, provider.Object, Mock.Of<IToastService>(), modal, audit, AdminRoles.Administrator, season: "classic");
        bunit.Services.AddSingleton(creationPanel);

        var grid = bunit.Render<EditConfigGrid>(p => p.Add(e => e.TypeString, typeof(MonsterDefinition).FullName!));
        try
        {
            grid.WaitForState(() => grid.FindAll("button.btn-danger").Count == 1, TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            Assert.Fail($"Grid never rendered row button. Exception: {ex.Message}\nMarkup:\n{grid.Markup}");
        }

        // Create
        await grid.Find(".add-new-bar button").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);
        Assert.That(creationPanel.Current, Is.Not.Null, "Create session did not start.");
        await creationPanel.CompleteAsync().ConfigureAwait(false);

        // Duplicate
        grid.WaitForState(() => grid.FindAll("button.btn-secondary").Count == 1, TimeSpan.FromSeconds(5));
        await grid.Find("button.btn-secondary").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);
        Assert.That(creationPanel.Current, Is.Not.Null, "Duplicate session did not start.");
        await creationPanel.CompleteAsync().ConfigureAwait(false);

        // Delete
        grid.WaitForState(() => grid.FindAll("button.btn-danger").Count == 1, TimeSpan.FromSeconds(5));
        await grid.Find("button.btn-danger").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);

        var (entries, _) = await audit.ReadAsync(0, 10, default).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(entries.Select(e => e.Operation), Is.EquivalentTo(new[] { "raw_editor_create", "raw_editor_duplicate", "raw_editor_delete" }));
            Assert.That(entries.All(e => e.PrincipalName == "host-admin" && e.Outcome == "Succeeded" && e.ArgumentsJson.Contains("\"realm\":\"classic\"", StringComparison.Ordinal)), Is.True);
            Assert.That(entries.All(e => e.ChainSequence > 0 && !string.IsNullOrEmpty(e.EntryHash)), Is.True);
            var dupEntry = entries.Single(e => e.Operation == "raw_editor_duplicate");
            Assert.That(dupEntry.ArgumentsJson, Does.Contain(existingMonster.Id.ToString("D")));
            var delEntry = entries.Single(e => e.Operation == "raw_editor_delete");
            Assert.That(delEntry.ArgumentsJson, Does.Contain("\"before\":\"Spider\""));
            var combined = string.Join('\n', entries.Select(e => e.ArgumentsJson));
            Assert.That(combined, Does.Contain("[redacted]"));
            Assert.That(combined, Does.Not.Contain("create-secret"));
            Assert.That(combined, Does.Not.Contain("dup-secret"));
            Assert.That(combined, Does.Not.Contain("del-secret"));
            Assert.That(AdminAuditHashChain.Verify(entries).IsValid, Is.True);
        });
    }

    /// <summary>EditAccount is read-only for Operator (banner, disabled fieldset, no Save button, no JSON download link).</summary>
    /// <param name="culture">Culture code.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void EditAccount_OperatorSeesReadOnlyViewWithoutSaveOrDownload(string culture)
    {
        SetCulture(culture);
        var account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "player1" };
        var ctx = new Mock<IContext>();
        var accountSource = CreateAccountSourceMock(account, ctx.Object);
        var audit = new SealedAuditRepository();

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        AddOperatorOnlyAuthorization(bunit);
        RegisterSharedServices(bunit, Mock.Of<IDataSource<GameConfiguration>>(), Mock.Of<IPersistenceContextProvider>(), Mock.Of<IToastService>(), new TestModalService(true), audit, AdminRoles.Operator);
        bunit.Services.AddSingleton(accountSource.Object);
        bunit.ComponentFactories.AddStub<AccountVipStatus>();

        var cut = bunit.Render<EditAccount>(p => p
            .Add(e => e.AccountId, account.Id)
            .Add(e => e.TypeString, typeof(Account).FullName!)
            .Add(e => e.Id, account.Id));
        cut.WaitForState(() => cut.FindAll("form").Count == 1);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain(culture == "vi" ? ViReadOnly : EnReadOnly));
            Assert.That(cut.FindAll("fieldset[disabled]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("button[type='submit']"), Is.Empty);
            Assert.That(cut.FindAll("a[download]"), Is.Empty);
        });
    }

    /// <summary>EditAccount refuses non-account types so Operator cannot fall back to arbitrary typed contexts.</summary>
    [Test]
    public void EditAccount_DisallowedType_IsRefused()
    {
        var provider = new Mock<IPersistenceContextProvider>();
        var accountSource = new Mock<IDataSource<Account>>();
        accountSource.Setup(s => s.IsSupporting(It.IsAny<Type>())).Returns(false);

        using var bunit = new BunitContext();
        AddOperatorOnlyAuthorization(bunit);
        RegisterSharedServices(bunit, Mock.Of<IDataSource<GameConfiguration>>(), provider.Object, Mock.Of<IToastService>(), new TestModalService(true), new SealedAuditRepository(), AdminRoles.Operator);
        bunit.Services.AddSingleton(accountSource.Object);

        var cut = bunit.Render<EditAccount>(p => p
            .Add(e => e.AccountId, Guid.NewGuid())
            .Add(e => e.TypeString, typeof(GameConfiguration).FullName!)
            .Add(e => e.Id, Guid.NewGuid()));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain(EnNotAllowed));
            provider.Verify(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<GameConfiguration?>()), Times.Never);
        });
    }

    /// <summary>EditAccount non-gift and gift saves both require Administrator and write redacted hash-chained audit diffs.</summary>
    /// <param name="isGift">Whether to trigger the gift path by raising item level.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task EditAccount_AdministratorSave_AuditsWithRedactedDiffAsync(bool isGift)
    {
        var item = new BasicModel.Item { Id = Guid.NewGuid(), Definition = new BasicModel.ItemDefinition { Name = "Sword" }, Level = 0, Durability = 20, ItemSlot = 12 };
        var vault = new BasicModel.ItemStorage { Id = Guid.NewGuid() };
        vault.Items.Add(item);
        var account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "hero01", Vault = vault };

        var ctx = new Mock<IContext>();
        ctx.Setup(c => c.GetPendingChanges()).Returns([
            new PendingEntityChange(nameof(Account), account.Id.ToString("D"), "Modified",
            [
                new PendingPropertyChange(nameof(Account.EMail), "a@b.test", "c@d.test", IsSecret: false),
                new PendingPropertyChange(nameof(Account.PasswordHash), "pw-old", "pw-new", IsSecret: false),
                new PendingPropertyChange(nameof(Account.SecurityCode), "sc-old", "sc-new", IsSecret: false),
                new PendingPropertyChange(nameof(Account.VaultPassword), "vp-old", "vp-new", IsSecret: false),
            ]),
        ]);
        ctx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var accountSource = CreateAccountSourceMock(account, ctx.Object);
        var audit = new SealedAuditRepository();
        var toastErrors = new List<string>();
        var toast = new Mock<IToastService>();
        toast.Setup(t => t.ShowError(It.IsAny<string>(), It.IsAny<string?>()))
            .Callback<string, string?>((msg, _) => toastErrors.Add(msg));

        var previousSettingsPath = AdminGiftAuthorityService.HostSettingsPathOverride;
        var tempSettingsDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-raw-editor-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempSettingsDir);
        AdminGiftAuthorityService.HostSettingsPathOverride = System.IO.Path.Combine(tempSettingsDir, "host-settings.json");
        try
        {
            using var bunit = new BunitContext();
            bunit.JSInterop.Mode = JSRuntimeMode.Loose;
            bunit.AddAdministratorAuthorization();
            RegisterSharedServices(bunit, Mock.Of<IDataSource<GameConfiguration>>(), Mock.Of<IPersistenceContextProvider>(), toast.Object, new TestModalService(true), audit, AdminRoles.Administrator, season: "s9");
            bunit.Services.AddSingleton(accountSource.Object);
            bunit.ComponentFactories.AddStub<AccountVipStatus>();

            var cut = bunit.Render<EditAccount>(p => p
                .Add(e => e.AccountId, account.Id)
                .Add(e => e.TypeString, typeof(Account).FullName!)
                .Add(e => e.Id, account.Id));
            cut.WaitForState(() => cut.FindAll("form").Count == 1);

            Assert.That(cut.FindAll("fieldset[disabled]"), Is.Empty);
            Assert.That(cut.FindAll("button[type='submit']"), Is.Not.Empty);
            Assert.That(cut.FindAll("a[download]"), Has.Count.EqualTo(1));

            if (isGift)
            {
                item.Level = 15;
            }

            await cut.Find("form").SubmitAsync().ConfigureAwait(false);

            var (entries, _) = await audit.ReadAsync(0, 10, default).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                ctx.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once, $"Toast errors: {string.Join(" | ", toastErrors)}");
                Assert.That(entries, Has.Count.EqualTo(1), $"Toast errors: {string.Join(" | ", toastErrors)}");
                Assert.That(entries[0].Operation, Is.EqualTo(isGift ? "admin_inventory_edit" : "raw_editor_save"));
                Assert.That(entries[0].PrincipalName, Is.EqualTo("host-admin"));
                Assert.That(entries[0].Outcome, Is.EqualTo("Succeeded"));
                Assert.That(entries[0].ChainSequence, Is.EqualTo(1));
                Assert.That(entries[0].EntryHash, Is.Not.Empty);
                Assert.That(entries[0].ArgumentsJson, Does.Contain("\"realm\":\"s9\""));
                Assert.That(entries[0].ArgumentsJson, Does.Contain("\"entityType\":\"Account\""));
                Assert.That(entries[0].ArgumentsJson, Does.Contain(account.Id.ToString("D")));
                Assert.That(entries[0].ArgumentsJson, Does.Contain("[redacted]"));
                Assert.That(entries[0].ArgumentsJson, Does.Not.Contain("pw-old"));
                Assert.That(entries[0].ArgumentsJson, Does.Not.Contain("pw-new"));
                Assert.That(entries[0].ArgumentsJson, Does.Not.Contain("sc-old"));
                Assert.That(entries[0].ArgumentsJson, Does.Not.Contain("vp-old"));
                Assert.That(AdminAuditHashChain.Verify(entries).IsValid, Is.True);
            });
        }
        finally
        {
            AdminGiftAuthorityService.HostSettingsPathOverride = previousSettingsPath;
            try
            {
                System.IO.Directory.Delete(tempSettingsDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failures.
            }
        }
    }

    /// <summary>Operator cannot bypass UI read-only state on EditAccount save or gift paths.</summary>
    [Test]
    public async Task EditAccount_OperatorCannotExecuteGiftSaveAsync()
    {
        var item = new BasicModel.Item { Id = Guid.NewGuid(), Definition = new BasicModel.ItemDefinition { Name = "Sword" }, Level = 0, Durability = 20, ItemSlot = 12 };
        var vault = new BasicModel.ItemStorage { Id = Guid.NewGuid() };
        vault.Items.Add(item);
        var account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "hero02", Vault = vault };

        var ctx = new Mock<IContext>();
        var accountSource = CreateAccountSourceMock(account, ctx.Object);
        var toast = new Mock<IToastService>();
        var audit = new SealedAuditRepository();

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        AddOperatorOnlyAuthorization(bunit);
        RegisterSharedServices(bunit, Mock.Of<IDataSource<GameConfiguration>>(), Mock.Of<IPersistenceContextProvider>(), toast.Object, new TestModalService(true), audit, AdminRoles.Operator);
        bunit.Services.AddSingleton(accountSource.Object);
        bunit.ComponentFactories.AddStub<AccountVipStatus>();

        var cut = bunit.Render<TestableEditAccount>(p => p
            .Add(e => e.AccountId, account.Id)
            .Add(e => e.TypeString, typeof(Account).FullName!)
            .Add(e => e.Id, account.Id));
        cut.WaitForState(() => cut.FindAll("form").Count == 1);

        item.Level = 15;
        await cut.Find("form").SubmitAsync().ConfigureAwait(false);

        var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await cut.Instance.InvokeSaveContextForTestAsync(ctx.Object).ConfigureAwait(false));
        Assert.That(ex!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));
        ctx.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        Assert.That((await audit.ReadAsync(0, 10, default).ConfigureAwait(false)).Items, Is.Empty);
    }

    /// <summary>Operator sees ItemEdit on EditAccount inside a disabled fieldset with no Save button.</summary>
    [Test]
    public void EditAccount_Item_OperatorSeesReadOnlyViewWithoutSaveButton()
    {
        var item = new BasicModel.Item { Id = Guid.NewGuid(), Definition = new BasicModel.ItemDefinition { Name = "Sword" }, Level = 3, Durability = 20, ItemSlot = 12 };
        var vault = new BasicModel.ItemStorage { Id = Guid.NewGuid() };
        vault.Items.Add(item);
        var account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "player2", Vault = vault };
        var accountSource = CreateAccountSourceMock(account, Mock.Of<IContext>());
        accountSource.Setup(s => s.Get(item.Id)).Returns(item);

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        AddOperatorOnlyAuthorization(bunit);
        RegisterSharedServices(bunit, Mock.Of<IDataSource<GameConfiguration>>(), Mock.Of<IPersistenceContextProvider>(), Mock.Of<IToastService>(), new TestModalService(true), new SealedAuditRepository(), AdminRoles.Operator);
        bunit.Services.AddSingleton(accountSource.Object);

        var cut = bunit.Render<EditAccount>(p => p
            .Add(e => e.AccountId, account.Id)
            .Add(e => e.TypeString, typeof(Item).FullName!)
            .Add(e => e.Id, item.Id));
        cut.WaitForState(() => cut.FindAll("form").Count == 1);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain(EnReadOnly));
            Assert.That(cut.FindAll("fieldset[disabled]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("button[type='submit']"), Is.Empty);
            Assert.That(cut.FindAll("a[download]"), Is.Empty);
        });
    }

    /// <summary>Oversized pending diffs are bounded and marked truncated under the 16 KB audit limit.</summary>
    [Test]
    public void RawEditorAudit_BuildBoundedDiff_TruncatesUnderLimit()
    {
        var largeChanges = Enumerable.Range(0, 60)
            .Select(i => new PendingEntityChange(
                nameof(MonsterDefinition),
                Guid.NewGuid().ToString("D"),
                "Modified",
                [new PendingPropertyChange($"Prop{i}", new string('a', 400), new string('b', 400), IsSecret: false)]))
            .ToArray();

        var diff = RawEditorAudit.BuildBoundedDiff(largeChanges, 15000);
        var serialized = diff.ToJsonString();

        Assert.Multiple(() =>
        {
            Assert.That(serialized.Length, Is.LessThanOrEqualTo(15000));
            Assert.That(diff["truncated"]?.GetValue<bool>(), Is.True);
            Assert.That(diff["changeCount"]?.GetValue<int>(), Is.EqualTo(60));
        });
    }

    /// <summary>Secret attribute protects Account.PasswordHash and PlugInConfiguration.CustomConfiguration, and RawEditorAudit redacts CustomConfiguration even if unmarked.</summary>
    [Test]
    public async Task PlugInCustomConfigurationAndPasswordHash_AreSecretAndRedactedInAuditAsync()
    {
        var customConfigProp = typeof(PlugInConfiguration).GetProperty(nameof(PlugInConfiguration.CustomConfiguration))!;
        var passwordHashProp = typeof(Account).GetProperty(nameof(Account.PasswordHash))!;
        Assert.Multiple(() =>
        {
            Assert.That(Attribute.IsDefined(customConfigProp, typeof(SecretAttribute), inherit: true), Is.True);
            Assert.That(Attribute.IsDefined(passwordHashProp, typeof(SecretAttribute), inherit: true), Is.True);
        });

        var config = new BasicModel.GameConfiguration { Id = Guid.NewGuid(), ExperienceRate = 3 };
        var ctx = new Mock<IContext>();
        ctx.Setup(c => c.GetPendingChanges()).Returns([
            new PendingEntityChange(
                nameof(PlugInConfiguration),
                Guid.NewGuid().ToString("D"),
                "Modified",
                [new PendingPropertyChange(nameof(PlugInConfiguration.CustomConfiguration), "{\"SepayApiKey\":\"old-webhook-secret\"}", "{\"SepayApiKey\":\"new-webhook-secret-999\"}", IsSecret: false)]),
        ]);
        ctx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var source = CreateConfigSourceMock(config, ctx.Object);
        var audit = new SealedAuditRepository();

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.AddAdministratorAuthorization();
        RegisterSharedServices(bunit, source.Object, Mock.Of<IPersistenceContextProvider>(), Mock.Of<IToastService>(), new TestModalService(true), audit, AdminRoles.Administrator, season: "s6");

        var editor = bunit.Render<EditConfig>(p => p.Add(e => e.TypeString, typeof(GameConfiguration).FullName!));
        editor.WaitForState(() => editor.FindAll("form").Count == 1);
        await editor.Find("form").SubmitAsync().ConfigureAwait(false);

        var (entries, _) = await audit.ReadAsync(0, 10, default).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(entries, Has.Count.EqualTo(1));
            Assert.That(entries[0].ArgumentsJson, Does.Contain("[redacted]"));
            Assert.That(entries[0].ArgumentsJson, Does.Not.Contain("old-webhook-secret"));
            Assert.That(entries[0].ArgumentsJson, Does.Not.Contain("new-webhook-secret-999"));
            Assert.That(AdminAuditHashChain.Verify(entries).IsValid, Is.True);
        });
    }

    /// <summary>Operator cannot mutate through ItemTable or ItemStorageField on EditAccount even if handlers are invoked directly.</summary>
    [Test]
    public async Task EditAccount_OperatorCannotMutateViaItemTableOrItemStorageFieldDirectlyAsync()
    {
        var itemDef = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Name = "Sword" };
        var existingItem = new BasicModel.Item { Id = Guid.NewGuid(), Definition = itemDef, Level = 1, Durability = 20, ItemSlot = 12 };
        var vault = new BasicModel.ItemStorage { Id = Guid.NewGuid() };
        vault.Items.Add(existingItem);
        var account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "readonly1", Vault = vault };
        var character = new BasicModel.Character { Id = Guid.NewGuid(), Name = "Hero" };
        account.Characters.Add(character);

        var ctx = new Mock<IContext>();
        var accountSource = CreateAccountSourceMock(account, ctx.Object);
        var audit = new SealedAuditRepository();

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        AddOperatorOnlyAuthorization(bunit);
        RegisterSharedServices(bunit, Mock.Of<IDataSource<GameConfiguration>>(), Mock.Of<IPersistenceContextProvider>(), Mock.Of<IToastService>(), new TestModalService(true), audit, AdminRoles.Operator);
        bunit.Services.AddSingleton(accountSource.Object);
        bunit.ComponentFactories.AddStub<AccountVipStatus>();

        var cut = bunit.Render<EditAccount>(p => p
            .Add(e => e.AccountId, account.Id)
            .Add(e => e.TypeString, typeof(Account).FullName!)
            .Add(e => e.Id, account.Id));
        cut.WaitForState(() => cut.FindAll("form").Count == 1);

        var itemTable = cut.FindComponent<ItemTable<Character>>();
        var storageField = cut.FindComponent<ItemStorageField>();
        Assert.Multiple(() =>
        {
            Assert.That(itemTable.Instance.IsReadOnly, Is.True);
            Assert.That(itemTable.Instance.SaveContextAsync, Is.Null);
            Assert.That(storageField.Instance.IsReadOnly, Is.True);
            Assert.Throws<UnauthorizedAccessException>(() => itemTable.Instance.PersistenceContext.CreateNew<Item>());
            Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await itemTable.Instance.PersistenceContext.SaveChangesAsync().ConfigureAwait(false));
            Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await storageField.Instance.PersistenceContext.DeleteAsync(existingItem).ConfigureAwait(false));
        });

        // Simulate raw Blazor SignalR handler invocations bypassing hidden/disabled UI.
        var tableType = itemTable.Instance.GetType();
        await ((Task)tableType.GetMethod("OnCreateClickAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(itemTable.Instance, null)!).ConfigureAwait(false);
        await ((Task)tableType.GetMethod("OnRemoveClickAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(itemTable.Instance, [character])!).ConfigureAwait(false);

        var storageType = storageField.Instance.GetType();
        storageType.GetField("_selectedItem", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(storageField.Instance, existingItem);
        await ((Task)storageType.GetMethod("OnCreateItemClickAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(storageField.Instance, null)!).ConfigureAwait(false);
        await ((Task)storageType.GetMethod("OnDuplicateItemClickAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(storageField.Instance, null)!).ConfigureAwait(false);
        await ((Task)storageType.GetMethod("OnItemDeleteClickAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(storageField.Instance, null)!).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(account.Characters, Has.Count.EqualTo(1));
            Assert.That(vault.Items, Has.Count.EqualTo(1));
            ctx.Verify(c => c.CreateNew<Item>(It.IsAny<object?[]>()), Times.Never);
            ctx.Verify(c => c.CreateNew<Character>(It.IsAny<object?[]>()), Times.Never);
            ctx.Verify(c => c.DeleteAsync(It.IsAny<object>()), Times.Never);
            ctx.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    /// <summary>Administrator ItemTable create and remove actions on EditConfig write hash-chained audit records.</summary>
    [Test]
    public async Task EditConfig_ItemTableCreateAndRemove_WritesHashChainedAuditEntriesAsync()
    {
        var config = new BasicModel.GameConfiguration { Id = Guid.NewGuid() };
        var item = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 15, Name = "Jewel of Chaos" };
        config.Items.Add(item);
        var npc = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 257, Designation = "Elf Soldier" };
        config.Monsters.Add(npc);
        var quest = new BasicModel.QuestDefinition { Id = Guid.NewGuid(), Group = 99, Number = 1, Name = "Audit Quest", QuestGiver = npc };
        npc.Quests.Add(quest);
        var createdRequirement = new BasicModel.QuestItemRequirement { Id = Guid.NewGuid(), Item = item, MinimumNumber = 1 };

        var ctx = new Mock<IContext>();
        ctx.Setup(c => c.IsSupporting(typeof(QuestItemRequirement))).Returns(true);
        ctx.Setup(c => c.CreateNew<QuestItemRequirement>(It.IsAny<object?[]>())).Returns(createdRequirement);
        ctx.Setup(c => c.GetAsync<ItemDefinition>(It.IsAny<CancellationToken>())).ReturnsAsync([item]);
        ctx.Setup(c => c.GetAsync<MonsterDefinition>(It.IsAny<CancellationToken>())).ReturnsAsync([npc]);
        ctx.Setup(c => c.GetAsync<CharacterClass>(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        ctx.Setup(c => c.GetPendingChanges()).Returns([
            new PendingEntityChange(nameof(QuestItemRequirement), createdRequirement.Id.ToString("D"), "Added",
            [new PendingPropertyChange(nameof(QuestItemRequirement.MinimumNumber), null, 1, IsSecret: false)]),
        ]);
        ctx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.IsSupporting(typeof(QuestDefinition))).Returns(true);
        source.Setup(s => s.Get(quest.Id)).Returns(quest);
        source.Setup(s => s.GetAll(typeof(QuestDefinition))).Returns(new[] { quest });
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.As<IDataSource>().Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ctx.Object);

        var audit = new SealedAuditRepository();
        var modal = new FixedCreateModalService<QuestItemRequirement>(createdRequirement);

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.AddAdministratorAuthorization();
        RegisterSharedServices(bunit, source.Object, Mock.Of<IPersistenceContextProvider>(), Mock.Of<IToastService>(), modal, audit, AdminRoles.Administrator, season: "s6");

        var editor = bunit.Render<EditConfig>(p => p
            .Add(e => e.TypeString, typeof(QuestDefinition).FullName!)
            .Add(e => e.Id, quest.Id));
        editor.WaitForState(() => editor.FindAll("form").Count == 1);

        var itemsTable = editor.FindComponent<ItemTable<QuestItemRequirement>>();
        await itemsTable.Find("tfoot button").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);
        itemsTable.WaitForState(() => itemsTable.FindAll("tbody button.btn-danger").Count == 1);

        ctx.Setup(c => c.GetPendingChanges()).Returns([
            new PendingEntityChange(nameof(QuestItemRequirement), createdRequirement.Id.ToString("D"), "Deleted",
            [new PendingPropertyChange(nameof(QuestItemRequirement.MinimumNumber), 1, null, IsSecret: false)]),
        ]);
        await itemsTable.Find("tbody button.btn-danger").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);

        var (entries, _) = await audit.ReadAsync(0, 10, default).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            ctx.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
            Assert.That(entries, Has.Count.EqualTo(2));
            Assert.That(entries.All(e => e.Operation == "raw_editor_save" && e.Outcome == "Succeeded" && e.PrincipalName == "host-admin"), Is.True);
            Assert.That(AdminAuditHashChain.Verify(entries).IsValid, Is.True);
        });
    }

    /// <summary>RawEditorAudit fails closed when AdminOperationExecutor is missing.</summary>
    [Test]
    public void RawEditorAudit_MissingExecutor_ThrowsWithoutSaving()
    {
        var ctx = new Mock<IContext>();
        using var services = new ServiceCollection().BuildServiceProvider();

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await RawEditorAudit.ExecuteSaveAsync(services, ctx.Object, "raw_editor_save", typeof(GameConfiguration), Guid.NewGuid()).ConfigureAwait(false));
        ctx.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>AccountDownloadAuditFilter audits account JSON exports with actor, realm, Account type, and id.</summary>
    [Test]
    public async Task AccountDownloadAuditFilter_WritesHashChainedAuditEntryAsync()
    {
        var accountId = Guid.NewGuid();
        var audit = new SealedAuditRepository();
        var opContext = new Mock<IAdminOperationContext>();
        opContext.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AdminActor("admin-42", "root-admin", "api", [AdminRoles.Administrator]));
        var executor = new AdminOperationExecutor(
            opContext.Object,
            audit,
            new AdminWriteSettings(),
            NullLogger<AdminOperationExecutor>.Instance,
            new AdminAuditSettings());

        var services = new ServiceCollection()
            .AddSingleton(executor)
            .AddSingleton(s => new LoginRenameOperations(executor, s))
            .AddSingleton(new AdminPanelSeason("s9"))
            .BuildServiceProvider();
        await using (services.ConfigureAwait(false))
        {
            var httpContext = new DefaultHttpContext { RequestServices = services };
            var actionContext = new ActionContext(httpContext, new Microsoft.AspNetCore.Routing.RouteData(), new ActionDescriptor());
            var controller = new JsonDownloadController<Account, BasicModel.Account>(Mock.Of<IDataSource<Account>>());
            var executing = new ActionExecutingContext(
                actionContext,
                [],
                new Dictionary<string, object?> { ["objectId"] = accountId },
                controller);
            var filter = new AccountDownloadAuditFilter();

            await filter.OnActionExecutionAsync(
                executing,
                () => Task.FromResult(new ActionExecutedContext(actionContext, [], controller)
                {
                    Result = new FileContentResult([], "application/json"),
                })).ConfigureAwait(false);

            var (entries, _) = await audit.ReadAsync(0, 10, default).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(entries, Has.Count.EqualTo(1));
                Assert.That(entries[0].Operation, Is.EqualTo("account_json_export"));
                Assert.That(entries[0].PrincipalName, Is.EqualTo("root-admin"));
                Assert.That(entries[0].Outcome, Is.EqualTo("Succeeded"));
                Assert.That(entries[0].ChainSequence, Is.EqualTo(1));
                Assert.That(entries[0].EntryHash, Is.Not.Empty);
                Assert.That(entries[0].ArgumentsJson, Does.Contain("\"realm\":\"s9\""));
                Assert.That(entries[0].ArgumentsJson, Does.Contain("\"entityType\":\"Account\""));
                Assert.That(entries[0].ArgumentsJson, Does.Contain(accountId.ToString("D")));
                Assert.That(AdminAuditHashChain.Verify(entries).IsValid, Is.True);
            });
        }
    }

    private static void SetCulture(string code)
    {
        var culture = CultureInfo.GetCultureInfo(code);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    private static void AddOperatorOnlyAuthorization(BunitContext context)
    {
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized("operator");
        authorization.SetRoles(AdminRoles.Viewer, AdminRoles.Operator);
        authorization.SetPolicies(AdminPolicies.Viewer, AdminPolicies.Operator);
        context.Services.AddScoped<AdminPolicyGuard>();
    }

    private static void RegisterSharedServices(
        BunitContext bunit,
        IDataSource<GameConfiguration> configSource,
        IPersistenceContextProvider provider,
        IToastService toast,
        IModalService modal,
        SealedAuditRepository audit,
        string actorRole,
        string? season = null)
    {
        var hostId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var opContext = new Mock<IAdminOperationContext>();
        opContext.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AdminActor(hostId.ToString("D"), "host-admin", "panel", [actorRole]));
        var users = new Mock<IAdminUserRepository>();
        users.Setup(u => u.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new AdminUser { Id = hostId, LoginName = "host-admin", NormalizedLoginName = "HOST-ADMIN", Roles = AdminRoles.Administrator }]);
        var executor = new AdminOperationExecutor(
            opContext.Object,
            audit,
            new AdminWriteSettings(),
            NullLogger<AdminOperationExecutor>.Instance,
            new AdminAuditSettings(),
            users.Object);

        bunit.Services.AddSingleton(configSource);
        bunit.Services.AddSingleton(provider);
        bunit.Services.AddSingleton(toast);
        bunit.Services.AddSingleton(modal);
        bunit.Services.AddSingleton<LoadingOverlayService>();
        bunit.Services.AddSingleton<NavigationHistory>();
        bunit.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        bunit.Services.AddSingleton(Mock.Of<ILookupController>());
        bunit.Services.AddSingleton<IAdminAuditRepository>(audit);
        bunit.Services.AddSingleton(executor);
        bunit.Services.AddSingleton(s => new LoginRenameOperations(executor, s));
        bunit.Services.AddSingleton(NullLogger<EditBase>.Instance);
        bunit.Services.AddSingleton(NullLogger<EditConfigGrid>.Instance);
        if (season is not null)
        {
            bunit.Services.AddSingleton(new AdminPanelSeason(season));
        }
    }

    private static Mock<IDataSource<GameConfiguration>> CreateConfigSourceMock(BasicModel.GameConfiguration config, IContext context)
    {
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.IsSupporting(typeof(GameConfiguration))).Returns(true);
        source.Setup(s => s.GetAll(typeof(GameConfiguration))).Returns(new[] { config });
        source.Setup(s => s.Get(config.Id)).Returns(config);
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.As<IDataSource>().Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(context);
        return source;
    }

    private static Mock<IDataSource<Account>> CreateAccountSourceMock(BasicModel.Account account, IContext context)
    {
        var source = new Mock<IDataSource<Account>>();
        source.Setup(s => s.IsSupporting(typeof(Account))).Returns(true);
        source.Setup(s => s.IsSupporting(typeof(Item))).Returns(true);
        source.Setup(s => s.GetAll(typeof(Account))).Returns(new[] { account });
        source.Setup(s => s.Get(account.Id)).Returns(account);
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(account);
        source.As<IDataSource>().Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(account);
        source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(context);
        return source;
    }

    private sealed class TestableEditAccount : EditAccount
    {
        public ValueTask<bool> InvokeSaveContextForTestAsync(IContext context) => this.SaveContextAsync(context);
    }

    private sealed class FixedCreateModalService<TItem>(TItem createdItem) : IModalService
    {
        public IModalReference Show<TComponent>(string title, ModalParameters? parameters = null, ModalOptions? options = null)
            where TComponent : class, IComponent
            => this.Show(typeof(TComponent), title, parameters, options);

        public IModalReference Show(Type componentType, string title, ModalParameters? parameters = null, ModalOptions? options = null)
            => componentType == typeof(ModalCreateNew<TItem>)
                ? new FixedModalReference(ModalResult.Ok(createdItem!))
                : new FixedModalReference(ModalResult.Ok(true));

        private sealed class FixedModalReference(ModalResult result) : IModalReference
        {
            public Task<ModalResult> Result { get; } = Task.FromResult(result);
        }
    }

    private sealed class SealedAuditRepository : IAdminAuditRepository
    {
        private readonly List<AdminAuditEntry> _entries = [];
        private long _headSequence;
        private string _headHash = string.Empty;

        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default)
        {
            lock (this._entries)
            {
                return ValueTask.FromResult(this._entries.FirstOrDefault(e => e.Id == id));
            }
        }

        public ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default)
        {
            lock (this._entries)
            {
                this._entries.Add(entry);
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask CompleteAsync(Guid id, string outcome, string resultJson, CancellationToken cancellationToken = default)
        {
            lock (this._entries)
            {
                var entry = this._entries.Single(e => e.Id == id);
                entry.Outcome = outcome;
                entry.ResultJson = resultJson;
                entry.CompletedAt = DateTime.UtcNow;
                if (AdminAuditHashChain.NeedsSeal(entry))
                {
                    AdminAuditHashChain.Seal(entry, this._headSequence, this._headHash);
                    this._headSequence = entry.ChainSequence;
                    this._headHash = entry.EntryHash;
                }
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken = default)
        {
            lock (this._entries)
            {
                IReadOnlyList<AdminAuditEntry> items = this._entries.OrderByDescending(e => e.StartedAt).Skip(offset).Take(limit).ToArray();
                return ValueTask.FromResult((items, this._entries.Count));
            }
        }
    }

    /// <summary>Verifies saving an account via EditAccount does not mark a pending restart or show the banner.</summary>
    [Test]
    public async Task SavingAccountViaEditAccountDoesNotShowPendingRestartBannerAsync()
    {
        var account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "player1" };
        var context = new Mock<IContext>();
        context.Setup(c => c.SaveChangesAsync()).ReturnsAsync(true);
        var accountSource = CreateAccountSourceMock(account, context.Object);
        var coordinator = new PendingRestartCoordinator();

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.AddAdministratorAuthorization();
        RegisterSharedServices(bunit, Mock.Of<IDataSource<GameConfiguration>>(), Mock.Of<IPersistenceContextProvider>(), Mock.Of<IToastService>(), new TestModalService(true), new SealedAuditRepository(), AdminRoles.Administrator);
        bunit.Services.AddSingleton<IPendingRestartCoordinator>(coordinator);
        bunit.Services.AddSingleton(accountSource.Object);
        bunit.ComponentFactories.AddStub<AccountVipStatus>();

        var banner = bunit.Render<PendingRestartBanner>();
        var cut = bunit.Render<EditAccount>(p => p
            .Add(e => e.AccountId, account.Id)
            .Add(e => e.TypeString, typeof(Account).FullName!)
            .Add(e => e.Id, account.Id));
        cut.WaitForState(() => cut.FindAll("form").Count == 1, TimeSpan.FromSeconds(5));

        await cut.Find("form").SubmitAsync();
        Assert.That(coordinator.GetPendingDomains("default"), Is.Empty);
        Assert.That(banner.FindAll("#pending-restart-banner"), Is.Empty);
    }
}
