// <copyright file="ShopEditorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Services;
using HNMO.Web.Shared.Components.ItemPicker;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>Exercises the real virtualized catalogue, graphical draft, grid and audited save without timing sleeps.</summary>
[TestFixture]
[NonParallelizable]
public sealed class ShopEditorTests
{
    private BunitContext _ui = null!;
    private IContext _context = null!;
    private InMemoryPersistenceContextProvider _provider = null!;
    private Mock<IDataSource<GameConfiguration>> _source = null!;
    private GameConfiguration _configuration = null!;
    private MonsterDefinition _merchant = null!;
    private MonsterDefinition _other = null!;
    private List<ItemDefinition> _definitions = null!;
    private List<CharacterClass> _classes = null!;
    private ShopEditorOperations _operations = null!;
    private ShopPresetOperations _presets = null!;
    private string _undoFile = null!;
    private CultureInfo _culture = null!;
    private CultureInfo _uiCulture = null!;

    /// <summary>Creates isolated catalogue/shop data and a real audited operation executor.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._culture = CultureInfo.CurrentCulture;
        this._uiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._provider = new InMemoryPersistenceContextProvider();
        this._context = this._provider.CreateNewContext();
        this._configuration = this._context.CreateNew<GameConfiguration>();
        var knight = this._context.CreateNew<CharacterClass>();
        knight.Number = 4;
        knight.Name = "Knight";
        var elf = this._context.CreateNew<CharacterClass>();
        elf.Number = 8;
        elf.Name = "Elf";
        this._classes = [knight, elf];
        var sword = this.Definition(0, 1, "Bronze Sword", 2, 2, 40, "Kiếm đồng");
        sword.QualifiedCharacters.Add(knight);
        var blade = this.Definition(0, 2, "Short Sword", 1, 3, 10, "Kiếm ngắn");
        blade.QualifiedCharacters.Add(knight);
        var bow = this.Definition(4, 0, "Bow", 2, 3, 30, "Cung");
        bow.QualifiedCharacters.Add(elf);
        this._definitions = [sword, blade, bow, this.Definition(6, 0, "Shield", 2, 3, 0, "Khiên"), this.Definition(14, 0, "Healing Potion", 1, 1, 0, "Bình máu")];
        this._merchant = this.Merchant("Hannah");
        this._other = this.Merchant("Zora");
        var map = this._context.CreateNew<GameMapDefinition>();
        map.Number = 0;
        map.Name = "Town";
        var spawn = this._context.CreateNew<MonsterSpawnArea>();
        spawn.MonsterDefinition = this._merchant;
        spawn.GameMap = map;
        spawn.X1 = 12;
        spawn.X2 = 12;
        spawn.Y1 = 34;
        spawn.Y2 = 34;
        await this._context.SaveChangesAsync().ConfigureAwait(false);
        this._source = new Mock<IDataSource<GameConfiguration>>();
        this._source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._configuration);
        this._source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(this._context);
        this._source.Setup(s => s.GetAll<ItemDefinition>()).Returns(this._definitions);
        this._source.Setup(s => s.GetAll<MonsterDefinition>()).Returns([this._merchant, this._other]);
        this._source.Setup(s => s.GetAll<CharacterClass>()).Returns(this._classes);
        this._source.Setup(s => s.GetAll<MonsterSpawnArea>()).Returns([spawn]);
        this._operations = new ShopEditorOperations(this._source.Object, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), NullLogger<ShopEditorOperations>.Instance);
        this._undoFile = Path.Combine(Path.GetTempPath(), $"shop-preset-undo-{Guid.NewGuid():N}.json");
        this._presets = new ShopPresetOperations(this._source.Object, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new ShopPresetUndoFile(this._undoFile), NullLogger<ShopPresetOperations>.Instance);
        this._ui = new BunitContext();
        this._ui.JSInterop.Mode = JSRuntimeMode.Loose;
        this._ui.JSInterop.Setup<bool>("window.confirm", _ => true).SetResult(true);
        this._ui.Services.AddSingleton(this._source.Object);
        this._ui.Services.AddSingleton<IPersistenceContextProvider>(this._provider);
        this._ui.Services.AddSingleton(this._operations);
        this._ui.Services.AddSingleton(this._presets);
        this._ui.Services.AddSingleton<ILogger<ShopPresetPanel>>(NullLogger<ShopPresetPanel>.Instance);
        this._ui.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        this._ui.Services.AddSingleton(Mock.Of<ILookupController>());
        this._ui.Services.AddSingleton<ILogger<MerchantShops>>(NullLogger<MerchantShops>.Instance);
        this._ui.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Disposes only this fixture's resources and restores both cultures.</summary>
    [TearDown]
    public void TearDown()
    {
        this._ui.Dispose();
        this._context.Dispose();
        File.Delete(this._undoFile);
        CultureInfo.CurrentCulture = this._culture;
        CultureInfo.CurrentUICulture = this._uiCulture;
    }

    /// <summary>Search and every filter operate through actual change/input events.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CatalogueSearchFiltersAndSortAsync()
    {
        var cut = this._ui.Render<ItemPicker>(p => p.Add(c => c.Definitions, this._definitions).Add(c => c.Classes, this._classes).Add(c => c.Stocked, new HashSet<(byte, short)> { (0, 1) }));
        await cut.Find(".picker-search").InputAsync(new ChangeEventArgs { Value = "kiếm" });
        cut.WaitForAssertion(() => Assert.That(cut.Instance.Matches.Count, Is.EqualTo(2)));
        await cut.Find(".picker-search").InputAsync(new ChangeEventArgs { Value = "0:1" });
        cut.WaitForAssertion(() => Assert.That(cut.Instance.Matches.Single(), Is.SameAs(this._definitions[0])));
        await cut.Find(".picker-search").InputAsync(new ChangeEventArgs { Value = "" });
        await cut.Find(".picker-category").ChangeAsync(new ChangeEventArgs { Value = "4" });
        cut.WaitForAssertion(() => Assert.That(cut.Instance.Matches.Single().Name.ValueInNeutralLanguage, Is.EqualTo("Bow")));
        await cut.Find(".picker-category").ChangeAsync(new ChangeEventArgs { Value = "-1" });
        await cut.Find(".picker-class").ChangeAsync(new ChangeEventArgs { Value = "4" });
        cut.WaitForAssertion(() => Assert.That(cut.Instance.Matches, Does.Not.Contain(this._definitions[2])));
        await cut.Find(".picker-min").ChangeAsync(new ChangeEventArgs { Value = "20" });
        cut.WaitForAssertion(() => Assert.That(cut.Instance.Matches.Single(), Is.SameAs(this._definitions[0])));
        await cut.Find(".picker-max").ChangeAsync(new ChangeEventArgs { Value = "35" });
        cut.WaitForAssertion(() => Assert.That(cut.Instance.Matches, Is.Empty));
        await cut.Find(".picker-min").ChangeAsync(new ChangeEventArgs { Value = "0" });
        await cut.Find(".picker-max").ChangeAsync(new ChangeEventArgs { Value = "1000" });
        await cut.Find(".picker-missing").ChangeAsync(new ChangeEventArgs { Value = true });
        cut.WaitForAssertion(() => Assert.That(cut.Instance.Matches, Does.Not.Contain(this._definitions[0])));
        await cut.Find(".picker-sort").ChangeAsync(new ChangeEventArgs { Value = "group" });
        cut.WaitForAssertion(() => Assert.That(cut.Instance.Matches.First(), Is.SameAs(this._definitions[1])));
        await cut.Find(".picker-sort").ChangeAsync(new ChangeEventArgs { Value = "level" });
        cut.WaitForAssertion(() => Assert.That(ItemCatalogueFilter.RequiredLevel(cut.Instance.Matches.First()), Is.Zero));
    }

    /// <summary>A switched off item isn't offered; only its exact group:number finds it.</summary>
    [Test]
    public void SwitchedOffItemIsNotOffered()
    {
        var hidden = this._definitions[0];
        hidden.IsActive = false;
        var stocked = new HashSet<(byte Group, short Number)>();

        Assert.That(new ItemCatalogueFilter().Apply(this._definitions, stocked), Has.No.Member(hidden));
        Assert.That(new ItemCatalogueFilter { Search = hidden.Name.ValueInNeutralLanguage! }.Apply(this._definitions, stocked), Has.No.Member(hidden));
        Assert.That(new ItemCatalogueFilter { Search = $"{hidden.Group}:{hidden.Number}" }.Apply(this._definitions, stocked), Is.EqualTo(new[] { hidden }));
    }

    /// <summary>A catalogue click uses the first fitting rectangle and never changes the source before save.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClickAddsAtFirstFreeSpaceAsync()
    {
        this.Stock(this._merchant, this._definitions[4], 0);
        var draft = new ShopDraft(this._merchant.MerchantStore!);
        var cut = this.Workspace(draft);
        await AddAsync(cut, "0:1").ConfigureAwait(false);
        cut.WaitForAssertion(() => Assert.That(draft.Items.Single(i => i.Definition == this._definitions[0]).ItemSlot, Is.EqualTo(1)));
        Assert.That(draft.IsValid(), Is.True);
        Assert.That(this._merchant.MerchantStore!.Items.Count, Is.EqualTo(1));
        Assert.That(cut.Find(".shop-price").TextContent, Does.Contain("Base purchase price:"));
    }

    /// <summary>A rejected addition explains the failure and neither leaks an item nor adds an undo step.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FullShopShowsDoesNotFitAsync()
    {
        for (byte slot = 0; slot < 120; slot++)
        {
            this.Stock(this._merchant, this._definitions[4], slot);
        }

        var draft = new ShopDraft(this._merchant.MerchantStore!);
        var cut = this.Workspace(draft);
        await AddAsync(cut, "0:1").ConfigureAwait(false);
        cut.WaitForAssertion(() => Assert.That(cut.Find(".shop-feedback").TextContent, Does.Contain("does not fit")));
        Assert.That(draft.Items.Count(), Is.EqualTo(120));
        Assert.That(draft.CanUndo, Is.False);
    }

    /// <summary>Largest-first packing is bounded and overlap-free; it is undoable as one action.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArrangeUndoAndRedoAsync()
    {
        this.Stock(this._merchant, this._definitions[3], 82);
        this.Stock(this._merchant, this._definitions[4], 7);
        var draft = new ShopDraft(this._merchant.MerchantStore!);
        var cut = this.Workspace(draft);
        await cut.Find(".shop-arrange").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.That(draft.Items.Single(i => i.Definition == this._definitions[3]).ItemSlot, Is.Zero));
        Assert.That(draft.IsValid(), Is.True);
        await cut.Find(".shop-undo").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.That(draft.Items.Single(i => i.Definition == this._definitions[3]).ItemSlot, Is.EqualTo(82)));
        await cut.Find(".shop-redo").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.That(draft.IsValid() && draft.Items.Single(i => i.Definition == this._definitions[3]).ItemSlot == 0, Is.True));
    }

    /// <summary>Whole-category preview tells how many fit and bulk insertion is one undo step.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WholeCategoryAndMultiSelectionAsync()
    {
        var draft = new ShopDraft(this._merchant.MerchantStore!);
        var cut = this.Workspace(draft);
        await cut.Find(".picker-category").ChangeAsync(new ChangeEventArgs { Value = "0" });
        await cut.Find(".shop-add-category").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.That(draft.Items.Count(), Is.EqualTo(2)));
        Assert.That(this._ui.JSInterop.Invocations.Last(i => i.Identifier == "window.confirm").Arguments[0]?.ToString(), Does.Contain("2 fit"));
        Assert.That(draft.IsValid(), Is.True);
        await cut.Find(".shop-undo").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.That(draft.Items, Is.Empty));
        await cut.Find(".picker-entry[data-item='0:1'] input").ChangeAsync(new ChangeEventArgs { Value = true });
        await cut.Find(".picker-entry[data-item='0:2'] input").ChangeAsync(new ChangeEventArgs { Value = true });
        await cut.Find(".shop-add-selected").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.That(draft.Items.Count(), Is.EqualTo(2)));
    }

    /// <summary>The list shows actual NPC spawn data, save shows counts and commits only the confirmed draft.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ListSaveSummaryAndDiscardAsync()
    {
        var cut = this._ui.Render<MerchantShops>();
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Town (0) · 12,34")));
        await cut.Find(".shop-open").ClickAsync(new MouseEventArgs());
        await AddAsync(cut, "0:1").ConfigureAwait(false);
        cut.WaitForAssertion(() => Assert.That(cut.Find(".shop-summary").TextContent, Does.Contain("Added 1")));
        Assert.That(this._merchant.MerchantStore!.Items, Is.Empty);
        await cut.Find(".shop-save").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.That(this._merchant.MerchantStore.Items.Count, Is.EqualTo(1)));
        cut.WaitForAssertion(() => Assert.That(cut.Find(".shop-notice").TextContent, Does.Contain("Shop saved. Added 1")));
        Assert.That(this._ui.JSInterop.Invocations.Last(i => i.Identifier == "window.confirm").Arguments[0]?.ToString(), Does.Contain("Save this shop? Added 1"));
        await AddAsync(cut, "0:2").ConfigureAwait(false);
        await cut.Find(".shop-discard").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.That(cut.Find(".shop-summary").TextContent, Does.Contain("Added 0")));
        Assert.That(this._merchant.MerchantStore.Items.Count, Is.EqualTo(1));
    }

    /// <summary>A failed reload keeps its localized error visible instead of silently hiding it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReloadFailureRemainsVisibleAsync()
    {
        var cut = this._ui.Render<MerchantShops>();
        cut.WaitForState(() => cut.FindAll(".shop-open").Count == 2);
        await cut.Find(".shop-open").ClickAsync(new MouseEventArgs());
        this._source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("Unavailable fixture source."));
        await cut.Find(".shop-reload").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.That(cut.Find(".shop-error").TextContent, Is.EqualTo(HNMO.Web.AdminPanel.Properties.Resources.ShopEditorLoadingFailed)));
    }

    /// <summary>Copying opens an independent destination draft, never overwrites the source and stays undoable.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CopyShopCreatesIndependentDraftAsync()
    {
        this.Stock(this._merchant, this._definitions[0], 0);
        var cut = this._ui.Render<MerchantShops>();
        cut.WaitForState(() => cut.FindAll(".shop-copy-start").Count == 2);
        await cut.Find(".shop-copy-start").ClickAsync(new MouseEventArgs());
        await cut.Find("#shop-copy-target").ChangeAsync(new ChangeEventArgs { Value = this._other.GetId().ToString() });
        await cut.Find(".shop-copy button").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.That(cut.Find(".shop-summary").TextContent, Does.Contain("Added 1")));
        Assert.That(this._other.MerchantStore!.Items, Is.Empty);
        await cut.Find(".shop-undo").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.That(cut.Find(".shop-summary").TextContent, Does.Contain("Added 0")));
        Assert.That(this._merchant.MerchantStore!.Items.Count, Is.EqualTo(1));
    }

    /// <summary>
    /// Duplicate (from the old table view, merged here in i045) adds a copy of the selected item, with its options, in the
    /// next free place, as one undo step; the source shop stays untouched until save.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DuplicateCopiesTheSelectedItemAsync()
    {
        var draft = new ShopDraft(this._merchant.MerchantStore!);
        var cut = this.Workspace(draft);
        await AddAsync(cut, "0:1").ConfigureAwait(false);
        cut.WaitForState(() => cut.FindAll(".shop-duplicate").Count == 1);
        Assert.That(cut.Find(".shop-duplicate").TextContent, Is.EqualTo("Duplicate selected item"));
        var original = draft.Items.Single();
        original.Level = 7;

        await cut.Find(".shop-duplicate").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.That(draft.Items.Count(), Is.EqualTo(2)));
        var copy = draft.Items.Single(i => !ReferenceEquals(i, original));
        Assert.That(copy.Definition, Is.SameAs(original.Definition));
        Assert.That(copy.Level, Is.EqualTo(7));
        Assert.That(copy.ItemSlot, Is.Not.EqualTo(original.ItemSlot));
        Assert.That(draft.IsValid(), Is.True);
        Assert.That(this._merchant.MerchantStore!.Items, Is.Empty);
        await cut.Find(".shop-undo").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(() => Assert.That(draft.Items.Count(), Is.EqualTo(1)));
    }

    /// <summary>The old table view's address (/merchants/legacy) opens this editor (i045).</summary>
    [Test]
    public void OldTableViewAddressOpensTheEditor()
    {
        var navigation = this._ui.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("merchants/legacy");
        this._ui.Render<MerchantShops>();
        Assert.That(navigation.ToBaseRelativePath(navigation.Uri), Is.EqualTo("merchants"));
    }

    /// <summary>Concurrent source changes and invalid layouts cannot be saved over another administrator's work.</summary>
    [Test]
    public void SaveRejectsConflictAndOverlap()
    {
        var draft = new ShopDraft(this._merchant.MerchantStore!);
        this.Stock(this._merchant, this._definitions[4], 0);
        var conflict = Assert.ThrowsAsync<AdminOperationException>(async () => await this._operations.SaveAsync(this._merchant.GetId(), draft).ConfigureAwait(false));
        Assert.That(conflict!.Kind, Is.EqualTo(AdminOperationErrorKind.Conflict));
        draft = new ShopDraft(this._merchant.MerchantStore!);
        draft.Storage.Items.Add(new ShopItemDraft { Definition = this._definitions[0], ItemSlot = 0 });
        draft.Record();
        var invalid = Assert.ThrowsAsync<AdminOperationException>(async () => await this._operations.SaveAsync(this._merchant.GetId(), draft).ConfigureAwait(false));
        Assert.That(invalid!.Kind, Is.EqualTo(AdminOperationErrorKind.InvalidInput));
    }

    /// <summary>Fresh definition dimensions are validated after references are resolved into the save context.</summary>
    [Test]
    public void SaveRechecksChangedDefinitionDimensions()
    {
        this.Stock(this._merchant, this._definitions[0], 0);
        var draft = new ShopDraft(this._merchant.MerchantStore!);
        draft.Items.Single().Definition = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Id = this._definitions[0].GetId(), Group = 0, Number = 1, Width = 2, Height = 2, MaximumItemLevel = 15,
        };
        this._definitions[0].Width = 8;
        draft.Storage.Items.Add(new ShopItemDraft { Definition = this._definitions[4], ItemSlot = 2 });
        draft.Record();
        Assert.That(draft.IsValid(), Is.True);
        var error = Assert.ThrowsAsync<AdminOperationException>(async () => await this._operations.SaveAsync(this._merchant.GetId(), draft).ConfigureAwait(false));
        Assert.That(error!.Kind, Is.EqualTo(AdminOperationErrorKind.Conflict));
        Assert.That(this._merchant.MerchantStore!.Items.Count, Is.EqualTo(1));
    }

    /// <summary>The help is the page's one collapsible section (i051), in English and Vietnamese.</summary>
    /// <param name="language">The interface language.</param>
    /// <param name="label">The expected help label.</param>
    [TestCase("en", "Help")]
    [TestCase("vi", "Trợ giúp")]
    public void HelpIsLocalized(string language, string label)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var cut = this._ui.Render<MerchantShops>();
        cut.WaitForState(() => cut.FindAll("details.page-help").Count == 1);
        Assert.That(cut.FindAll(".shop-help"), Is.Empty);
        Assert.That(cut.Find("details.page-help .page-help__label").TextContent, Is.EqualTo(label));
        Assert.That(cut.Find("details.page-help .page-help__body").TextContent.Length, Is.GreaterThan(100));
    }

    private IRenderedComponent<ShopWorkspace> Workspace(ShopDraft draft) => this._ui.Render<ShopWorkspace>(p => p.Add(c => c.Draft, draft).Add(c => c.Definitions, this._definitions).Add(c => c.Classes, this._classes).Add(c => c.LookupContext, this._context));

    private static async Task AddAsync<TComponent>(IRenderedComponent<TComponent> cut, string key)
        where TComponent : IComponent
    {
        cut.WaitForState(() => cut.FindAll($".picker-entry[data-item='{key}'] .picker-add").Count == 1);
        await cut.Find($".picker-entry[data-item='{key}'] .picker-add").ClickAsync(new MouseEventArgs());
    }

    private ItemDefinition Definition(byte group, short number, string name, byte width, byte height, int required, string vietnamese)
    {
        var definition = this._context.CreateNew<ItemDefinition>();
        definition.Group = group;
        definition.Number = number;
        definition.Width = width;
        definition.Height = height;
        definition.MaximumItemLevel = 15;
        definition.Name = new LocalizedString(name).WithTranslation(CultureInfo.GetCultureInfo("vi"), vietnamese);
        var requirement = this._context.CreateNew<AttributeRequirement>();
        requirement.Attribute = Stats.Level;
        requirement.MinimumValue = required;
        definition.Requirements.Add(requirement);
        this._configuration.Items.Add(definition);
        return definition;
    }

    private MonsterDefinition Merchant(string name)
    {
        var merchant = this._context.CreateNew<MonsterDefinition>();
        merchant.Designation = name;
        merchant.ObjectKind = NpcObjectKind.PassiveNpc;
        merchant.MerchantStore = this._context.CreateNew<ItemStorage>();
        this._configuration.Monsters.Add(merchant);
        return merchant;
    }

    private void Stock(MonsterDefinition merchant, ItemDefinition definition, byte slot)
    {
        var item = this._context.CreateNew<Item>();
        item.Definition = definition;
        item.ItemSlot = slot;
        merchant.MerchantStore!.Items.Add(item);
    }

    /// <summary>A preset in the shop editor changes the draft only, and one undo takes it back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PresetOfOneShopChangesTheDraftAndCanBeUndoneAsync()
    {
        this.MakeWearable();
        this.Stock(this._merchant, this._definitions[0], 0);
        this.Stock(this._merchant, this._definitions[4], 4);
        var draft = new ShopDraft(this._merchant.MerchantStore!);
        var cut = this._ui.Render<ShopWorkspace>(p => p.Add(c => c.Draft, draft).Add(c => c.Definitions, this._definitions).Add(c => c.Classes, this._classes).Add(c => c.LookupContext, this._context));
        await cut.Find(".shop-preset[data-preset='Fun']").ClickAsync(new MouseEventArgs());
        Assert.That(draft.Items.Select(i => (int)i.Level), Is.EquivalentTo(new[] { 9, 0 }), "the potion has no level");
        Assert.That(draft.Summary.Updated, Is.EqualTo(1));
        Assert.That(this._merchant.MerchantStore!.Items.All(i => i.Level == 0), Is.True, "nothing is saved yet");
        await cut.Find(".shop-undo").ClickAsync(new MouseEventArgs());
        Assert.That(draft.Summary.HasChanges, Is.False);
    }

    /// <summary>The page shows what changes in all shops, saves it after the button, and puts the old levels back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PresetOfAllShopsIsShownSavedAndTakenBackAsync()
    {
        this.MakeWearable();
        this.Stock(this._merchant, this._definitions[0], 0);
        this.Stock(this._other, this._definitions[2], 0);
        this._other.MerchantStore!.Items.Single().Level = 2;
        await this._context.SaveChangesAsync().ConfigureAwait(true);
        var cut = this._ui.Render<MerchantShops>();
        await cut.Find(".shop-preset-panel .shop-preset[data-preset='Balanced']").ClickAsync(new MouseEventArgs());
        Assert.That(cut.Find(".shop-preset-preview").TextContent, Does.Contain("Hannah: 1").And.Contain("Zora: 1"));
        Assert.That(this.Levels(), Is.EqualTo(new[] { 0, 2 }), "looking changes nothing");
        await cut.Find(".shop-preset-apply").ClickAsync(new MouseEventArgs());
        Assert.That(this.Levels(), Is.EqualTo(new[] { 7, 7 }));
        Assert.That(cut.Find(".shop-preset-notice").TextContent, Does.Contain("2"));

        await cut.Find(".shop-preset-undo").ClickAsync(new MouseEventArgs());
        await cut.Find(".shop-preset-apply").ClickAsync(new MouseEventArgs());
        Assert.That(this.Levels(), Is.EqualTo(new[] { 0, 2 }));
    }

    /// <summary>
    /// After several presets the levels from before the first one come back, also with a new program; an item changed by
    /// hand in between keeps its level.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OldLevelsComeBackAfterSeveralPresetsAsync()
    {
        this.MakeWearable();
        this.Stock(this._merchant, this._definitions[0], 0);
        this.Stock(this._other, this._definitions[2], 0);
        this._other.MerchantStore!.Items.Single().Level = 2;
        await this._context.SaveChangesAsync().ConfigureAwait(true);
        foreach (var preset in new[] { ShopPreset.Fun, ShopPreset.Original, ShopPreset.Balanced })
        {
            await this._presets.ApplyAsync(await this._presets.PreviewAsync(preset).ConfigureAwait(true)).ConfigureAwait(true);
        }

        this._merchant.MerchantStore!.Items.Single().Level = 5;
        await this._context.SaveChangesAsync().ConfigureAwait(true);
        var afterRestart = new ShopPresetOperations(this._source.Object, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new ShopPresetUndoFile(this._undoFile), NullLogger<ShopPresetOperations>.Instance);
        await afterRestart.ApplyAsync(await afterRestart.PreviewAsync(null).ConfigureAwait(true)).ConfigureAwait(true);
        Assert.That(this.Levels(), Is.EqualTo(new[] { 5, 2 }));
        Assert.That((await afterRestart.PreviewAsync(null).ConfigureAwait(true)).Levels, Is.Empty);
    }

    /// <summary>A preview of shops which changed since is refused, and nothing is saved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OldPreviewIsRefusedAsync()
    {
        this.MakeWearable();
        this.Stock(this._merchant, this._definitions[0], 0);
        await this._context.SaveChangesAsync().ConfigureAwait(true);
        var preview = await this._presets.PreviewAsync(ShopPreset.Fun).ConfigureAwait(true);
        this._merchant.MerchantStore!.Items.Single().Level = 1;
        await this._context.SaveChangesAsync().ConfigureAwait(true);
        var refused = Assert.ThrowsAsync<AdminOperationException>(async () => await this._presets.ApplyAsync(preview).ConfigureAwait(false));
        Assert.That(refused!.Kind, Is.EqualTo(AdminOperationErrorKind.Conflict));
        Assert.That(this.Levels(), Is.EqualTo(new[] { 1 }));
        Assert.That(File.Exists(this._undoFile), Is.False);
    }

    private int[] Levels() => new[] { this._merchant, this._other }.SelectMany(m => m.MerchantStore!.Items).Select(i => (int)i.Level).ToArray();

    private void MakeWearable()
    {
        foreach (var definition in this._definitions.Where(d => d.Group <= 11))
        {
            definition.ItemSlot = this._context.CreateNew<ItemSlotType>();
        }
    }

    /// <summary>Warns without blocking when an item's price exceeds the maximum Zen a player can carry.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WarnsWhenItemPriceExceedsMaximumInventoryZenAsync()
    {
        this._configuration.MaximumInventoryMoney = 1000;
        var expensive = this.Definition(14, 99, "Expensive Orb", 1, 1, 0, "Ngọc đắt");
        var priceDef = this._context.CreateNew<ItemPriceDefinition>();
        priceDef.BasePriceFormula = "5000";
        expensive.PriceDefinition = priceDef;
        this._definitions.Add(expensive);

        var cut = this._ui.Render<MerchantShops>();
        cut.WaitForState(() => cut.FindAll(".shop-open").Count == 2);
        await cut.Find(".shop-open").ClickAsync(new MouseEventArgs());
        await AddAsync(cut, "14:99").ConfigureAwait(false);

        cut.WaitForState(() => cut.FindAll(".shop-price-warning").Count == 1);
        Assert.That(cut.Find(".shop-price-warning").TextContent, Does.Contain("exceeds the maximum Zen"));
        Assert.That(cut.Find("button.shop-save").HasAttribute("disabled"), Is.False);
    }

    /// <summary>Warns without blocking when an item's buying price is less than what the merchant pays back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WarnsWhenItemPriceIsLessThanMerchantPaybackAsync()
    {
        var underpriced = this.Definition(14, 98, "Underpriced Orb", 1, 1, 0, "Ngọc rẻ");
        var priceDef = this._context.CreateNew<ItemPriceDefinition>();
        priceDef.BasePriceFormula = "-10";
        underpriced.PriceDefinition = priceDef;
        this._definitions.Add(underpriced);

        var cut = this._ui.Render<MerchantShops>();
        cut.WaitForState(() => cut.FindAll(".shop-open").Count == 2);
        await cut.Find(".shop-open").ClickAsync(new MouseEventArgs());
        await AddAsync(cut, "14:98").ConfigureAwait(false);

        cut.WaitForState(() => cut.FindAll(".shop-price-warning").Count == 1);
        Assert.That(cut.Find(".shop-price-warning").TextContent, Does.Contain("less than what the merchant pays back"));
        Assert.That(cut.Find("button.shop-save").HasAttribute("disabled"), Is.False);
    }
}
