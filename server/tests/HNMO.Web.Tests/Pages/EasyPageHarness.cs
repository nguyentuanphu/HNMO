// <copyright file="EasyPageHarness.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.EasyForm;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Renders the admin page of one plug-in with stored settings, and gives back what the page saves.
/// </summary>
/// <typeparam name="TPoint">A plug-in point of the plug-in.</typeparam>
/// <typeparam name="TPlugIn">The plug-in.</typeparam>
/// <typeparam name="TConfiguration">Its settings.</typeparam>
internal sealed class EasyPageHarness<TPoint, TPlugIn, TConfiguration> : IDisposable
    where TPoint : class
    where TPlugIn : class, TPoint
    where TConfiguration : class
{
    private readonly CultureInfo _previousUiCulture = CultureInfo.CurrentUICulture;
    private readonly string _before;
    private readonly IDataSource<GameConfiguration> _source;

    /// <summary>
    /// Initializes a new instance of the <see cref="EasyPageHarness{TPoint, TPlugIn, TConfiguration}"/> class.
    /// </summary>
    /// <param name="configuration">The stored settings; built with the path of a file which is deleted at the end.</param>
    /// <param name="language">The language of the page.</param>
    public EasyPageHarness(Func<string, TConfiguration> configuration, string language = "en")
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);

        // The server registers it at its start: without it, texts in two languages are lost.
        if (!JsonConverterRegistry.Converters.Any(converter => converter is LocalizedStringJsonConverter))
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        this.File = Path.Combine(Path.GetTempPath(), $"hnmo-easy-page-{Guid.NewGuid():N}.json");
        using var setup = this.Persistence.CreateNewContext();
        this.Game = setup.CreateNew<GameConfiguration>();
        this.AddItem(setup, 14, 13, "Jewel of Bless");
        this.AddItem(setup, 14, 14, "Jewel of Soul");
        this.AddItem(setup, 0, 0, "Kris");
        this.PlugIn = setup.CreateNew<PlugInConfiguration>();
        this.PlugIn.TypeId = typeof(TPlugIn).GUID;
        this.PlugIn.IsActive = true;
        this.PlugIn.SetConfiguration(configuration(this.File), null);
        this._before = this.PlugIn.CustomConfiguration!;
        this.Game.PlugInConfigurations.Add(this.PlugIn);
        _ = setup.SaveChangesAsync().AsTask().GetAwaiter().GetResult();

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this.Game);
        this._source = source.Object;
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<TPoint, TPlugIn>();
        this.Context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.Context.Services.AddSingleton<IPersistenceContextProvider>(this.Persistence);
        this.Context.Services.AddSingleton(source.Object);
        this.Context.Services.AddSingleton(AdminOperationTestServices.CreateExecutor());
        this.Context.Services.AddSingleton(new PluginWriteOperations(this.Persistence, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false }, this.History));
        this.Context.Services.AddSingleton(this.History);
        this.Context.Services.AddSingleton(manager);
        this.Context.Services.AddSingleton(this.Toasts.Object);
        this.Context.Services.AddSingleton<IList<IManageableServer>>(new List<IManageableServer>());
        this.Context.Services.AddLogging();
        this.Context.Services.AddSingleton(Mock.Of<IServerProvider>());
        this.Context.Services.AddSingleton(Mock.Of<ILoginServer>());
        this.Context.AddAdministratorAuthorization();
        this.Context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Gets the test context.</summary>
    public BunitContext Context { get; } = new();

    /// <summary>Gets the database.</summary>
    public InMemoryPersistenceContextProvider Persistence { get; } = new();

    /// <summary>Gets the source of the game configuration.</summary>
    public IDataSource<GameConfiguration> Source => this._source;

    /// <summary>Gets the last saves of the pages.</summary>
    public PanelSaveHistory History { get; } = new();

    /// <summary>Gets the game configuration with two jewels and a sword.</summary>
    public GameConfiguration Game { get; }

    /// <summary>Gets the stored plug-in.</summary>
    public PlugInConfiguration PlugIn { get; }

    /// <summary>Gets the messages.</summary>
    public Mock<IToastService> Toasts { get; } = new();

    /// <summary>Gets the path of the file for the settings.</summary>
    public string File { get; }

    /// <summary>Gets the stored settings, read like the pages read them (lists are stored with references).</summary>
    public TConfiguration Saved => this.Read(this.PlugIn.CustomConfiguration!);

    /// <summary>Renders the page and waits for an element.</summary>
    /// <typeparam name="TPage">The page.</typeparam>
    /// <param name="selector">What appears when it is loaded.</param>
    /// <returns>The page.</returns>
    public IRenderedComponent<TPage> Render<TPage>(string selector)
        where TPage : class, IComponent
    {
        var cut = this.Context.Render<TPage>();
        cut.WaitForState(() => cut.FindAll(selector).Count > 0, TimeSpan.FromSeconds(10));
        return cut;
    }

    /// <summary>Chooses something by its name in the picture chooser with the id.</summary>
    /// <typeparam name="TPage">The page.</typeparam>
    /// <param name="cut">The page.</param>
    /// <param name="id">The id.</param>
    /// <param name="name">The name.</param>
    public void Choose<TPage>(IRenderedComponent<TPage> cut, string id, string name)
        where TPage : class, IComponent
    {
        var field = cut.FindComponents<LookupNumberField>().Single(f => f.Instance.Id == id);
        field.Find("button").Click();
        field.Find(".lookup-number__search").Input(name);
        field.FindAll(".lookup-number__choice").First(choice => choice.TextContent.Contains(name, StringComparison.Ordinal)).Click();
    }

    /// <summary>Types the two numbers of a place in the map's window of the field with the id, and closes it.</summary>
    /// <typeparam name="TPage">The page.</typeparam>
    /// <param name="cut">The page.</param>
    /// <param name="id">The id.</param>
    /// <param name="x">The first number.</param>
    /// <param name="y">The second number.</param>
    public void ChoosePlace<TPage>(IRenderedComponent<TPage> cut, string id, byte x, byte y)
        where TPage : class, IComponent
    {
        var field = cut.FindComponents<MapPlaceField>().Single(f => f.Instance.Id == id);
        field.Find("button").Click();
        field.Find($"#{id}-x").Change(x.ToString(CultureInfo.InvariantCulture));
        field.Find($"#{id}-y").Change(y.ToString(CultureInfo.InvariantCulture));
        field.Find(".map-place__take").Click();
        Assert.That(field.FindAll(".map-place__dialog"), Is.Empty, "the place was refused");
    }

    /// <summary>Saves, and checks that only the given change was made: everything else is as before.</summary>
    /// <typeparam name="TPage">The page.</typeparam>
    /// <param name="cut">The page.</param>
    /// <param name="saveButton">The selector of the save button.</param>
    /// <param name="change">The same change, made on the settings.</param>
    public void SaveAndCompare<TPage>(IRenderedComponent<TPage> cut, string saveButton, Action<TConfiguration> change)
        where TPage : class, IComponent
    {
        this.Save(cut, saveButton);
        var expected = this.Read(this._before);
        change(expected);
        Assert.That(JsonSerializer.Serialize(this.Saved), Is.EqualTo(JsonSerializer.Serialize(expected)));
    }

    /// <summary>Saves and waits for the message.</summary>
    /// <typeparam name="TPage">The page.</typeparam>
    /// <param name="cut">The page.</param>
    /// <param name="saveButton">The selector of the save button.</param>
    public void Save<TPage>(IRenderedComponent<TPage> cut, string saveButton)
        where TPage : class, IComponent
    {
        this.Toasts.Invocations.Clear();
        cut.Find(saveButton).Click();
        cut.WaitForState(() => this.Toasts.Invocations.Any(i => i.Method.Name is nameof(IToastService.ShowSuccess) or nameof(IToastService.ShowError)), TimeSpan.FromSeconds(10));
        Assert.That(this.Toasts.Invocations.Select(i => $"{i.Method.Name}: {i.Arguments[0]}"), Has.None.StartWith(nameof(IToastService.ShowError)));
    }

    /// <summary>Changes the stored settings, as another page or person does while this page is open.</summary>
    /// <param name="change">The change.</param>
    public void ChangeElsewhere(Action<TConfiguration> change)
    {
        var settings = this.Saved;
        change(settings);
        this.PlugIn.SetConfiguration(settings, null);
    }

    /// <summary>Tries to save, and checks that it is refused and nothing is written.</summary>
    /// <typeparam name="TPage">The page.</typeparam>
    /// <param name="cut">The page.</param>
    /// <param name="saveButton">The selector of the save button.</param>
    /// <param name="message">The start of the message.</param>
    public void SaveRefused<TPage>(IRenderedComponent<TPage> cut, string saveButton, string message)
        where TPage : class, IComponent
    {
        var before = this.PlugIn.CustomConfiguration;
        this.Toasts.Invocations.Clear();
        cut.Find(saveButton).Click();
        cut.WaitForState(() => this.Toasts.Invocations.Count > 0, TimeSpan.FromSeconds(10));
        Assert.That(this.Toasts.Invocations.Select(i => $"{i.Method.Name}: {i.Arguments[0]}"), Has.One.Items.And.All.StartsWith($"{nameof(IToastService.ShowError)}: {message}"));
        Assert.That(this.PlugIn.CustomConfiguration, Is.EqualTo(before));
    }

    /// <summary>Adds an item to the game.</summary>
    /// <param name="context">The context.</param>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    /// <param name="name">The name.</param>
    /// <returns>The item.</returns>
    public ItemDefinition AddItem(IContext context, byte group, short number, string name)
    {
        var item = context.CreateNew<ItemDefinition>();
        (item.Group, item.Number, item.Name, item.IsActive) = (group, number, name, true);
        this.Game.Items.Add(item);
        return item;
    }

    /// <summary>Adds a map.</summary>
    /// <param name="number">The number.</param>
    /// <param name="name">The name.</param>
    /// <param name="terrain">The terrain, or <see langword="null"/> for a map without one.</param>
    public void AddMap(short number, string name, byte[]? terrain = null)
    {
        using var context = this.Persistence.CreateNewContext(this.Game);
        var map = context.CreateNew<GameMapDefinition>();
        (map.Number, map.Name, map.TerrainData) = (number, name, terrain);
        this.Game.Maps.Add(map);
    }

    /// <summary>Adds a passive NPC.</summary>
    /// <param name="number">The number.</param>
    /// <param name="name">The name.</param>
    public void AddNpc(short number, string name)
    {
        using var context = this.Persistence.CreateNewContext(this.Game);
        var npc = context.CreateNew<MonsterDefinition>();
        (npc.Number, npc.Designation, npc.ObjectKind) = (number, name, NpcObjectKind.PassiveNpc);
        this.Game.Monsters.Add(npc);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        System.IO.File.Delete(this.File);
    }

    private TConfiguration Read(string json) =>
        new PlugInConfiguration { CustomConfiguration = json }.GetConfiguration<TConfiguration>(new ByDataSourceReferenceHandler(this._source))!;
}
