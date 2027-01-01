// <copyright file="EventScheduleBook.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.EasyForm;

using System.Globalization;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.MiniGames.Doppelganger;
using HNMO.GameLogic.MiniGames.ImperialGuardian;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameLogic.Raklion;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.GamePictures;

/// <summary>
/// All events with daily times, read from the plug-ins which start them. Saving writes only the plug-ins which were changed.
/// </summary>
/// <param name="persistence">The persistence context provider.</param>
/// <param name="game">The game data of the season; without it every event is listed.</param>
/// <param name="hostZone">The time zone of the host.</param>
/// <param name="gameSource">Optional game data source for resolving object references in plug-in defaults.</param>
public sealed class EventScheduleBook(IPersistenceContextProvider persistence, GameConfiguration? game, string hostZone, IDataSource<GameConfiguration>? gameSource = null)
{
    private const short LorenMap = 30;

    private readonly List<Source> _sources = [];
    private List<PlugInConfiguration>? _rows;

    /// <summary>Gets an <see cref="AsyncLocal{T}"/> override for hiding extra prizes in Arena unit tests.</summary>
    internal static AsyncLocal<bool?> IsArenaForTests { get; } = new();

    /// <summary>Gets an <see cref="AsyncLocal{T}"/> override for hiding Season 6-only exchanges in Classic unit tests.</summary>
    internal static AsyncLocal<bool?> IsClassicForTests { get; } = new();

    /// <summary>Gets a value indicating whether extra prize UI must be hidden (Arena rules).</summary>
    public static bool HideExtraPrizes => ArenaRules.Active || IsArenaForTests.Value == true;

    /// <summary>Gets a value indicating whether Season 6-only exchanges (Cherry Blossom, Lucky Coin) must be hidden (Classic or Arena).</summary>
    public static bool HideSeasonSixOnlyExchanges => HNMO.Interfaces.HnmoSeasonInstance.IsClassic || IsClassicForTests.Value == true || HideExtraPrizes;

    /// <summary>Gets the events with daily times this season has, and those which are on.</summary>
    public List<EventSchedule> Events { get; } = [];

    /// <summary>Gets the mini-game events without daily times (ticket or NPC entry).</summary>
    public List<EventSchedule> OtherEvents { get; } = [];

    /// <summary>Gets the game data of the season.</summary>
    public GameConfiguration? Game => game;

    /// <summary>Gets a value indicating whether something is changed and not saved.</summary>
    public bool IsChanged => this._sources.Any(source => source.IsChanged);

    /// <summary>Gets a value indicating whether other values of the saved plug-ins were changed elsewhere, so the page has to read them again.</summary>
    public bool HasOtherChanges { get; private set; }

    /// <summary>Reads the events.</summary>
    /// <returns>The task.</returns>
    public async Task LoadAsync()
    {
        await this.AddMiniGameAsync(typeof(BloodCastleStartPlugIn), MiniGameType.BloodCastle, (13, 18), BloodCastleStartConfiguration.Default, hasWinnerChoice: true).ConfigureAwait(false);
        await this.AddMiniGameAsync(typeof(DevilSquareStartPlugIn), MiniGameType.DevilSquare, (14, 19), DevilSquareStartConfiguration.Default, hasWinnerChoice: true).ConfigureAwait(false);
        await this.AddMiniGameAsync(typeof(ChaosCastleStartPlugIn), MiniGameType.ChaosCastle, (13, 29), ChaosCastleStartConfiguration.Default, hasWinnerChoice: true).ConfigureAwait(false);
        await this.AddMiniGameAsync(typeof(IllusionTempleStartPlugIn), MiniGameType.IllusionTemple, (13, 51), IllusionTempleStartConfiguration.Default, hasWinnerChoice: true).ConfigureAwait(false);
        await this.AddMiniGameAsync(typeof(KanturuStartPlugIn), MiniGameType.Kanturu, (13, 38), KanturuStartConfiguration.Default, hasWinnerChoice: false).ConfigureAwait(false);
        await this.AddNoScheduleMiniGameAsync(
            typeof(DoppelgangerFeaturePlugIn),
            MiniGameType.Doppelganger,
            EventText.L("Doppelganger", "Doppelganger"),
            (14, 111),
            () => game is not null ? DoppelgangerEventDefinition.CreateDefault(game) : new DoppelgangerEventDefinition(),
            settings => settings.ExtraPrize,
            useReferencesWhenNew: true).ConfigureAwait(false);
        await this.AddNoScheduleMiniGameAsync(
            typeof(ImperialGuardianFeaturePlugIn),
            MiniGameType.ImperialGuardian,
            EventText.L("Imperial Guardian", "Hộ Vệ Hoàng Gia (Imperial Guardian)"),
            (14, 102),
            static () => new ImperialGuardianEventDefinition(),
            settings => settings.ExtraPrize,
            useReferencesWhenNew: false).ConfigureAwait(false);
        await this.AddCrywolfAsync().ConfigureAwait(false);
        await this.AddRaklionAsync().ConfigureAwait(false);
        await this.AddInvasionAsync(typeof(GoldenInvasionPlugIn), InvasionConfigurationDefaults.Golden).ConfigureAwait(false);
        await this.AddInvasionAsync(typeof(RedDragonInvasionPlugIn), InvasionConfigurationDefaults.RedDragon).ConfigureAwait(false);
        await this.AddInvasionAsync(typeof(WhiteWizardInvasionPlugIn), InvasionConfigurationDefaults.WhiteWizard).ConfigureAwait(false);
        await this.AddInvasionAsync(typeof(RabbitInvasionPlugIn), InvasionConfigurationDefaults.Rabbits).ConfigureAwait(false);
        await this.AddInvasionAsync(typeof(SnowmanInvasionPlugIn), InvasionConfigurationDefaults.Snowmen).ConfigureAwait(false);
        await this.AddInvasionAsync(typeof(FindTheGmInvasionPlugIn), new FindTheGmConfiguration()).ConfigureAwait(false);
        await this.AddSeasonSixAsync().ConfigureAwait(false);
        await this.AddSeasonNineAsync().ConfigureAwait(false);
        await this.AddWorldBossesAsync().ConfigureAwait(false);
    }

    /// <summary>Saves the plug-ins which were changed, each like its own page does.</summary>
    /// <param name="operations">The operations which check the rights and write the activity log.</param>
    /// <returns>How many plug-ins were saved.</returns>
    /// <exception cref="AdminOperationException">A value which was changed here was changed elsewhere as well; everything else is saved.</exception>
    public async Task<int> SaveAsync(PluginWriteOperations operations)
    {
        var saved = 0;
        var refused = new List<string>();
        foreach (var source in this._sources.Where(source => source.IsChanged).ToList())
        {
            var result = await source.SaveAsync(persistence, operations).ConfigureAwait(false);
            this.HasOtherChanges |= result == PlugInSettingsSaveResult.SavedWithOtherChanges;
            if (result != PlugInSettingsSaveResult.Refused)
            {
                saved++;
            }
            else
            {
                refused.Add(source.Name);
            }
        }

        if (refused.Count > 0)
        {
            throw new AdminOperationException(string.Format(
                EventText.L(
                    "Not saved: {0}. The same settings were changed somewhere else after you opened this page. Your input is still here; note it down, then open the page again to see the new values. All your other changes are saved.",
                    "Chưa lưu: {0}. Cùng cài đặt này đã được đổi ở nơi khác sau khi bạn mở trang. Nội dung bạn nhập vẫn còn ở đây; hãy ghi lại rồi mở lại trang để xem giá trị mới. Các thay đổi khác của bạn đã được lưu."),
                EventText.And(refused)));
        }

        return saved;
    }

    private static string? Zone(string? timeZone, string hostZone) =>
        string.IsNullOrWhiteSpace(timeZone) || string.Equals(timeZone.Trim(), hostZone, StringComparison.OrdinalIgnoreCase) ? null : timeZone.Trim();

    private bool Has(GamePictureKind kind, int number) => game is null || GameObjectChoice.Find(game, kind, 0, number) is not null;

    private bool HasActive(GamePictureKind kind, int number) => game is null || GameObjectChoice.Find(game, kind, 0, number)?.IsActive == true;

    private void Add(EventSchedule schedule, bool isInSeason)
    {
        // An event of another season is only shown when it's on, so that it can be turned off.
        if (isInSeason || schedule.Switch.IsOn)
        {
            this.Events.Add(schedule);
        }
    }

    private async Task<(Source Source, T Settings)> ReadAsync<T>(Type plugIn, T defaults, bool isOnWithoutRow, ReferenceHandler? references = null)
        where T : class
    {
        if (this._rows is null)
        {
            using var context = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false);
            this._rows = (await context.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).ToList();
        }

        var row = this._rows.FirstOrDefault(entry => entry.TypeId == plugIn.GUID);
        var hasStored = !string.IsNullOrWhiteSpace(row?.CustomConfiguration);
        var effectiveReferences = !hasStored ? references : null;
        var settings = PlugInSettings.Parse<T>(row?.CustomConfiguration) ?? defaults;
        Func<PlugInConfiguration, object?> parser = effectiveReferences is null
            ? entry => PlugInSettings.Parse<T>(entry.CustomConfiguration)
            : entry => entry.GetConfiguration<T>(effectiveReferences) ?? PlugInSettings.Parse<T>(entry.CustomConfiguration);
        var source = new Source(new PlugInSettingsEdit(plugIn, settings, parser, hasStored, row?.IsActive ?? isOnWithoutRow, effectiveReferences), settings, row?.IsActive ?? isOnWithoutRow);
        this._sources.Add(source);
        return (source, settings);
    }

    private async Task AddMiniGameAsync<T>(Type plugIn, MiniGameType type, (int Group, int Number) picture, T defaults, bool hasWinnerChoice)
        where T : MiniGameStartConfiguration
    {
        var (source, settings) = await this.ReadAsync(plugIn, defaults, true).ConfigureAwait(false);
        var texts = TimetableSourceCollector.FromMiniGame(type, settings, null);
        source.Name = EventText.L(texts.NameEn, texts.NameVi);
        var rounds = game?.MiniGameDefinitions.Where(definition => definition.Type == type).ToList();
        var length = rounds is { Count: > 0 } ? rounds.Max(definition => definition.GameDuration) : settings.TaskDuration;
        var isInSeason = rounds is null || rounds.Any(definition => definition.IsActive);
        this.Add(
            new EventSchedule
            {
                Id = texts.Id,
                Title = EventText.L(texts.NameEn, texts.NameVi),
                Picture = (GamePictureKind.Item, picture.Group, picture.Number),
                Switch = source.OnlySwitch(),
                Times = source.TimesOf(settings),
                Minutes = () => (int)Math.Round(length.TotalMinutes),
                Page = "plugins",
                WinnerPrize = (settings as IllusionTempleStartConfiguration)?.WinnerPrize,
                ExtraPrize = HideExtraPrizes ? null : settings.ExtraPrize,
                HasWinnerChoice = hasWinnerChoice,
            },
            isInSeason);
    }

    private async Task AddNoScheduleMiniGameAsync<T>(
        Type plugIn,
        MiniGameType type,
        string title,
        (int Group, int Number) picture,
        Func<T> createDefault,
        Func<T, ExtraEventPrize> extraPrizeSelector,
        bool useReferencesWhenNew)
        where T : class
    {
        var rounds = game?.MiniGameDefinitions.Where(definition => definition.Type == type).ToList();
        var isInSeason = rounds is null ? gameSource is not null : rounds.Any(definition => definition.IsActive);
        var isOnWithoutRow = !typeof(IDisabledByDefault).IsAssignableFrom(plugIn) && rounds is { Count: > 0 } && rounds.Any(definition => definition.IsActive);
        var references = useReferencesWhenNew && gameSource is not null ? new ByDataSourceReferenceHandler(gameSource) : null;
        var (source, settings) = await this.ReadAsync(plugIn, createDefault(), isOnWithoutRow, references).ConfigureAwait(false);
        source.Name = title;
        var length = rounds is { Count: > 0 } ? rounds.Max(definition => definition.GameDuration) : TimeSpan.FromMinutes(10);
        var schedule = new EventSchedule
        {
            Id = $"event-{type.ToString().ToLowerInvariant()}",
            Title = title,
            Picture = (GamePictureKind.Item, picture.Group, picture.Number),
            Switch = source.OnlySwitch(),
            Times = [],
            Minutes = () => (int)Math.Round(length.TotalMinutes),
            Page = "plugins",
            ExtraPrize = HideExtraPrizes ? null : extraPrizeSelector(settings),
            HasWinnerChoice = false,
            ScheduleDetailOverride = EventText.L(
                "Entered via ticket or NPC — no fixed daily times.",
                "Vào bằng vé hoặc NPC — không có giờ cố định hằng ngày."),
        };

        if (isInSeason || schedule.Switch.IsOn)
        {
            this.OtherEvents.Add(schedule);
        }
    }

    private async Task AddCrywolfAsync()
    {
        var hasCrywolf = this.HasActive(GamePictureKind.Map, 34);
        var (source, settings) = await this.ReadAsync(typeof(CrywolfPlugIn), new CrywolfEventDefinition(), hasCrywolf).ConfigureAwait(false);
        var title = EventText.L("Crywolf Event", "Sự kiện Crywolf");
        source.Name = title;
        var stored = settings.StartTimes.ToList();
        var times = stored.Select(Text).ToList();
        var known = stored.GroupBy(Text).ToDictionary(group => group.Key, group => group.First());
        source.OnChange(
            times,
            () => settings.StartTimes = times.Select(text => known.TryGetValue(text, out var time) ? time : EventText.ParseTime(text)).OfType<TimeOnly>().Distinct().Order().ToList(),
            () => settings.StartTimes = stored);
        this.Add(
            new EventSchedule
            {
                Id = "event-crywolf",
                Title = title,
                Picture = (GamePictureKind.Monster, 0, 349),
                Switch = source.OnlySwitch(),
                Times = times,
                RunsOn = day => settings.StartDays.Contains(day),
                Minutes = () => (int)Math.Round(settings.BattleDuration.TotalMinutes),
                Page = "plugins",
                ExtraPrize = HideExtraPrizes ? null : settings.ExtraPrize,
                HasWinnerChoice = true,
            },
            this.HasActive(GamePictureKind.Map, settings.MapNumber));
    }

    private async Task AddRaklionAsync()
    {
        var hasHatchery = this.HasActive(GamePictureKind.Map, 58) && this.HasActive(GamePictureKind.Monster, 459);
        var (source, settings) = await this.ReadAsync(typeof(RaklionPlugIn), new RaklionEventDefinition(), hasHatchery).ConfigureAwait(false);
        var title = EventText.L("Raklion Event", "Sự kiện Raklion");
        source.Name = title;
        var isInSeason = this.HasActive(GamePictureKind.Map, settings.HatcheryMapNumber) && this.HasActive(GamePictureKind.Monster, 459);
        var schedule = new EventSchedule
        {
            Id = "event-raklion",
            Title = title,
            Picture = (GamePictureKind.Monster, 0, 459),
            Switch = source.OnlySwitch(),
            Times = [],
            Minutes = () => (int)Math.Round(settings.HatcheryOpenDelay.TotalMinutes),
            Page = "plugins",
            ExtraPrize = HideExtraPrizes ? null : settings.ExtraPrize,
            HasWinnerChoice = true,
            ScheduleDetailOverride = EventText.L(
                "Entered through Raklion Hatchery gate — opens on its own cycle.",
                "Vào qua cổng Hang Nhện Raklion — tự mở theo chu kỳ riêng."),
        };

        if (isInSeason || schedule.Switch.IsOn)
        {
            this.OtherEvents.Add(schedule);
        }
    }

    private async Task AddInvasionAsync<T>(Type plugIn, T defaults)
        where T : PeriodicInvasionConfiguration
    {
        var (source, settings) = await this.ReadAsync(plugIn, defaults, !typeof(IDisabledByDefault).IsAssignableFrom(plugIn)).ConfigureAwait(false);
        var texts = TimetableSourceCollector.FromInvasion(plugIn, settings, null);
        source.Name = EventText.L(texts.NameEn, texts.NameVi);
        var number = settings.Mobs.FirstOrDefault()?.MonsterId ?? 0;
        var isFindGm = settings is FindTheGmConfiguration;
        this.Add(
            new EventSchedule
            {
                Id = texts.Id,
                Title = EventText.L(texts.NameEn, texts.NameVi),
                Picture = isFindGm ? (GamePictureKind.Item, 14, 52) : (GamePictureKind.Monster, 0, number),
                Switch = source.OnlySwitch(),
                Times = source.TimesOf(settings),
                Minutes = () => (int)Math.Round(settings.TaskDuration.TotalMinutes),
                SetMinutes = minutes => settings.TaskDuration = TimeSpan.FromMinutes(minutes),
                FindTheGm = settings as FindTheGmConfiguration,
                InvasionMobs = isFindGm ? null : settings.Mobs,
                ExtraPrize = HideExtraPrizes ? null : settings.ExtraPrize,
                HasWinnerChoice = false,
                FixedRecipient = isFindGm ? ExtraPrizeFixedRecipient.Winner : ExtraPrizeFixedRecipient.BossKiller,
            },
            settings.Mobs.Any(mob => this.Has(GamePictureKind.Monster, mob.MonsterId)));
    }

    private async Task AddSeasonSixAsync()
    {
        var (source, settings) = await this.ReadAsync(typeof(S6EventsPlugIn), new S6EventsConfiguration(), false).ConfigureAwait(false);
        source.Name = EventText.L("Season 6 events", "Sự kiện Season 6");
        var switches = source.Switches(() => settings.Enabled, isOn => settings.Enabled = isOn);
        var lms = switches.Add(() => settings.LmsEnabled, isOn => settings.LmsEnabled = isOn);
        var loren = switches.Add(() => settings.LorenDeepEnabled, isOn => settings.LorenDeepEnabled = isOn);

        // The events without a time stay as they are shown on their page, when an event here turns the plug-in on.
        switches.Add(() => settings.CherryBlossomEnabled, isOn => settings.CherryBlossomEnabled = isOn);
        switches.Add(() => settings.LuckyCoinEnabled, isOn => settings.LuckyCoinEnabled = isOn);
        switches.Add(() => settings.XMasEnabled, isOn => settings.XMasEnabled = isOn);
        switches.Add(() => settings.MiningEnabled, isOn => settings.MiningEnabled = isOn);
        switches.Add(() => settings.MuRummyEnabled, isOn => settings.MuRummyEnabled = isOn);

        this.Add(
            new EventSchedule
            {
                Id = "event-lms",
                Title = EventText.L("Last Man Standing", "Chiến Trường Sinh Tử"),
                Picture = (GamePictureKind.Item, 0, 16),
                Switch = lms,
                Times = settings.LmsDailyTimes,
                Minutes = () => settings.LmsRegistrationMinutes + settings.LmsDurationMinutes,
                OtherZone = Zone(settings.TimeZone, hostZone),
                Page = "s6-events",
                ExtraPrize = HideExtraPrizes ? null : settings.LmsExtraPrize,
                HasWinnerChoice = true,
            },
            true);
        this.Add(
            new EventSchedule
            {
                Id = "event-lorendeep",
                Title = EventText.L("Loren Deep Assault", "Quái Xâm Lăng Loren Deep"),
                Picture = (GamePictureKind.Item, 14, 21),
                Switch = loren,
                Times = settings.LorenDeepDailyTimes,
                Minutes = () => settings.LorenDeepDurationMinutes,
                OtherZone = Zone(settings.TimeZone, hostZone),
                Page = "s6-events",
                ExtraPrize = HideExtraPrizes ? null : settings.LorenDeepExtraPrize,
                HasWinnerChoice = false,
                FixedRecipient = ExtraPrizeFixedRecipient.BossKiller,
            },
            this.Has(GamePictureKind.Map, LorenMap));
    }

    private async Task AddSeasonNineAsync()
    {
        var (source, settings) = await this.ReadAsync(typeof(SeasonNineEventsPlugIn), new SeasonNineEventsConfiguration(), false).ConfigureAwait(false);
        if (settings.SeasonNineOnly && !HnmoSeasonInstance.IsSeasonNine)
        {
            return;
        }

        source.Name = EventText.L("Season 9 events", "Sự kiện Season 9");
        var switches = source.Switches(() => settings.Enabled, isOn => settings.Enabled = isOn);
        var zone = Zone(settings.TimeZone, hostZone);
        void AddEvent(
            string id,
            string title,
            (GamePictureKind Kind, int Group, int Number) picture,
            EventSwitch item,
            List<string> times,
            Func<int> minutes,
            Func<DayOfWeek, bool>? days = null,
            ExtraEventPrize? extraPrize = null,
            bool hasWinnerChoice = true,
            ExtraPrizeFixedRecipient fixedRecipient = ExtraPrizeFixedRecipient.AllFinishers) =>
            this.Add(
                new EventSchedule
                {
                    Id = id,
                    Title = title,
                    Picture = picture,
                    Switch = item,
                    Times = times,
                    Minutes = minutes,
                    RunsOn = days ?? (_ => true),
                    OtherZone = zone,
                    Page = "s9-events",
                    ExtraPrize = HideExtraPrizes ? null : extraPrize,
                    HasWinnerChoice = hasWinnerChoice,
                    FixedRecipient = fixedRecipient,
                },
                picture.Kind != GamePictureKind.Monster || this.Has(picture.Kind, picture.Number));

        AddEvent(
            "event-s9-acheron",
            EventText.L("Acheron Guardian", "Hộ Vệ Acheron"),
            (GamePictureKind.Monster, 0, SeasonNineEventsEngine.AcheronGuardianMonsterIds[0]),
            switches.Add(() => settings.AcheronGuardianEnabled, isOn => settings.AcheronGuardianEnabled = isOn),
            settings.AcheronGuardianDailyTimes,
            () => settings.AcheronGuardianDurationMinutes,
            day => SeasonNineEventsEngine.IsDayAllowed(settings.AcheronGuardianActiveDays, day),
            settings.AcheronGuardianExtraPrize,
            hasWinnerChoice: false,
            fixedRecipient: ExtraPrizeFixedRecipient.AllFinishers);
        AddEvent(
            "event-s9-arca",
            EventText.L("Arca Battle", "Chiến Trường Arca"),
            (GamePictureKind.Monster, 0, SeasonNineEventsEngine.ArcaBattleMonsterIds[0]),
            switches.Add(() => settings.ArcaBattleEnabled, isOn => settings.ArcaBattleEnabled = isOn),
            settings.ArcaBattleDailyTimes,
            () => settings.ArcaBattleDurationMinutes,
            day => SeasonNineEventsEngine.IsDayAllowed(settings.ArcaBattleActiveDays, day),
            settings.ArcaBattleExtraPrize,
            hasWinnerChoice: true);
        AddEvent(
            "event-s9-ccs",
            EventText.L("Chaos Castle Survival", "Hỗn Nguyên Lâu Sinh Tồn"),
            (GamePictureKind.Monster, 0, SeasonNineEventsEngine.ChaosCastleSurvivalMonsterIds[0]),
            switches.Add(() => settings.ChaosCastleSurvivalEnabled, isOn => settings.ChaosCastleSurvivalEnabled = isOn),
            settings.ChaosCastleSurvivalDailyTimes,
            () => settings.ChaosCastleSurvivalDurationMinutes,
            extraPrize: settings.ChaosCastleSurvivalExtraPrize,
            hasWinnerChoice: true);
        AddEvent(
            "event-s9-tsquare",
            EventText.L("Tormented Square", "Quảng Trường Đau Khổ"),
            (GamePictureKind.Item, 14, 19),
            switches.Add(() => settings.TormentedSquareEnabled, isOn => settings.TormentedSquareEnabled = isOn),
            settings.TormentedSquareDailyTimes,
            () => Math.Max(5, settings.TormentedSquareRoundMinutes * Math.Max(1, settings.TormentedSquareRoundsCount)),
            extraPrize: settings.TormentedSquareExtraPrize,
            hasWinnerChoice: true);
        switches.Add(() => settings.UrukMountainBossGuardsEnabled, isOn => settings.UrukMountainBossGuardsEnabled = isOn);
        foreach (var entry in settings.Invasions)
        {
            AddEvent(
                "s9-" + entry.Id,
                EventText.L(entry.NameEn, string.IsNullOrWhiteSpace(entry.NameVi) ? entry.NameEn : entry.NameVi),
                (GamePictureKind.Monster, 0, entry.MonsterNumber),
                switches.Add(() => entry.Enabled, isOn => entry.Enabled = isOn, (() => settings.InvasionManagerEnabled, isOn => settings.InvasionManagerEnabled = isOn)),
                entry.DailyTimes,
                () => entry.DurationMinutes,
                day => entry.DayOfWeek < 0 || entry.DayOfWeek == (int)day,
                entry.ExtraPrize,
                hasWinnerChoice: false,
                fixedRecipient: ExtraPrizeFixedRecipient.BossKiller);
        }
    }

    private async Task AddWorldBossesAsync()
    {
        var (source, settings) = await this.ReadAsync(typeof(WorldBossesPlugIn), new WorldBossesConfiguration(), false).ConfigureAwait(false);
        source.Name = EventText.L("World bosses", "Boss thế giới");
        var switches = source.Switches();
        foreach (var boss in settings.Bosses)
        {
            var isFixed = boss.ScheduleKind == WorldBossScheduleKind.FixedTimes;
            var times = WorldBossSchedule.TimesOfDay(boss).Select(Text).ToList();
            if (isFixed)
            {
                // A text the game can't read shows no time; it stays as it is until the host enters one.
                var stored = boss.FixedTimes;
                source.OnChange(times, () => boss.FixedTimes = string.Join(", ", times.Order()), () => boss.FixedTimes = stored);
            }

            this.Add(
                new EventSchedule
                {
                    Id = "boss-" + boss.Id,
                    Title = EventText.L(boss.NameEn, string.IsNullOrWhiteSpace(boss.NameVi) ? boss.NameEn : boss.NameVi),
                    Picture = (GamePictureKind.Monster, 0, boss.MonsterNumber),
                    Switch = switches.Add(() => boss.Enabled, isOn => boss.Enabled = isOn),
                    Times = times,
                    Minutes = () => boss.DespawnMinutes,
                    RunsOn = day => boss.Days is not { Count: > 0 } || boss.Days.Contains(day),
                    FixedReason = isFixed ? null : string.Format(EventText.L("It comes every {0} hours, so single times can't be moved.", "Boss xuất hiện mỗi {0} giờ nên không dời từng giờ được."), boss.EveryHours),
                    Page = "world-bosses-rankings",
                    ExtraPrize = HideExtraPrizes ? null : boss.ExtraPrize,
                    HasWinnerChoice = true,
                },
                this.Has(GamePictureKind.Monster, boss.MonsterNumber));
        }
    }

    private static string Text(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>One plug-in whose settings hold times.</summary>
    private sealed class Source
    {
        private readonly PlugInSettingsEdit _edit;
        private readonly object _settings;
        private readonly List<Action> _changes = [];
        private EventSwitches? _switches;
        private bool _isActive;

        public Source(PlugInSettingsEdit edit, object settings, bool isActive)
        {
            this._edit = edit;
            this._settings = settings;
            this._isActive = isActive;
        }

        /// <summary>Gets or sets what the host knows it as.</summary>
        public string Name { get; set; } = string.Empty;

        public bool IsChanged
        {
            get
            {
                this._changes.ForEach(change => change());
                return this._switches?.IsChanged is true || this._edit.IsChanged(this._settings, this._isActive);
            }
        }

        public EventSwitches Switches(params (Func<bool> Get, Action<bool> Set)[] masters) =>
            this._switches = new EventSwitches([(() => this._isActive, isOn => this._isActive = isOn), .. masters]);

        public EventSwitches Switches(Func<bool> get, Action<bool> set) => this.Switches([(get, set)]);

        public EventSwitch OnlySwitch()
        {
            this._switches = new EventSwitches();
            return this._switches.Add(() => this._isActive, isOn => this._isActive = isOn);
        }

        /// <summary>The times of a list, which are only written back when they differ, so seconds and the order stay.</summary>
        public List<string> TimesOf(PeriodicTaskConfiguration settings)
        {
            var stored = settings.Timetable.ToList();
            var times = stored.Select(Text).ToList();
            var known = stored.GroupBy(Text).ToDictionary(group => group.Key, group => group.First());
            this.OnChange(times, () => settings.Timetable = times.Select(text => known.TryGetValue(text, out var time) ? time : EventText.ParseTime(text)).OfType<TimeOnly>().Distinct().Order().ToList(), () => settings.Timetable = stored);
            return times;
        }

        public void OnChange(List<string> times, Action store, Action restore)
        {
            var before = times.ToList();
            this._changes.Add(() =>
            {
                if (!times.SequenceEqual(before))
                {
                    store();
                }
                else
                {
                    restore();
                }
            });
        }

        /// <summary>Saves the changed values.</summary>
        /// <param name="persistence">Reads what is stored right now.</param>
        /// <param name="operations">The operations which write.</param>
        /// <returns>The result.</returns>
        public async Task<PlugInSettingsSaveResult> SaveAsync(IPersistenceContextProvider persistence, PluginWriteOperations operations)
        {
            this._switches?.Apply();
            PlugInSettingsSaveResult result;
            try
            {
                this._changes.ForEach(change => change());
                result = await this._edit.TrySaveAsync(persistence, operations, this._settings, this._isActive).ConfigureAwait(false);
            }
            catch
            {
                // Nothing was saved, so the next try has to start from the stored switches again.
                this._switches?.TakeBack();
                throw;
            }

            if (result == PlugInSettingsSaveResult.Refused)
            {
                this._switches?.TakeBack();
            }
            else
            {
                this._switches?.Saved();
            }

            return result;
        }
    }
}
