// <copyright file="EventScheduleBook.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.EasyForm;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.GameLogic.PlugIns.WorldBosses;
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
public sealed class EventScheduleBook(IPersistenceContextProvider persistence, GameConfiguration? game, string hostZone)
{
    private const short LorenMap = 30;

    private readonly List<Source> _sources = [];
    private List<PlugInConfiguration>? _rows;

    /// <summary>Gets the events this season has, and those which are on.</summary>
    public List<EventSchedule> Events { get; } = [];

    /// <summary>Gets a value indicating whether something is changed and not saved.</summary>
    public bool IsChanged => this._sources.Any(source => source.IsChanged);

    /// <summary>Reads the events.</summary>
    /// <returns>The task.</returns>
    public async Task LoadAsync()
    {
        await this.AddMiniGameAsync(typeof(BloodCastleStartPlugIn), MiniGameType.BloodCastle, (13, 18), BloodCastleStartConfiguration.Default).ConfigureAwait(false);
        await this.AddMiniGameAsync(typeof(DevilSquareStartPlugIn), MiniGameType.DevilSquare, (14, 19), DevilSquareStartConfiguration.Default).ConfigureAwait(false);
        await this.AddMiniGameAsync(typeof(ChaosCastleStartPlugIn), MiniGameType.ChaosCastle, (13, 29), ChaosCastleStartConfiguration.Default).ConfigureAwait(false);
        await this.AddMiniGameAsync(typeof(IllusionTempleStartPlugIn), MiniGameType.IllusionTemple, (13, 51), IllusionTempleStartConfiguration.Default).ConfigureAwait(false);
        await this.AddMiniGameAsync(typeof(KanturuStartPlugIn), MiniGameType.Kanturu, (13, 38), KanturuStartConfiguration.Default).ConfigureAwait(false);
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
    public async Task<int> SaveAsync(PluginWriteOperations operations)
    {
        var saved = 0;
        foreach (var source in this._sources.Where(source => source.IsChanged).ToList())
        {
            await source.SaveAsync(operations).ConfigureAwait(false);
            saved++;
        }

        return saved;
    }

    private static string? Zone(string? timeZone, string hostZone) =>
        string.IsNullOrWhiteSpace(timeZone) || string.Equals(timeZone.Trim(), hostZone, StringComparison.OrdinalIgnoreCase) ? null : timeZone.Trim();

    private bool Has(GamePictureKind kind, int number) => game is null || GameObjectChoice.Find(game, kind, 0, number) is not null;

    private void Add(EventSchedule schedule, bool isInSeason)
    {
        // An event of another season is only shown when it's on, so that it can be turned off.
        if (isInSeason || schedule.Switch.IsOn)
        {
            this.Events.Add(schedule);
        }
    }

    private async Task<(Source Source, T Settings)> ReadAsync<T>(Type plugIn, T defaults, bool isOnWithoutRow)
        where T : class
    {
        if (this._rows is null)
        {
            using var context = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false);
            this._rows = (await context.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).ToList();
        }

        var row = this._rows.FirstOrDefault(entry => entry.TypeId == plugIn.GUID);
        var settings = PlugInSettings.Parse<T>(row?.CustomConfiguration) ?? defaults;
        var source = new Source(plugIn, settings, row?.CustomConfiguration, row?.IsActive ?? isOnWithoutRow);
        this._sources.Add(source);
        return (source, settings);
    }

    private async Task AddMiniGameAsync<T>(Type plugIn, MiniGameType type, (int Group, int Number) picture, T defaults)
        where T : PeriodicTaskConfiguration
    {
        var (source, settings) = await this.ReadAsync(plugIn, defaults, true).ConfigureAwait(false);
        var texts = TimetableSourceCollector.FromMiniGame(type, settings, null);
        var rounds = game?.MiniGameDefinitions.Where(definition => definition.Type == type).ToList();
        var length = rounds is { Count: > 0 } ? rounds.Max(definition => definition.GameDuration) : settings.TaskDuration;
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
            },
            rounds is not { Count: 0 });
    }

    private async Task AddInvasionAsync<T>(Type plugIn, T defaults)
        where T : PeriodicInvasionConfiguration
    {
        var (source, settings) = await this.ReadAsync(plugIn, defaults, !typeof(IDisabledByDefault).IsAssignableFrom(plugIn)).ConfigureAwait(false);
        var texts = TimetableSourceCollector.FromInvasion(plugIn, settings, null);
        var number = settings.Mobs.FirstOrDefault()?.MonsterId ?? 0;
        this.Add(
            new EventSchedule
            {
                Id = texts.Id,
                Title = EventText.L(texts.NameEn, texts.NameVi),
                Picture = settings is FindTheGmConfiguration ? (GamePictureKind.Item, 14, 52) : (GamePictureKind.Monster, 0, number),
                Switch = source.OnlySwitch(),
                Times = source.TimesOf(settings),
                Minutes = () => (int)Math.Round(settings.TaskDuration.TotalMinutes),
                SetMinutes = minutes => settings.TaskDuration = TimeSpan.FromMinutes(minutes),
                FindTheGm = settings as FindTheGmConfiguration,
            },
            settings.Mobs.Any(mob => this.Has(GamePictureKind.Monster, mob.MonsterId)));
    }

    private async Task AddSeasonSixAsync()
    {
        var (source, settings) = await this.ReadAsync(typeof(S6EventsPlugIn), new S6EventsConfiguration(), false).ConfigureAwait(false);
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

        var switches = source.Switches(() => settings.Enabled, isOn => settings.Enabled = isOn);
        var zone = Zone(settings.TimeZone, hostZone);
        void AddEvent(string id, string title, (GamePictureKind Kind, int Group, int Number) picture, EventSwitch item, List<string> times, Func<int> minutes, Func<DayOfWeek, bool>? days = null) =>
            this.Add(
                new EventSchedule { Id = id, Title = title, Picture = picture, Switch = item, Times = times, Minutes = minutes, RunsOn = days ?? (_ => true), OtherZone = zone, Page = "s9-events" },
                picture.Kind != GamePictureKind.Monster || this.Has(picture.Kind, picture.Number));

        AddEvent(
            "event-s9-acheron",
            EventText.L("Acheron Guardian", "Hộ Vệ Acheron"),
            (GamePictureKind.Monster, 0, SeasonNineEventsEngine.AcheronGuardianMonsterIds[0]),
            switches.Add(() => settings.AcheronGuardianEnabled, isOn => settings.AcheronGuardianEnabled = isOn),
            settings.AcheronGuardianDailyTimes,
            () => settings.AcheronGuardianDurationMinutes,
            day => SeasonNineEventsEngine.IsDayAllowed(settings.AcheronGuardianActiveDays, day));
        AddEvent(
            "event-s9-arca",
            EventText.L("Arca Battle", "Chiến Trường Arca"),
            (GamePictureKind.Monster, 0, SeasonNineEventsEngine.ArcaBattleMonsterIds[0]),
            switches.Add(() => settings.ArcaBattleEnabled, isOn => settings.ArcaBattleEnabled = isOn),
            settings.ArcaBattleDailyTimes,
            () => settings.ArcaBattleDurationMinutes,
            day => SeasonNineEventsEngine.IsDayAllowed(settings.ArcaBattleActiveDays, day));
        AddEvent(
            "event-s9-ccs",
            EventText.L("Chaos Castle Survival", "Hỗn Nguyên Lâu Sinh Tồn"),
            (GamePictureKind.Monster, 0, SeasonNineEventsEngine.ChaosCastleSurvivalMonsterIds[0]),
            switches.Add(() => settings.ChaosCastleSurvivalEnabled, isOn => settings.ChaosCastleSurvivalEnabled = isOn),
            settings.ChaosCastleSurvivalDailyTimes,
            () => settings.ChaosCastleSurvivalDurationMinutes);
        AddEvent(
            "event-s9-tsquare",
            EventText.L("Tormented Square", "Quảng Trường Đau Khổ"),
            (GamePictureKind.Item, 14, 19),
            switches.Add(() => settings.TormentedSquareEnabled, isOn => settings.TormentedSquareEnabled = isOn),
            settings.TormentedSquareDailyTimes,
            () => Math.Max(5, settings.TormentedSquareRoundMinutes * Math.Max(1, settings.TormentedSquareRoundsCount)));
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
                day => entry.DayOfWeek < 0 || entry.DayOfWeek == (int)day);
        }
    }

    private async Task AddWorldBossesAsync()
    {
        var (source, settings) = await this.ReadAsync(typeof(WorldBossesPlugIn), new WorldBossesConfiguration(), false).ConfigureAwait(false);
        var switches = source.Switches();
        foreach (var boss in settings.Bosses)
        {
            var isFixed = boss.ScheduleKind == WorldBossScheduleKind.FixedTimes;
            var times = WorldBossSchedule.TimesOfDay(boss).Select(Text).ToList();
            if (isFixed && WorldBossSchedule.TryParseTimes(boss.FixedTimes, out _))
            {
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
                },
                this.Has(GamePictureKind.Monster, boss.MonsterNumber));
        }
    }

    private static string Text(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>One plug-in whose settings hold times.</summary>
    private sealed class Source
    {
        private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

        private readonly Type _plugIn;
        private readonly object _settings;
        private readonly List<Action> _changes = [];
        private EventSwitches? _switches;
        private string? _storedText;
        private JsonObject _read;
        private bool _isActive;
        private bool _wasActive;

        public Source(Type plugIn, object settings, string? storedText, bool isActive)
        {
            this._plugIn = plugIn;
            this._settings = settings;
            this._isActive = this._wasActive = isActive;
            this._storedText = storedText;
            this._read = this.Serialize();
        }

        public bool IsChanged
        {
            get
            {
                this._changes.ForEach(change => change());
                return this._switches?.IsChanged is true || this._isActive != this._wasActive || !JsonNode.DeepEquals(this.Serialize(), this._read);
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

        public async Task SaveAsync(PluginWriteOperations operations)
        {
            this._switches?.Apply();
            this._changes.ForEach(change => change());
            var now = this.Serialize();
            var id = this._plugIn.GUID;
            if (!JsonNode.DeepEquals(now, this._read))
            {
                var json = this.TextToStore(now);
                var preview = await operations.ReplaceFromPanelAsync(id, this._settings, json, false, null, default).ConfigureAwait(false);
                if (preview["confirmationToken"]?.GetValue<string>() is { } token)
                {
                    await operations.ReplaceFromPanelAsync(id, this._settings, json, true, token, default).ConfigureAwait(false);
                }

                this._storedText = json;
                this._read = now;
            }

            if (this._isActive != this._wasActive)
            {
                var preview = await operations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(false);
                if (preview["confirmationToken"]?.GetValue<string>() is { } token)
                {
                    await operations.SetActiveAsync(id, this._isActive, true, token, default).ConfigureAwait(false);
                }

                this._wasActive = this._isActive;
            }

            this._switches?.Saved();
        }

        private JsonObject Serialize()
        {
            var holder = new PlugInConfiguration();
            holder.SetConfiguration(this._settings, null);
            return (JsonObject)JsonNode.Parse(holder.CustomConfiguration!)!;
        }

        // The stored text can refer to game data (the monsters of Kanturu's phases), which the settings read here don't have.
        private string TextToStore(JsonObject now)
        {
            if (string.IsNullOrWhiteSpace(this._storedText) || JsonNode.Parse(this._storedText) is not JsonObject stored)
            {
                return now.ToJsonString(Indented);
            }

            PlugInSettings.WriteChanges(stored, this._read, now);
            return stored.ToJsonString(Indented);
        }
    }
}
