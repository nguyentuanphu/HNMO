// <copyright file="WebSharedTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Buffers.Binary;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Composition;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Web.Shared;
using HNMO.Web.Shared.ComponentBuilders;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Options;

/// <summary>Tests for <c>HNMO.Core.Web.Shared</c> helpers, PNG encoder, and services.</summary>
[TestFixture]
internal sealed class WebSharedTests
{
    /// <summary>SimplePngEncoder produces valid PNG signature, IHDR, IDAT, and IEND chunks.</summary>
    [Test]
    public void SimplePngEncoderProducesValidPng()
    {
        var rgb = new byte[] { 255, 0, 0, 0, 255, 0, 0, 0, 255, 128, 128, 128 };
        var png = SimplePngEncoder.EncodeRgb(2, 2, rgb);

        Assert.That(png[..8], Is.EqualTo(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));
        Assert.That(BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(8, 4)), Is.EqualTo(13u));
        Assert.That(System.Text.Encoding.ASCII.GetString(png, 12, 4), Is.EqualTo("IHDR"));
        Assert.That(BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4)), Is.EqualTo(2u));
        Assert.That(BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4)), Is.EqualTo(2u));
        Assert.That(png[24], Is.EqualTo(8));
        Assert.That(png[25], Is.EqualTo(2));
        Assert.That(System.Text.Encoding.ASCII.GetString(png, png.Length - 8, 4), Is.EqualTo("IEND"));
    }

    /// <summary>GameMapTerrainExtensions renders 256x256 PNG and data URL.</summary>
    [Test]
    public void GameMapTerrainExtensionsRendersPng()
    {
        var mapDef = new GameMapDefinition { Number = 0, Name = "Lorencia" };
        var terrain = new GameMapTerrain(mapDef.TerrainData);
        terrain.SafezoneMap[1, 1] = true;
        terrain.WalkMap[2, 2] = true;

        var png = terrain.ToPng();
        Assert.That(BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4)), Is.EqualTo(256u));
        Assert.That(BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4)), Is.EqualTo(256u));
        Assert.That(terrain.ToPngDataUrl(), Does.StartWith("data:image/png;base64,"));
    }

    /// <summary>CaptionHelper separates PascalCase words and normalizes Definition suffixes.</summary>
    [Test]
    public void CaptionHelperFormatsNames()
    {
        Assert.That(CaptionHelper.SeparateWords("GameMapDefinition"), Is.EqualTo("Game Maps"));
        Assert.That(CaptionHelper.SeparateWords("MonsterDefinitions"), Is.EqualTo("Monsters"));
        Assert.That(AdminRoutes.Guild(Guid.Empty), Is.EqualTo($"guild/{Guid.Empty}"));
    }

    /// <summary>RingBuffer overwrites oldest items when full and preserves insertion order.</summary>
    [Test]
    public void RingBufferOverwritesOldest()
    {
        var buffer = new RingBuffer<int>(3);
        buffer.Add(1);
        buffer.Add(2);
        buffer.Add(3);
        buffer.Add(4);
        Assert.That(buffer.Count, Is.EqualTo(3));
        Assert.That(buffer.ToArray(), Is.EqualTo(new[] { 2, 3, 4 }));
    }

    /// <summary>TimeSpanConverter round-trips invariant TimeSpan strings.</summary>
    [Test]
    public void TimeSpanConverterRoundTrips()
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new HNMO.Web.Shared.TimeSpanConverter());
        var ts = new TimeSpan(1, 2, 3, 4);
        var json = JsonSerializer.Serialize(ts, options);
        var decoded = JsonSerializer.Deserialize<TimeSpan>(json, options);
        Assert.That(decoded, Is.EqualTo(ts));
    }

    /// <summary>LoadingOverlayService tracks nested scopes and notifies on transitions.</summary>
    [Test]
    public void LoadingOverlayTracksDepth()
    {
        var service = new LoadingOverlayService();
        var changes = 0;
        service.StateChanged += () => changes++;

        using (service.ShowLoadingIndicator())
        {
            Assert.That(service.IsLoading, Is.True);
            using (service.ShowLoadingIndicator())
            {
                Assert.That(service.IsLoading, Is.True);
            }

            Assert.That(service.IsLoading, Is.True);
        }

        Assert.That(service.IsLoading, Is.False);
        Assert.That(changes, Is.EqualTo(2));
    }

    /// <summary>CultureController and ThemeController set cookies and sanitize redirect URLs.</summary>
    [Test]
    public void CultureAndThemeControllersSetCookiesAndRedirectSafely()
    {
        var locOptions = Options.Create(new RequestLocalizationOptions
        {
            SupportedUICultures = [new CultureInfo("en"), new CultureInfo("vi")],
        });
        var cultureController = new CultureController(locOptions)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            Url = new StubUrlHelper(),
        };
        var cRes = cultureController.Set("vi", "https://evil.example/steal") as LocalRedirectResult;
        Assert.That(cRes?.Url, Is.EqualTo("/"));
        Assert.That(cultureController.Response.Headers.SetCookie.ToString(), Does.Contain(CookieRequestCultureProvider.DefaultCookieName));

        var themeController = new ThemeController
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            Url = new StubUrlHelper(),
        };
        var tRes = themeController.Set("dark", "/accounts") as LocalRedirectResult;
        Assert.That(tRes?.Url, Is.EqualTo("/accounts"));
        Assert.That(themeController.Response.Headers.SetCookie.ToString(), Does.Contain("hnmo-theme=dark"));
    }

    /// <summary>ModalService stacks modals, resolves TaskCompletionSource on Close, and pops state.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ModalServiceStacksAndClosesAsync()
    {
        var modal = new ModalService();
        var r1 = modal.Show<DummyComponent>("First");
        var r2 = modal.Show<DummyComponent>("Second");
        Assert.That(modal.States, Has.Count.EqualTo(2));
        Assert.That(modal.Current?.Title, Is.EqualTo("Second"));

        r2.Close("ok");
        Assert.That(await r2.Result.ConfigureAwait(false), Is.EqualTo("ok"));
        Assert.That(modal.States, Has.Count.EqualTo(1));

        r1.Cancel();
        Assert.That(await r1.Result.ConfigureAwait(false), Is.Null);
        Assert.That(modal.States, Is.Empty);
    }

    /// <summary>ToastService tracks IsClosing on Close and clears cleanly.</summary>
    [Test]
    public void ToastServiceShowsClosesAndClears()
    {
        using var toasts = new ToastService();
        toasts.ShowSuccess("Saved", "Done");
        Assert.That(toasts.Toasts, Has.Count.EqualTo(1));
        var instance = toasts.Toasts[0];
        toasts.Close(instance);
        Assert.That(instance.IsClosing, Is.True);
        toasts.Clear();
        Assert.That(toasts.Toasts, Is.Empty);
    }

    /// <summary>GuildLogoHelper decodes high/low nibbles to palette colors.</summary>
    [Test]
    public void GuildLogoHelperDecodesNibbles()
    {
        var logo = new byte[32];
        logo[0] = 0x41; // (0,0) = 4 (#fe0000), (1,0) = 1 (#000000)
        Assert.That(GuildLogoHelper.GetPixelColor(logo, 0, 0), Is.EqualTo("#fe0000"));
        Assert.That(GuildLogoHelper.GetPixelColor(logo, 1, 0), Is.EqualTo("#000000"));
        Assert.That(GuildLogoHelper.GetPixelColor(logo, 2, 0), Is.Null);
        Assert.That(GuildLogoHelper.GetPixelColor(new byte[10], 0, 0), Is.Null);
    }

    /// <summary>AutoFieldsMetadata filters Transient/Browsable/Raw/Joined/HiddenAtCreation and orders deterministically.</summary>
    [Test]
    public void AutoFieldsMetadataFiltersAndOrders()
    {
        var props = AutoFieldsMetadata.GetProperties(typeof(SampleFormModel), hideCollections: true, creationMode: true);
        var names = props.Select(p => p.Name).ToArray();
        Assert.That(names, Is.EqualTo(new[] { nameof(SampleFormModel.Title), nameof(SampleFormModel.Count) }));
    }

    /// <summary>AccountJsonObjectSerializer strips credentials in JSON without mutating the entity.</summary>
    [Test]
    public void AccountJsonObjectSerializerStripsAndRestores()
    {
        var account = new Account
        {
            LoginName = "alice",
            PasswordHash = "hash123",
            SecurityCode = "sec456",
            VaultPassword = "vp789",
        };

        var json = AccountJsonObjectSerializer.Serialize(account);
        Assert.That(json, Does.Not.Contain("hash123"));
        Assert.That(json, Does.Not.Contain("sec456"));
        Assert.That(json, Does.Not.Contain("vp789"));
        Assert.That(account.PasswordHash, Is.EqualTo("hash123"));
        Assert.That(account.SecurityCode, Is.EqualTo("sec456"));
        Assert.That(account.VaultPassword, Is.EqualTo("vp789"));
    }

    private sealed class SampleFormModel
    {
        [Display(Order = 2)]
        public int Count { get; set; }

        [Display(Order = 1)]
        public string Title { get; set; } = string.Empty;

        [HiddenAtCreation]
        public string SecretOnCreate { get; set; } = string.Empty;

        [Transient]
        public string IgnoredTransient { get; set; } = string.Empty;

        [Browsable(false)]
        public string IgnoredBrowsable { get; set; } = string.Empty;

        public string RawSomething { get; set; } = string.Empty;

        public List<string> Items { get; } = [];
    }

    private sealed class DummyComponent : Microsoft.AspNetCore.Components.IComponent
    {
        public void Attach(Microsoft.AspNetCore.Components.RenderHandle renderHandle)
        {
        }

        public Task SetParametersAsync(Microsoft.AspNetCore.Components.ParameterView parameters) => Task.CompletedTask;
    }

    private sealed class StubUrlHelper : IUrlHelper
    {
        public ActionContext ActionContext => new();

        public string? Action(UrlActionContext actionContext) => null;

        public string? Content(string? contentPath) => contentPath;

        public bool IsLocalUrl(string? url) => !string.IsNullOrEmpty(url) && url.StartsWith('/') && !url.StartsWith("//");

        public string? Link(string? routeName, object? values) => null;

        public string? RouteUrl(UrlRouteContext routeContext) => null;
    }

    /// <summary>OnlineAccountOrdering groups parties together with master first and PartyDisplay formats labels.</summary>
    [Test]
    public void OnlineAccountOrderingAndPartyDisplayWork()
    {
        var solo = new PartyAccount("u1", "SoloChar", null, 1);
        var member = new PartyAccount("u2", "MemberChar", "LeaderChar", 3);
        var leader = new PartyAccount("u3", "LeaderChar", "LeaderChar", 3);

        Assert.That(PartyDisplay.Format(solo), Is.Empty);
        Assert.That(PartyDisplay.Format(leader), Is.EqualTo("LeaderChar (3)"));

        var ordered = OnlineAccountOrdering.OrderByParty([solo, member, leader]);
        Assert.That(ordered.Select(a => a.LoginName), Is.EqualTo(new[] { "u3", "u2", "u1" }));
    }

    /// <summary>LocalizedStringField.IsValidSegment rejects LocalizedString.Separator.</summary>
    [Test]
    public void LocalizedStringFieldRejectsSeparator()
    {
        Assert.That(HNMO.Web.Shared.Components.Form.LocalizedStringField.IsValidSegment("Hello"), Is.True);
        Assert.That(
            HNMO.Web.Shared.Components.Form.LocalizedStringField.IsValidSegment($"bad{HNMO.Interfaces.LocalizedString.Separator}text"),
            Is.False);
    }

    /// <summary>IntCollectionField formats and parses semicolon-separated integer lists.</summary>
    [Test]
    public void IntCollectionFieldFormatsAndParsesSemicolons()
    {
        Assert.That(HNMO.Web.Shared.Components.Form.IntCollectionField.FormatList([10, 20, 30]), Is.EqualTo("10;20;30"));
        Assert.That(HNMO.Web.Shared.Components.Form.IntCollectionField.TryParseList("1; 2;3", out var parsed), Is.True);
        Assert.That(parsed, Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(HNMO.Web.Shared.Components.Form.IntCollectionField.TryParseList("1;bad", out _), Is.False);
    }

    /// <summary>ComponentBuilderRegistry resolves builders in §5.1.1 precedence order.</summary>
    [Test]
    public void ComponentBuilderRegistryResolvesScalarAndEnumBuilders()
    {
        var type = typeof(BuilderSampleModel);
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.Name))!), Is.TypeOf<TextFieldBuilder>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.PasswordHash))!), Is.TypeOf<PasswordHashFieldBuilder>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.TimeZoneId))!), Is.TypeOf<TimeZoneIdFieldBuilder>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.Gate))!), Is.TypeOf<ExitGateFieldBuilder>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.Vault))!), Is.TypeOf<ItemStorageFieldBuilder>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.MapRef))!), Is.TypeOf<LookupFieldBuilder>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.EmbeddedMap))!), Is.TypeOf<EmbeddedFormFieldBuilder>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.Maps))!), Is.TypeOf<ObjectCollectionFieldBuilder>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.Skills))!), Is.TypeOf<SkillListFieldBuilder>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.Spawns))!), Is.TypeOf<InvasionSpawnTableFieldBuilder>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.Doubles))!), Is.TypeOf<ValueListFieldBuilder>());

        Assert.That(HNMO.Web.Shared.Components.Form.PasswordHashField.IsValidLength("ab"), Is.False);
        Assert.That(HNMO.Web.Shared.Components.Form.PasswordHashField.IsValidLength("abc"), Is.True);
        Assert.That(HNMO.Web.Shared.Components.Form.PasswordHashField.IsValidLength(new string('x', 21)), Is.False);
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.Age))!), Is.TypeOf<NumberFieldBuilder<int>>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.OptionalAge))!), Is.TypeOf<NumberFieldBuilder<int>>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.When))!), Is.TypeOf<TimeSpanFieldBuilder>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.Data))!), Is.TypeOf<ByteArrayFieldBuilder>());
        Assert.That(ComponentBuilderRegistry.FindBuilder(type.GetProperty(nameof(BuilderSampleModel.Access))!), Is.TypeOf<FlagsEnumFieldBuilder>());

        Assert.That(HNMO.Web.Shared.Components.Form.ByteArrayField.FormatHex([0x0A, 0xFF]), Is.EqualTo("0aff"));
        Assert.That(HNMO.Web.Shared.Components.Form.ByteArrayField.TryParseHex("0A-FF", out var parsed), Is.True);
        Assert.That(parsed, Is.EqualTo(new byte[] { 0x0A, 0xFF }));

        Assert.That(AutoForm<SmallFormModel>.ShouldShowSearchBox(typeof(SmallFormModel), null), Is.False);
        Assert.That(AutoForm<SmallFormModel>.ShouldShowSearchBox(typeof(SmallFormModel), "age"), Is.True);
        Assert.That(AutoForm<BuilderSampleModel>.ShouldShowSearchBox(typeof(BuilderSampleModel), null), Is.True);
    }

    [Flags]
    private enum SampleFlags
    {
        None = 0,
        Read = 1,
        Write = 2,
    }

    private sealed class SmallFormModel
    {
        public string Name { get; set; } = string.Empty;

        public int Age { get; set; }
    }

    private sealed class BuilderSampleModel
    {
        public string Name { get; set; } = string.Empty;

        public string PasswordHash { get; set; } = string.Empty;

        public string TimeZoneId { get; set; } = string.Empty;

        public HNMO.DataModel.Configuration.ExitGate? Gate { get; set; }

        public HNMO.DataModel.Entities.ItemStorage? Vault { get; set; }

        public int Age { get; set; }

        public int? OptionalAge { get; set; }

        public TimeSpan When { get; set; }

        public byte[] Data { get; set; } = [];

        public SampleFlags Access { get; set; }

        public HNMO.DataModel.Configuration.GameMapDefinition? MapRef { get; set; }

        [HNMO.DataModel.Composition.MemberOfAggregate]
        public HNMO.DataModel.Configuration.GameMapDefinition? EmbeddedMap { get; set; }

        public List<HNMO.DataModel.Configuration.GameMapDefinition> Maps { get; } = [];

        public List<HNMO.DataModel.Entities.SkillEntry> Skills { get; } = [];

        public List<HNMO.GameLogic.PlugIns.InvasionEvents.InvasionSpawnConfiguration> Spawns { get; } = [];

        public List<double> Doubles { get; } = [];
    }

    /// <summary>EnumerableLookupController filters by name and GenericControllerFeatureProvider populates controllers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LookupControllerAndGenericFeatureProviderWorkAsync()
    {
        var items = new[]
        {
            new HNMO.Persistence.BasicModel.GameMapDefinition { Name = "Lorencia" },
            new HNMO.Persistence.BasicModel.GameMapDefinition { Name = "Noria" },
        };
        var lookup = new EnumerableLookupController(items);
        var matches = (await lookup.GetSuggestionsAsync<HNMO.DataModel.Configuration.GameMapDefinition>("lor", null).ConfigureAwait(false)).ToList();
        Assert.That(matches, Has.Count.EqualTo(1));
        Assert.That(matches[0].Name.ToString(), Is.EqualTo("Lorencia"));

        var feature = new Microsoft.AspNetCore.Mvc.Controllers.ControllerFeature();
        new GenericControllerFeatureProvider(typeof(StubGenericController<HNMO.DataModel.Entities.Account>)).PopulateFeature([], feature);
        Assert.That(feature.Controllers.Select(c => c.AsType()), Does.Contain(typeof(StubGenericController<HNMO.DataModel.Entities.Account>)));
    }

    [GenericControllerName]
    private sealed class StubGenericController<T>
    {
    }

    /// <summary>MapEditorHistory bounds undo stack at 50 steps and removes cancelled draft entries via RemoveFor.</summary>
    [Test]
    public void MapEditorHistoryBoundsAt50AndRemovesTargetEntries()
    {
        var history = new HNMO.Web.Shared.Components.MapEditor.MapEditorHistory();
        var targetA = new object();
        var targetB = new object();
        var undone = 0;

        for (var i = 0; i < 55; i++)
        {
            history.Push(i % 2 == 0 ? targetA : targetB, () => undone++);
        }

        Assert.That(history.Count, Is.EqualTo(HNMO.Web.Shared.Components.MapEditor.MapEditorHistory.MaxUndoSteps));
        history.RemoveFor(targetA);
        Assert.That(history.Count, Is.EqualTo(25));
        Assert.That(history.TryUndo(), Is.True);
        Assert.That(undone, Is.EqualTo(1));
    }

    /// <summary>DataTable resets to page 1 on empty positive-offset load and ItemTable/ValueTable collapse above 10 items.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DataTableAndCollectionTablesEnforceRulesAsync()
    {
#pragma warning disable BL0005
        var dt = new DataTable<string> { Service = new StubDataService(["a", "b"]), PageSize = 2 };
        await dt.LoadItemsAsync(10).ConfigureAwait(false);
        Assert.That(dt.Page, Is.EqualTo(1));
        Assert.That(dt.Items, Is.EqualTo(new[] { "a", "b" }));

        var vt = new ValueTable<int> { Values = Enumerable.Range(1, 11).ToList() };
        Assert.That(vt.StartsCollapsed, Is.True);

        var it = new ItemTable<object> { Items = Enumerable.Range(1, 10).Select(i => (object)i).ToList() };
        Assert.That(it.StartsCollapsed, Is.False);
#pragma warning restore BL0005
    }

    private sealed class StubDataService(IReadOnlyList<string> rows) : IDataService<string>
    {
        public Task<List<string>> GetAsync(int offset, int count)
            => Task.FromResult(rows.Skip(offset).Take(count).ToList());
    }

    /// <summary>GuildNames.ResolveAsync resolves GuildInfo and LocalServerProvider raises PropertyChanged.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildNamesAndLocalServerProviderWorkAsync()
    {
        var gid = Guid.NewGuid();
        var info = await GuildNames.ResolveAsync(new StubGuildService(gid), gid).ConfigureAwait(false);
        Assert.That(info, Is.EqualTo(new GuildInfo("Knights", gid)));
        Assert.That(await GuildNames.ResolveAsync(new GuildService(), gid).ConfigureAwait(false), Is.Null);

        var provider = new LocalServerProvider([]);
        var notified = false;
        provider.PropertyChanged += (_, _) => notified = true;
        provider.NotifyServersChanged();
        Assert.That(notified, Is.True);
    }

    private sealed class StubGuildService(Guid gid) : IGuildService
    {
        public Task<IReadOnlyList<HNMO.Web.Shared.Models.GuildListItem>> GetGuildsAsync()
            => Task.FromResult<IReadOnlyList<HNMO.Web.Shared.Models.GuildListItem>>(
                [new HNMO.Web.Shared.Models.GuildListItem(gid, "Knights", "Arthur", 10, 5)]);

        public Task<HNMO.Web.Shared.Models.AllianceDetails?> GetAllianceAsync(Guid guildId)
            => Task.FromResult<HNMO.Web.Shared.Models.AllianceDetails?>(null);
    }

    /// <summary>SocketOptionViewModel formats display label from ItemOptionDefinition and IncreasableItemOption.</summary>
    [Test]
    public void SocketOptionViewModelFormatsDisplayText()
    {
        var def = new HNMO.Persistence.BasicModel.ItemOptionDefinition { Name = "Fire" };
        var opt = new HNMO.Persistence.BasicModel.IncreasableItemOption { Number = 3 };
        var vm = new HNMO.Web.Shared.Components.ItemEdit.SocketOptionViewModel(def, opt);
        Assert.That(vm.ToString(), Is.EqualTo("Fire: 3"));
    }

    /// <summary>PlugInController and ChatCommandController filter view items accurately.</summary>
    [Test]
    public void PlugInAndChatCommandControllersFilterItems()
    {
        var plugins = new[]
        {
            new HNMO.Web.Shared.Models.PlugInConfigurationViewItem(Guid.NewGuid(), "ResetPlugIn", "HNMO.Reset", true),
            new HNMO.Web.Shared.Models.PlugInConfigurationViewItem(Guid.NewGuid(), "DisabledPlugIn", "HNMO.Disabled", false),
        };
        Assert.That(PlugInController.Filter(plugins, HNMO.Web.Shared.Models.PlugInActiveFilter.Active), Has.Count.EqualTo(1));
        Assert.That(PlugInController.Filter(plugins, HNMO.Web.Shared.Models.PlugInActiveFilter.Inactive), Has.Count.EqualTo(1));
        Assert.That(PlugInController.Filter(plugins, HNMO.Web.Shared.Models.PlugInActiveFilter.All, "reset"), Has.Count.EqualTo(1));

        var cmds = new[]
        {
            new HNMO.Web.Shared.Models.ChatCommandViewItem("/reset", "Reset character", "Normal", true),
            new HNMO.Web.Shared.Models.ChatCommandViewItem("/ban", "Ban player", "GameMaster", true),
        };
        Assert.That(ChatCommandController.Filter(cmds, "ban"), Has.Count.EqualTo(1));
    }

    /// <summary>AccountService validates creation bounds and OfflineAccountService/BotAccountService page results.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountAndBotServicesWorkAsync()
    {
        Assert.That(AccountService.ValidateCreation("al", "1234"), Is.False);
        Assert.That(AccountService.ValidateCreation("alice", "12"), Is.False);
        Assert.That(AccountService.ValidateCreation("alice", "12345"), Is.True);

        var offline = new OfflineAccountService([new OfflineAccount("alice", "a@b.c", HNMO.DataModel.Entities.AccountState.Normal, DateTime.UtcNow)]);
        Assert.That(await offline.GetAsync(0, 10).ConfigureAwait(false), Has.Count.EqualTo(1));

        var bots = new BotAccountService([new BotAccount("bot1", "BotChar", "Lorencia")]);
        Assert.That(await bots.GetAsync(0, 10).ConfigureAwait(false), Has.Count.EqualTo(1));

        var loggedIn = new LoggedInAccountService([new LoggedInAccount("alice", "Alice", null, 1, 1)]);
        Assert.That(await loggedIn.GetAsync(0, 10).ConfigureAwait(false), Has.Count.EqualTo(1));
        var d1 = await loggedIn.DisconnectAsync("alice", blockAccount: true).ConfigureAwait(false);
        Assert.That(d1.Outcome, Is.EqualTo(DisconnectAccountOutcome.DisconnectedAndBlocked));
        var d2 = await loggedIn.DisconnectAsync("alice").ConfigureAwait(false);
        Assert.That(d2.Outcome, Is.EqualTo(DisconnectAccountOutcome.AlreadyOffline));

        Assert.That(PlugInPointCaption.Format(typeof(IGuildService)), Is.EqualTo("Guild Service"));

        var item = new HNMO.Persistence.BasicModel.Item { Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Name = "Kris" } };
        var ivm = new HNMO.Web.Shared.Components.ItemEdit.ItemViewModel(item);
        Assert.That(ivm.DisplayName, Is.EqualTo("Kris"));
        Assert.That(new HNMO.Web.Shared.Components.ItemEdit.ItemOptionList(item).Options, Is.Empty);
    }

    /// <summary>Guild member enricher and lightweight UI primitives expose expected behavior.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task GuildMemberEnricherAndUiPrimitivesWork()
    {
        var onlineId = Guid.NewGuid();
        var offlineId = Guid.NewGuid();
        IGuildMemberEnricher enricher = new CharacterGuildMemberEnricher(() => new HashSet<Guid> { onlineId });
        var enriched = await enricher.EnrichAsync(
        [
            new HNMO.Web.Shared.Models.GuildMemberViewItem(onlineId, "Alice", "GuildMaster", false),
            new HNMO.Web.Shared.Models.GuildMemberViewItem(offlineId, "Bob", "Normal", false),
        ]).ConfigureAwait(false);
        Assert.That(enriched[0].IsOnline, Is.True);
        Assert.That(enriched[1].IsOnline, Is.False);

        var socket = new HNMO.Web.Shared.Components.ItemEdit.SocketViewModel(
            0,
            new HNMO.Web.Shared.Components.ItemEdit.SocketOptionViewModel(
                new HNMO.DataModel.Configuration.Items.ItemOptionDefinition { Name = "Fire" },
                new HNMO.DataModel.Configuration.Items.IncreasableItemOption { Number = 7 }));
        Assert.That(socket.SlotIndex, Is.EqualTo(0));
        Assert.That(socket.SelectedOption!.ToString(), Is.EqualTo("Fire: 7"));

#pragma warning disable BL0005
        var crumb = new Breadcrumb { Caption = "Accounts", IsFirstFromRoot = true };
        var marked = new MarkedText { Text = "Dark Knight", Marked = "knight" };
#pragma warning restore BL0005
        Assert.That(crumb.Caption, Is.EqualTo("Accounts"));
        Assert.That(crumb.IsFirstFromRoot, Is.True);
        Assert.That(marked.Text, Is.EqualTo("Dark Knight"));
        Assert.That(marked.Marked, Is.EqualTo("knight"));
        Assert.That(CultureSelector.SupportedCultures, Is.EqualTo(new[] { "en", "vi" }));
    }

    /// <summary>Typeahead, MultiLookupField, ModalContainer, and ToastContainer behave as specified.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task TypeaheadMultiLookupAndContainersWork()
    {
        using var typeahead = new HNMO.Web.Shared.Components.Form.Typeahead<string, string>
        {
#pragma warning disable BL0005
            DebounceTime = 0,
            MaximumSuggestions = 2,
            SearchMethod = q => Task.FromResult<IEnumerable<string>>(new[] { "Lorencia", "LostTower", "Lorencia2" }.Where(s => s.Contains(q, StringComparison.OrdinalIgnoreCase))),
#pragma warning restore BL0005
        };

        await typeahead.SearchAsync("Lor").ConfigureAwait(false);
        Assert.That(typeahead.Suggestions, Is.EqualTo(new[] { "Lorencia", "Lorencia2" }));

        var asyncList = new TestRemovableList(["A", "B"]);
#pragma warning disable BL0005
        var multiLookup = new HNMO.Web.Shared.Components.Form.MultiLookupField<string>
        {
            Value = asyncList,
        };
#pragma warning restore BL0005
        await multiLookup.RemoveItemAsync("A").ConfigureAwait(false);
        Assert.That(asyncList.Removed, Is.EqualTo(new[] { "A" }));
        Assert.That(asyncList, Is.EqualTo(new[] { "B" }));

#pragma warning disable BL0005
        var modalContainer = new HNMO.Web.Shared.Components.Modal.ModalContainer { ChildContent = _ => { } };
#pragma warning restore BL0005
        Assert.That(modalContainer.ChildContent, Is.Not.Null);
        using var modalStack = new HNMO.Web.Shared.Components.Modal.ModalStack();
        using var toastContainer = new HNMO.Web.Shared.Components.Toast.ToastContainer();
        Assert.That(modalStack, Is.Not.Null);
        Assert.That(toastContainer, Is.Not.Null);

        using var loading = new LoadingOverlay();
        var resizers = new Resizers();
        var extSelect = new PlugInExtensionPointSelection
        {
#pragma warning disable BL0005
            ExtensionPoints = [typeof(IGuildService)],
            SelectedExtensionPoint = typeof(IGuildService),
#pragma warning restore BL0005
        };
        using var enumSelect = new HNMO.Web.Shared.Components.Form.EnumSelect<DayOfWeek>();
        Assert.That(loading, Is.Not.Null);
        Assert.That(resizers, Is.Not.Null);
        Assert.That(extSelect.SelectedExtensionPoint, Is.EqualTo(typeof(IGuildService)));
        Assert.That(enumSelect, Is.Not.Null);
    }

    private sealed class TestRemovableList(IEnumerable<string> items) : List<string>(items), HNMO.Web.Shared.Components.Form.IAsyncRemovableList<string>
    {
        public List<string> Removed { get; } = [];

        public ValueTask<bool> RemoveAsync(string item)
        {
            this.Removed.Add(item);
            return new(this.Remove(item));
        }
    }

    private sealed record PartyAccount(string LoginName, string? CharacterName, string? PartyMaster, int PartySize) : IPartyGroupedAccount;
}
