// <copyright file="Community.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Community;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// The page "Community": the one-time coins for linking Discord and joining the Zalo group (with the waiting Zalo claims
/// to approve), the community events (codes, winners, rewards), the automatic posts (kinds, Discord / website, texts,
/// the rare drop filter) and the recent highlights of the <see cref="CommunityPlugIn"/>. It saves the plug-in's
/// configuration like the plug-in editor does, so the running game servers use it at once; the Zalo decisions and
/// removed highlights go straight into the shared store.
/// </summary>
public partial class Community : ComponentBase
{
    private readonly List<EventRow> _events = new();
    private readonly List<string> _errors = new();
    private CommunityConfiguration? _configuration;
    private CommunityEngine? _engine;
    private string _dropItemsText = string.Empty;
    private string _dropMapsText = string.Empty;
    private QuirksAndFunAdminService? _quirksService;
    private QuirksAndFunAdminService.PublicItemTrailConfig? _highlightsListConfig;
    private bool _highlightsListVisible;
    private string _effectiveSeason = "s6";
    private PlugInSettingsEdit? _edit;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private int _nextKey;
    private GameWords _words = new(null);

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IDataSource<GameConfiguration> ConfigurationSource { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<Community> Logger { get; set; } = null!;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    private bool IsVietnamese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";

    private IReadOnlyList<string> UnreadableDropItems => SplitItems(this._dropItemsText).Where(part => CommunityEngine.ParseItem(part) is null).ToList();

    private IReadOnlyList<(int Group, int Number)> DropItems => SplitItems(this._dropItemsText).Select(CommunityEngine.ParseItem).OfType<(int Group, int Number)>().ToList();

    private IReadOnlyList<(int Group, int Number)> DropMaps => this._dropMapsText.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
        .Select(part => (0, int.Parse(part, CultureInfo.InvariantCulture))).ToList();

    /// <summary>
    /// Checks the edited configuration and puts the edited texts into it.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="events">The events with their winners and items texts.</param>
    /// <param name="dropItems">The rare drop items, "group number; ...".</param>
    /// <param name="dropMaps">The maps of the rare drops, "0, 7".</param>
    /// <returns>The errors; none when it's valid.</returns>
    internal static List<string> Apply(CommunityConfiguration configuration, IReadOnlyList<(CommunityEventDefinition Event, string WinnersText, string ItemsText)> events, string? dropItems, string? dropMaps)
    {
        var errors = new List<string>();
        var engine = new CommunityEngine(configuration, new CommunityStore());
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (definition, winnersText, itemsText) in events)
        {
            definition.Id = definition.Id.Trim();
            var label = string.IsNullOrEmpty(definition.Id) ? "?" : definition.Id;
            if (!System.Text.RegularExpressions.Regex.IsMatch(definition.Id, "^[A-Za-z0-9_-]{1,40}$"))
            {
                errors.Add(string.Format(Resources.CommunityErrorId, label));
            }
            else if (!ids.Add(definition.Id))
            {
                errors.Add(string.Format(Resources.CommunityErrorDuplicateId, label));
            }

            definition.Start = definition.Start.Trim();
            definition.End = definition.End.Trim();
            var start = engine.ToUtc(definition.Start);
            var end = engine.ToUtc(definition.End);
            if ((definition.Start.Length > 0 && start is null) || (definition.End.Length > 0 && end is null) || (start is { } s && end is { } e && e <= s))
            {
                errors.Add(string.Format(Resources.CommunityErrorDates, label));
            }

            definition.Code = definition.Code.Trim();
            var code = CommunityEngine.NormalizeCode(definition.Code);
            if (definition.Code.Length > 0 && code.Length == 0)
            {
                errors.Add(string.Format(Resources.CommunityErrorCode, label));
            }
            else if (code.Length > 0 && definition.Enabled && !codes.Add(code))
            {
                errors.Add(string.Format(Resources.CommunityErrorDuplicateCode, label));
            }

            definition.Winners = SplitWinners(winnersText);
            if (MissionConfigurationText.TryParseItems(itemsText, out var items))
            {
                definition.Reward.Items = items;
            }
            else
            {
                errors.Add(string.Format(Resources.MissionsErrorItems, label));
            }

            definition.Reward.Coins = Math.Max(0, definition.Reward.Coins);
            definition.Reward.Zen = Math.Max(0, definition.Reward.Zen);
        }

        configuration.Events = events.Select(e => e.Event).ToList();
        var dropItemList = new List<string>();
        foreach (var part in (dropItems ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (CommunityEngine.ParseItem(part) is { } item)
            {
                dropItemList.Add(string.Create(CultureInfo.InvariantCulture, $"{item.Group} {item.Number}"));
            }
            else
            {
                errors.Add(string.Format(Resources.CommunityErrorDropItem, part));
            }
        }

        configuration.Drops.Items = dropItemList;
        var maps = new List<short>();
        foreach (var part in (dropMaps ?? string.Empty).Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (short.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var map))
            {
                maps.Add(map);
            }
            else
            {
                errors.Add(string.Format(Resources.CommunityErrorMap, part));
            }
        }

        configuration.Drops.Maps = maps.Distinct().ToList();
        configuration.Drops.MinimumLevel = Math.Clamp(configuration.Drops.MinimumLevel, 0, 15);
        configuration.Discord.Coins = Math.Max(0, configuration.Discord.Coins);
        configuration.Zalo.Coins = Math.Max(0, configuration.Zalo.Coins);
        configuration.LadderRanksPosted = Math.Clamp(configuration.LadderRanksPosted, 1, 10);
        configuration.HighlightsShown = Math.Clamp(configuration.HighlightsShown, 1, 100);
        configuration.DropCooldownSeconds = Math.Clamp(configuration.DropCooldownSeconds, 0, 3600);
        return errors;
    }

    /// <summary>Gets the caption of a post kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The caption.</returns>
    internal static string KindCaption(CommunityPostKind kind) => kind switch
    {
        CommunityPostKind.RareDrop => Resources.CommunityKindRareDrop,
        CommunityPostKind.WorldBossKill => Resources.CommunityKindWorldBoss,
        CommunityPostKind.GuildLevelUp => Resources.CommunityKindGuildLevel,
        CommunityPostKind.GuildLadderWinner => Resources.CommunityKindGuildLadder,
        CommunityPostKind.TopRaceStarted => Resources.CommunityKindTopRaceStarted,
        CommunityPostKind.TopRaceWinner => Resources.CommunityKindTopRaceWinner,
        _ => Resources.CommunityKindCastleSiege,
    };

    private static string L(string en, string vi) => EventText.L(en, vi);

    private static List<string> SplitWinners(string? text) =>
        (text ?? string.Empty).Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string[] SplitItems(string text) => text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static DateTime? ParseTime(string text) =>
        DateTime.TryParseExact(text.Trim(), ["yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    // A saved time which can't be read stays visible as text; a date field would show nothing.
    private static string TimeInputType(string text) => string.IsNullOrWhiteSpace(text) || ParseTime(text) is not null ? "datetime-local" : "text";

    private static string TimeInputValue(string text) => ParseTime(text)?.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture) ?? text;

    private static string ReadTime(ChangeEventArgs args)
    {
        var text = args.Value?.ToString() ?? string.Empty;
        return ParseTime(text)?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? text;
    }

    private static string PlaceSentence(CommunityPostSetting post) => (post.ToDiscord, post.ToWebsite) switch
    {
        (true, true) => L("on Discord and the website", "lên Discord và website"),
        (true, false) => L("on Discord", "lên Discord"),
        (false, true) => L("on the website", "lên website"),
        _ => L("nowhere yet, choose a place", "chưa có nơi đăng, hãy chọn"),
    };

    /// <summary>The words in braces which the server fills in for a kind of post, with what they mean.</summary>
    private static (string Name, string Meaning)[] Words(CommunityPostKind kind) => kind switch
    {
        CommunityPostKind.RareDrop => [("player", L("the player", "người chơi")), ("item", L("the item", "vật phẩm")), ("monster", L("the monster", "quái vật")), ("map", L("the map", "bản đồ"))],
        CommunityPostKind.WorldBossKill => [("boss", L("the boss", "boss")), ("player", L("who did the most damage", "người gây sát thương cao nhất")), ("map", L("the map", "bản đồ"))],
        CommunityPostKind.GuildLevelUp => [("guild", L("the guild", "bang hội")), ("level", L("its new level", "cấp mới"))],
        CommunityPostKind.GuildLadderWinner => [("guild", L("the guild", "bang hội")), ("rank", L("its rank", "thứ hạng")), ("points", L("its points", "số điểm"))],
        CommunityPostKind.TopRaceStarted => [("race", L("the race", "cuộc đua")), ("end", L("when it ends", "giờ kết thúc"))],
        CommunityPostKind.TopRaceWinner => [("race", L("the race", "cuộc đua")), ("player", L("the player", "người chơi")), ("rank", L("the rank", "thứ hạng")), ("value", L("the result", "kết quả"))],
        _ => [("guild", L("the guild", "bang hội"))],
    };

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await this.LoadAsync().ConfigureAwait(true);
        await base.OnInitializedAsync().ConfigureAwait(true);
    }

    private string Local(DateTime? utc) => utc is { } value && this._engine is { } engine
        ? engine.ToLocal(value).ToString("ddd d MMM yyyy HH:mm", CultureInfo.CurrentUICulture)
        : "-";

    private string GeneralSentence(CommunityConfiguration configuration)
    {
        var events = this._events.Count(row => row.Definition.Enabled);
        var posts = Enum.GetValues<CommunityPostKind>().Count(kind => configuration.Post(kind) is { Enabled: true } post && (post.ToDiscord || post.ToWebsite));
        return string.Format(L("Events which are on: {0}. Kinds of news which are posted: {1}.", "Số sự kiện đang bật: {0}. Số loại tin được đăng: {1}."), events, posts);
    }

    private string EventSentence(EventRow row)
    {
        var definition = row.Definition;
        var reward = this._words.Reward(definition.Reward, row.Items.ItemsText) is { Length: > 0 } words ? words : L("nothing yet", "chưa có gì");
        var winners = SplitWinners(row.WinnersText).Count;
        var hasCode = !string.IsNullOrWhiteSpace(definition.Code);
        var how = (hasCode, winners) switch
        {
            (true, 0) => string.Format(L("Who types the code {0} gets {1}, once per account.", "Ai nhập mã {0} được {1}, mỗi tài khoản một lần."), definition.Code, reward),
            (true, _) => string.Format(L("Who types the code {0} gets {1}, once per account; so do the {2} winners.", "Ai nhập mã {0} được {1}, mỗi tài khoản một lần; {2} người thắng cũng vậy."), definition.Code, reward, winners),
            (false, 0) => string.Format(L("Nobody can get the reward yet ({0}): write a code word or the winners.", "Chưa ai nhận được thưởng ({0}): hãy ghi mã nhập hoặc người thắng."), reward),
            _ => string.Format(L("The {0} winners get {1} each.", "{0} người thắng, mỗi người được {1}."), winners, reward),
        };
        var phase = this._engine is { } engine ? this.PhaseCaption(engine, definition) + ", " : string.Empty;
        return phase + TimeSentence(definition) + ". " + how;
    }

    private static string TimeSentence(CommunityEventDefinition definition)
    {
        static string Words(string text) => ParseTime(text)?.ToString("d MMM yyyy HH:mm", CultureInfo.CurrentUICulture) ?? text;
        return (string.IsNullOrWhiteSpace(definition.Start), string.IsNullOrWhiteSpace(definition.End)) switch
        {
            (true, true) => L("no end", "không có ngày hết"),
            (false, true) => string.Format(L("from {0}, no end", "từ {0}, không có ngày hết"), Words(definition.Start)),
            (true, false) => string.Format(L("until {0}", "đến {0}"), Words(definition.End)),
            _ => string.Format(L("from {0} until {1}", "từ {0} đến {1}"), Words(definition.Start), Words(definition.End)),
        };
    }

    private string Example(CommunityPostKind kind, CommunityPostSetting post)
    {
        var text = this.IsVietnamese && !string.IsNullOrWhiteSpace(post.TextVi) ? post.TextVi : post.TextEn;
        return CommunityEngine.Fill(text, new Dictionary<string, string>
        {
            ["player"] = "Ann",
            ["item"] = this._words.Name(GamePictureKind.Item, 14, 13),
            ["monster"] = this._words.Name(GamePictureKind.Monster, 0, 3),
            ["map"] = this._words.Name(GamePictureKind.Map, 0, 0),
            ["boss"] = L("The world boss", "Boss thế giới"),
            ["guild"] = "Heroes",
            ["level"] = "5",
            ["rank"] = "1",
            ["points"] = "1200",
            ["race"] = L("Level race", "Đua cấp độ"),
            ["end"] = "20:00",
            ["value"] = "400",
        });
    }

    private string DropSentence(CommunityConfiguration configuration)
    {
        var drops = configuration.Drops;
        var what = new List<string>();
        if (drops.Excellent)
        {
            what.Add(L("excellent items", "đồ hoàn hảo"));
        }

        if (drops.Ancient)
        {
            what.Add(L("ancient items", "đồ thần"));
        }

        if (drops.MinimumLevel > 0)
        {
            what.Add(string.Format(L("items from +{0} on", "vật phẩm từ +{0}"), drops.MinimumLevel));
        }

        what.AddRange(this.DropItems.Select(item => this._words.Name(GamePictureKind.Item, item.Group, item.Number)));
        if (what.Count == 0)
        {
            return L("No drop counts as rare, so nothing is posted about drops.", "Không có đồ rơi nào được coi là hiếm, nên không đăng tin đồ rơi.");
        }

        var where = this.DropMaps.Count == 0
            ? L("on every map", "ở mọi bản đồ")
            : string.Format(L("on {0}", "ở {0}"), EventText.And(this.DropMaps.Select(map => this._words.Name(GamePictureKind.Map, 0, map.Number)).ToList()));
        return string.Format(L("These drops get a post: {0}, {1}.", "Đăng tin khi rơi: {0}, {1}."), EventText.Or(what), where);
    }

    private void SetDropItems(IEnumerable<(int Group, int Number)> items) =>
        this._dropItemsText = string.Join("; ", items.Distinct().Select(item => string.Create(CultureInfo.InvariantCulture, $"{item.Group} {item.Number}")));

    private void SetDropMaps(IEnumerable<(int Group, int Number)> maps) =>
        this._dropMapsText = string.Join(", ", maps.Select(map => map.Number).Distinct().Select(number => number.ToString(CultureInfo.InvariantCulture)));

    private string PhaseCaption(CommunityEngine engine, CommunityEventDefinition definition)
    {
        var phase = engine.Phase(definition, DateTime.UtcNow);
        return phase switch
        {
            CommunityEventPhase.Upcoming => Resources.CommunityPhaseUpcoming,
            CommunityEventPhase.Ended => Resources.CommunityPhaseEnded,
            _ => Resources.CommunityPhaseOpen,
        };
    }

    private async Task LoadAsync()
    {
        this._quirksService = this.Services.GetService(typeof(QuirksAndFunAdminService)) as QuirksAndFunAdminService;
        this._effectiveSeason = AdminPanelSeason.Of(this.Services);
        if (this._quirksService is not null && this._quirksService.IsHubEnabled(QuirksAndFunAdminService.PublicItemTrailHubKey))
        {
            this._highlightsListVisible = true;
            this._highlightsListConfig = this._quirksService.LoadPublicItemTrailConfig(this._effectiveSeason);
        }
        else
        {
            this._highlightsListVisible = false;
            this._highlightsListConfig = null;
        }
        this._isLoading = true;
        this._errors.Clear();
        try
        {
            // Straight from the database: the panel's cached game configuration can miss the row the game
            // server added when it first started.
            var (exists, isActive, saved) = await PlugInSettings.ReadStoredAsync<CommunityConfiguration>(this.PersistenceContextProvider, typeof(CommunityPlugIn), default).ConfigureAwait(true);
            this._edit = PlugInSettingsEdit.Of(typeof(CommunityPlugIn), saved, isActive);
            if (!exists)
            {
                this._configuration = null;
                return;
            }

            this._isActive = isActive;
            var configuration = saved ?? new CommunityConfiguration();

            // A copy, so that an unsaved edit doesn't change a cached configuration.
            configuration = JsonSerializer.Deserialize<CommunityConfiguration>(JsonSerializer.Serialize(configuration)) ?? new CommunityConfiguration();
            this._configuration = configuration;
            this._events.Clear();
            this._events.AddRange(configuration.Events.Select(e => new EventRow(e, this._nextKey++)));
            this._dropItemsText = string.Join("; ", configuration.Drops.Items);
            this._dropMapsText = string.Join(", ", configuration.Drops.Maps);
            this._engine = HNMO.Interfaces.HnmoSeasonInstance.IsStandaloneSharedHostEnabled() ? null : new CommunityEngine(configuration, CommunityStore.Open(configuration.FileName));
            this._words = await GameWords.LoadAsync(this.ConfigurationSource).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error loading the community configuration."));
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private void AddEvent()
    {
        var number = this._events.Count + 1;
        var id = $"event{number}";
        while (this._events.Any(e => string.Equals(e.Definition.Id, id, StringComparison.OrdinalIgnoreCase)))
        {
            id = $"event{++number}";
        }

        var start = this._engine?.ToLocal(DateTime.UtcNow).Date ?? HNMO.Interfaces.HostSettings.ConvertFromUtc(DateTime.UtcNow).Date;
        this._events.Add(new EventRow(
            new CommunityEventDefinition
            {
                Id = id,
                TitleEn = "Community event",
                TitleVi = "Sự kiện cộng đồng",
                Start = start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                End = start.AddDays(7).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            },
            this._nextKey++) { IsNew = true });
    }

    private void RemoveEvent(EventRow row) => this._events.Remove(row);

    private void DecideZalo(string login, bool approve)
    {
        if (this._engine is not { } engine)
        {
            return;
        }

        if (engine.DecideZalo(login, approve, DateTime.UtcNow))
        {
            this.SaveStore(engine);
            this.Logger.LogInformation("The Zalo claim of {Login} was {Decision}.", login, approve ? "approved" : "rejected");
            this.ToastService.ShowSuccess(approve ? string.Format(Resources.CommunityZaloApproved, login) : string.Format(Resources.CommunityZaloRejected, login));
        }
    }

    private void RemoveHighlight(CommunityHighlight highlight)
    {
        if (this._engine is { } engine && engine.RemoveHighlight(highlight.AtUtc, highlight.TextEn))
        {
            this.SaveStore(engine);
        }
    }

    private void SaveStore(CommunityEngine engine)
    {
        lock (engine.Store.Lock)
        {
            engine.Store.SaveIfChanged();
        }
    }

    private async Task SaveAsync()
    {
        if (this._configuration is not { } configuration)
        {
            return;
        }

        this._errors.Clear();
        this._errors.AddRange(Apply(configuration, this._events.Select(r => (r.Definition, r.WinnersText, r.Items.ItemsText)).ToList(), this._dropItemsText, this._dropMapsText));
        if (this._errors.Count > 0)
        {
            return;
        }

        this._isSaving = true;
        try
        {
            await this._edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, configuration, this._isActive).ConfigureAwait(true);
            if (this._highlightsListVisible && this._quirksService is not null && this._highlightsListConfig is not null)
            {
                if (!this._quirksService.TrySavePublicItemTrail(this._highlightsListConfig, this._effectiveSeason, this.IsVietnamese, out var listError))
                {
                    var message = string.IsNullOrWhiteSpace(listError)
                        ? (this.IsVietnamese ? "Không lưu được cài đặt Nổi bật gần đây." : "Could not save the Recent highlights settings.")
                        : listError;
                    this._errors.Add(message);
                    this.ToastService.ShowError(message);
                    return;
                }
            }

            this.Logger.LogInformation("Saved the community configuration: {Events} events, active: {Active}.", configuration.Events.Count, this._isActive);
            this.ToastService.ShowSuccess(Resources.CommunitySaved);
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error saving the community configuration."));
        }
        finally
        {
            this._isSaving = false;
        }
    }

    /// <summary>
    /// An event being edited, with its winners and the items of its reward as text.
    /// </summary>
    private sealed class EventRow
    {
        public EventRow(CommunityEventDefinition definition, int key)
        {
            this.Definition = definition;
            this.Key = key;
            this.WinnersText = string.Join(", ", definition.Winners);
            this.Items.ItemsText = MissionConfigurationText.FormatItems(definition.Reward.Items);
        }

        public CommunityEventDefinition Definition { get; }

        public int Key { get; }

        public string WinnersText { get; set; }

        public MissionRewardText Items { get; } = new();

        /// <summary>Gets a value indicating whether it was added just now, so that it stands open.</summary>
        public bool IsNew { get; init; }
    }
}
