// <copyright file="SeasonNineSystemsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using System;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.DropRules;
using HNMO.GameLogic.Inspect;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Runtime controller for Season 9 gameplay systems (disabled by default):
/// applies 330-level Master Level cap, Muun pet condition/bonus summaries (<c>/muun</c>),
/// Pentagram elemental info &amp; Errtel rates (<c>/pentagram</c>), and Season 9 skills 618-621 balance knobs.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineSystemsPlugIn_Name), Description = nameof(PlugInResources.SeasonNineSystemsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7C2E9D14-5B08-4F61-8A32-1E9B4C7D8E05")]
public sealed class SeasonNineSystemsPlugIn :
    IPeriodicTaskPlugIn,
    IPlayerStateChangedPlugIn,
    IAttackableGotKilledPlugIn,
    IExtraKillDrop,
    ISupportCustomConfiguration<SeasonNineSystemsConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    private static readonly TimeZoneInfo RealmTimeZone = FindRealmTimeZone();

    private short _realmMasterCap;

    private MuunCompanion? _muuns;

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IGameContext, CashShopBroadcastState> _lastBroadcastCashShop = new();

    private sealed class CashShopBroadcastState
    {
        public bool? LastCashShop { get; set; }
    }

    /// <inheritdoc />
    public SeasonNineSystemsConfiguration? Configuration { get; set; }

    /// <summary>Gets the Muun companions of this plug-in.</summary>
    public MuunCompanion Muuns => this._muuns ??= new MuunCompanion(this);

    /// <summary>Gets or sets the default Season 9 check used by static command helpers (overridable in tests).</summary>
    internal static Func<bool> IsSeasonNineRealmDefault { get; set; } = static () => HnmoSeasonInstance.IsSeasonNine;

    /// <summary>Gets or sets the Hub feature policy evaluator used by <see cref="BuildRealmClientStateJson"/> (overridable in tests).</summary>
    internal static Func<HNMO.Integrity.EffectiveFeaturePolicyState> EvaluateFeaturePolicyOverride { get; set; } = static () => DeveloperHub.EvaluateFeaturePolicy();

    /// <summary>Gets or sets the season check (tests); the realm's <see cref="HnmoSeasonInstance.IsSeasonNine"/> by default.</summary>
    internal Func<bool> IsSeasonNineRealm { get; set; } = IsSeasonNineRealmDefault;

    /// <summary>Gets active <see cref="SeasonNineSystemsPlugIn"/> from <paramref name="gameContext"/>.</summary>
    /// <param name="gameContext">Game context.</param>
    /// <returns>Active instance or <c>null</c>.</returns>
    public static SeasonNineSystemsPlugIn? Get(IGameContext gameContext) =>
        gameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<SeasonNineSystemsPlugIn>().FirstOrDefault();

    /// <summary>The realm's local time (Sydney, as HNMO's other time rules) of a UTC time.</summary>
    /// <param name="utc">The UTC time.</param>
    /// <returns>The local time.</returns>
    public static DateTime ToRealmTime(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), RealmTimeZone);

    /// <summary>
    /// Gets a value indicating whether the Season 9 systems run: switched on, and only in a Season 9 realm. Season 6.3
    /// and Arena never run them, whatever <see cref="SeasonNineSystemsConfiguration.SeasonNineOnly"/> says.
    /// </summary>
    /// <returns><c>true</c> when they run.</returns>
    public bool IsActive() => this.Configuration is { Enabled: true } && this.IsSeasonNineRealm();

    /// <summary>
    /// Gets the realm's Season 9 client settings as plain-ASCII JSON, or <c>null</c> outside an active Season 9 realm (the
    /// web client then keeps its defaults).
    /// </summary>
    /// <returns>The JSON, or <c>null</c>.</returns>
    public string? ClientStateJson() =>
        this.IsActive() && this.Configuration is { } cfg
            ? System.Text.Json.JsonSerializer.Serialize(new { v = 1, minimap = cfg.SeasonNineMinimapEnabled })
            : null;

    /// <summary>
    /// Builds the live client realm feature flags (<c>F5 59</c>) for Classic, Season 6.3, Arena, or Season 9.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="hidden">What this player doesn't see any more, see <see cref="ClosedForPlayer"/>.</param>
    /// <returns>Plain-ASCII JSON payload.</returns>
    public static string BuildRealmClientStateJson(IGameContext gameContext, IReadOnlySet<string>? hidden = null)
        => BuildRealmClientStateJson(gameContext, hidden, vipLevel: 0);

    /// <summary>
    /// Builds the minimal realm identity payload (<c>F5 59</c>) safe to send once before character select.
    /// Contains only the realm/season identifiers — no account or character information.
    /// Keeps <c>"season": "s6"</c> on Arena so older clients that only know <c>s6</c>/<c>s9</c>/<c>classic</c> stay compatible.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>Plain-ASCII JSON payload.</returns>
    public static string BuildRealmIdentityJson(IGameContext gameContext)
    {
        if (HnmoSeasonInstance.IsSeasonNine || (Get(gameContext) is { } s9 && s9.IsActive()))
        {
            return System.Text.Json.JsonSerializer.Serialize(new
            {
                v = 2,
                season = HnmoSeasonInstance.SeasonNine,
                realm = HnmoSeasonInstance.SeasonNine,
                isClassic = false,
                isArena = false,
            });
        }

        var isClassic = ClassicRules.Active;
        var isArena = !isClassic && Arena.ArenaRules.Active;
        var season = isClassic ? HnmoSeasonInstance.Classic : HnmoSeasonInstance.SeasonSix;
        var realm = isArena ? HnmoSeasonInstance.Arena : season;
        return System.Text.Json.JsonSerializer.Serialize(new
        {
            v = 2,
            season,
            realm,
            isClassic,
            isArena,
        });
    }

    /// <summary>
    /// Builds the live client realm feature flags (<c>F5 59</c>) for Classic, Season 6.3, Arena, or Season 9,
    /// including VIP-resolved MU Helper permissions and new-character defaults.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="hidden">What this player doesn't see any more, see <see cref="ClosedForPlayer"/>.</param>
    /// <param name="vipLevel">Effective VIP level of the player.</param>
    /// <returns>Plain-ASCII JSON payload.</returns>
    public static string BuildRealmClientStateJson(IGameContext gameContext, IReadOnlySet<string>? hidden, int vipLevel)
    {
        var windowsOff = HnmoWindowSwitches.Off(gameContext).Union(hidden?.Where(name => name != ClosedForPlayer.CashShop) ?? []).ToList();
        var cashShop = CashShop.CashShopFeaturePlugIn.GetSettings(gameContext) is not null
            && !Arena.ArenaRules.Active
            && hidden?.Contains(ClosedForPlayer.CashShop) != true;
        var payments = BankTopUpPlugIn.IsOffered(gameContext.FeaturePlugIns.GetPlugIn<BankTopUpPlugIn>()?.Configuration);
        var muHelperPlugin = gameContext.FeaturePlugIns.GetPlugIn<MuHelper.MuHelperFeaturePlugIn>();
        var muHelperConfig = muHelperPlugin?.Configuration ?? new MuHelper.MuHelperConfiguration();
        var muHelperPolicy = MuHelper.MuHelperFeaturePolicy.BuildClientPolicyPayload(muHelperConfig, muHelperPlugin is not null, vipLevel);
        var hubPolicy = EvaluateFeaturePolicyOverride();
        var eventsTableReminders = PlayerInspectService.IsHubSwitchEnabled("events_table_reminders", hubPolicy);
        var inspectEquipment = PlayerInspectService.IsHubSwitchEnabled(PlayerInspectService.FeatureSwitchKey, hubPolicy);
        if (HnmoSeasonInstance.IsSeasonNine || (Get(gameContext) is { } s9 && s9.IsActive() && s9.Configuration is not null))
        {
            var s9Cfg = Get(gameContext)?.Configuration;
            return System.Text.Json.JsonSerializer.Serialize(new
            {
                v = 2,
                season = HnmoSeasonInstance.SeasonNine,
                realm = HnmoSeasonInstance.SeasonNine,
                isClassic = false,
                isArena = false,
                minimap = s9Cfg?.SeasonNineMinimapEnabled ?? false,
                cashShop,
                payments,
                muHelper = muHelperConfig.Enabled && muHelperPlugin is not null,
                masterLevel = gameContext.Configuration.MaximumMasterLevel > 0,
                sdShield = true,
                gens = gameContext.FeaturePlugIns.GetPlugIn<Gens.GensFeaturePlugIn>() is not null,
                sockets = true,
                eventsTableReminders,
                inspectEquipment,
                windowsOff,
                muHelperPolicy,
            });
        }

        var isClassic = ClassicRules.Active;
        var isArena = !isClassic && Arena.ArenaRules.Active;
        var season = isClassic ? HnmoSeasonInstance.Classic : HnmoSeasonInstance.SeasonSix;
        var realm = isArena ? HnmoSeasonInstance.Arena : season;
        var muHelper = muHelperPlugin is not null ? muHelperConfig.Enabled : !isClassic;
        var masterLevel = !isClassic && gameContext.Configuration.MaximumMasterLevel > 0;
        var gens = !isClassic && gameContext.FeaturePlugIns.GetPlugIn<Gens.GensFeaturePlugIn>() is not null;
        return System.Text.Json.JsonSerializer.Serialize(new
        {
            v = 2,
            season,
            realm,
            isClassic,
            isArena,
            minimap = false,
            cashShop,
            payments,
            muHelper,
            masterLevel,
            sdShield = !isClassic,
            gens,
            sockets = !isClassic,
            eventsTableReminders,
            inspectEquipment,
            windowsOff,
            muHelperPolicy,
        });
    }

    /// <summary>Sends the realm's Season 9 client settings to the player (the answer to the web client's request).</summary>
    /// <param name="player">The player.</param>
    /// <returns>A task.</returns>
    public async ValueTask SendClientStateAsync(Player player)
    {
        if (this.ClientStateJson() is { } json)
        {
            await player.InvokeViewPlugInAsync<Views.IHnmoSeasonNineClientViewPlugIn>(p => p.ShowSeasonNineClientStateAsync(json)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new SeasonNineSystemsConfiguration();

    /// <inheritdoc />
    public void ForceStart()
    {
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        await this.ApplyMasterCapAsync(gameContext).ConfigureAwait(false);

        var cashShopNow = CashShop.CashShopFeaturePlugIn.GetSettings(gameContext) is not null && !Arena.ArenaRules.Active;
        var cashShopState = this._lastBroadcastCashShop.GetOrCreateValue(gameContext);
        var cashShopChanged = cashShopState.LastCashShop is { } prev && prev != cashShopNow;
        cashShopState.LastCashShop = cashShopNow;

        // The Muun bonuses follow the map, the level, the hour and the weekday; when the systems are off they go.
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (cashShopChanged && player.SelectedCharacter is not null)
            {
                var hidden = await ClosedForPlayer.HiddenAsync(player).ConfigureAwait(false);
                var vipLevel = UltimateAutoPlay.UltimateAutoPlayPlugIn.GetVipLevel(player);
                var realmJson = BuildRealmClientStateJson(gameContext, hidden, vipLevel);
                await player.InvokeViewPlugInAsync<Views.IHnmoSeasonNineClientViewPlugIn>(p => p.ShowSeasonNineClientStateAsync(realmJson)).ConfigureAwait(false);
            }

            if (player.SelectedCharacter is not null && player.Attributes is not null)
            {
                await this.Muuns.RefreshAsync(player).ConfigureAwait(false);
                await this.Muuns.TryPerformAttackSkillAsync(player).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState != PlayerState.EnteredWorld)
        {
            return;
        }

        await this.Muuns.RecomputeAsync(player).ConfigureAwait(false);
        if (!this.IsActive() || this.Configuration is not { } cfg)
        {
            return;
        }

        await player.InvokeViewPlugInAsync<Views.IHnmoPentagramViewPlugIn>(p => p.ShowPentagramAsync(PentagramStateWriter.Write(player))).ConfigureAwait(false);
        if (previousState != PlayerState.CharacterSelection)
        {
            // Back from an NPC, a trade or another map: the greeting was shown already.
            return;
        }

        var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        await player.ShowBlueMessageAsync(
            isVi
                ? $"Season 9 Systems đang bật (Master Cap {cfg.MasterLevelMaxCap}, {SeasonNineSystemsCatalog.Muuns.Count} Muun, {SeasonNineSystemsCatalog.Pentagrams.Count} Pentagram)."
                : $"Season 9 Systems active (Master Cap {cfg.MasterLevelMaxCap}, {SeasonNineSystemsCatalog.Muuns.Count} Muun, {SeasonNineSystemsCatalog.Pentagrams.Count} Pentagram).").ConfigureAwait(false);
    }

    /// <summary>Executes <c>/muun</c> or <c>/pentagram</c> status command cleanly.</summary>
    /// <param name="player">Issuing player.</param>
    /// <param name="topic"><c>muun</c> or <c>pentagram</c>.</param>
    /// <returns>A task representing completion.</returns>
    public static async ValueTask ExecuteStatusCommandAsync(Player player, string topic)
    {
        var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        if (!IsSeasonNineRealmDefault())
        {
            await player.ShowBlueMessageAsync(
                isVi ? "Tính năng này chỉ có ở Season 9." : "This feature is only available in Season 9.").ConfigureAwait(false);
            return;
        }

        if (Get(player.GameContext) is not { Configuration: { } cfg } plugIn || !plugIn.IsActive())
        {
            await player.ShowBlueMessageAsync(
                isVi ? "Hệ thống Muun / Pentagram Season 9 đang tắt." : "Season 9 Muun / Pentagram system is disabled.").ConfigureAwait(false);
            return;
        }

        if (topic == "muun")
        {
            await plugIn.Muuns.SendStateAsync(player, requested: true).ConfigureAwait(false);
            await player.ShowBlueMessageAsync(
                isVi
                    ? $"[Muun] {(cfg.MuunEnabled ? "Bật" : "Tắt")} | {SeasonNineSystemsCatalog.Muuns.Count} Muun | Hệ số Tiến Hóa x{cfg.MuunEvoPointMultiplier:0.##}"
                    : $"[Muun] {(cfg.MuunEnabled ? "On" : "Off")} | {SeasonNineSystemsCatalog.Muuns.Count} Pets | Evo Mult x{cfg.MuunEvoPointMultiplier:0.##}").ConfigureAwait(false);
        }
        else
        {
            await player.ShowBlueMessageAsync(
                isVi
                    ? $"[Pentagram] {(cfg.PentagramEnabled ? "Bật" : "Tắt")} | Lợi thế Ngũ Hành +{cfg.PentagramElementalAdvantageBonusPct}% | Cộng tỉ lệ ép Errtel +{cfg.PentagramErrtelMixBonusPct}%"
                    : $"[Pentagram] {(cfg.PentagramEnabled ? "On" : "Off")} | Elemental Advantage +{cfg.PentagramElementalAdvantageBonusPct}% | Errtel Mix Bonus +{cfg.PentagramErrtelMixBonusPct}%").ConfigureAwait(false);
        }
    }

    private static TimeZoneInfo FindRealmTimeZone() => HnmoTime.ResolveZone(null);

    private ValueTask ApplyMasterCapAsync(GameContext gameContext)
    {
        var configuration = gameContext.Configuration;
        if (!this.IsActive())
        {
            // Off (or not a Season 9 realm): the realm's own cap comes back. Characters above it keep their level; they
            // just gain no master experience there.
            if (this._realmMasterCap > 0)
            {
                configuration.MaximumMasterLevel = this._realmMasterCap;
                this._realmMasterCap = 0;
                gameContext.RefreshExperienceTables();
            }

            return ValueTask.CompletedTask;
        }

        var targetCap = Math.Clamp(this.Configuration!.MasterLevelMaxCap, (short)200, (short)400);
        if (configuration.MaximumMasterLevel != targetCap)
        {
            if (this._realmMasterCap == 0)
            {
                this._realmMasterCap = configuration.MaximumMasterLevel;
            }

            configuration.MaximumMasterLevel = targetCap;
            gameContext.RefreshExperienceTables();
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    /// <remarks>A pentagram or an errtel, with the chances of the settings.</remarks>
    public Item? RollExtraDrop(IGameContext gameContext, MonsterDefinition monster, IRandomizer randomizer)
        => this.RollPentagramDrops(gameContext, monster, max => randomizer.NextInt(0, max)).FirstOrDefault();

    /// <inheritdoc />
    /// <remarks>A pentagram or an errtel, and materials of the pentagram mixes.</remarks>
    public IEnumerable<Item> RollExtraDrops(IGameContext gameContext, MonsterDefinition monster, IRandomizer randomizer)
        => this.RollPentagramDrops(gameContext, monster, max => randomizer.NextInt(0, max));

    /// <summary>
    /// Drops a pentagram or an errtel and the materials of the pentagram mixes from a killed monster
    /// (<see cref="PentagramDrops"/>). A pentagram gets a random element; an errtel a random kind and element, with one
    /// option of rank 1 at level 0.
    /// </summary>
    /// <param name="killed">The killed object.</param>
    /// <param name="killer">The killer.</param>
    /// <returns>A task.</returns>
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (killed is not NPC.Monster monster || killer is not Player player || monster.CurrentMap is not { } map)
        {
            return;
        }

        foreach (var item in this.RollPentagramDrops(player.GameContext, monster.Definition, PentagramActions.NextRandom))
        {
            var owners = player.Party?.PartyList.AsEnumerable() ?? player.GetAsEnumerable();
            await map.AddAsync(new DroppedItem(item, monster.Position, map, null, owners)).ConfigureAwait(false);
        }

        if (this.RollMuunDrop(player.GameContext, PentagramActions.NextRandom) is { } muunItem)
        {
            var owners = player.Party?.PartyList.AsEnumerable() ?? player.GetAsEnumerable();
            await map.AddAsync(new DroppedItem(muunItem, monster.Position, map, null, owners)).ConfigureAwait(false);
        }
    }

    private IReadOnlyList<Item> RollPentagramDrops(IGameContext gameContext, MonsterDefinition monster, Func<int, int> nextRandom)
        => this.IsActive()
           && this.Configuration is { PentagramEnabled: true } cfg
           && monster[Attributes.Stats.Level] >= cfg.PentagramDropMinimumMonsterLevel
            ? PentagramDrops.RollAll(gameContext, cfg, monster.Number, nextRandom)
            : [];

    /// <summary>
    /// Rolls a Season 9 Muun drop from a killed monster using <see cref="SeasonNineSystemsConfiguration.MuunDropRatePermille"/> (n/10000).
    /// </summary>
    internal Item? RollMuunDrop(IGameContext gameContext, Func<int, int> nextRandom)
    {
        if (!this.IsActive()
            || Arena.ArenaRules.Active
            || this.Configuration is not { MuunEnabled: true } cfg)
        {
            return null;
        }

        cfg.NormalizeLegacyMuunDropDefault();
        if (cfg.MuunDropRatePermille <= 0)
        {
            return null;
        }

        var chance = Math.Clamp(cfg.MuunDropRatePermille, 0, 10000);
        if (nextRandom(10000) >= chance)
        {
            return null;
        }

        var specs = cfg.MuunPets is { Count: > 0 } ? cfg.MuunPets : SeasonNineSystemsCatalog.Muuns;
        var baseDrops = specs
            .Where(s => s.EvolutionItemGroup >= 0)
            .Select(s => gameContext.Configuration.Items.FirstOrDefault(d => d.IsActive && d.Group == s.ItemGroup && d.Number == s.ItemNumber))
            .Where(d => d is not null)
            .Cast<HNMO.DataModel.Configuration.Items.ItemDefinition>()
            .Distinct()
            .ToList();

        if (baseDrops.Count == 0)
        {
            baseDrops = specs
                .Select(s => gameContext.Configuration.Items.FirstOrDefault(d => d.IsActive && d.Group == s.ItemGroup && d.Number == s.ItemNumber))
                .Where(d => d is not null)
                .Cast<HNMO.DataModel.Configuration.Items.ItemDefinition>()
                .Distinct()
                .ToList();
        }

        if (baseDrops.Count == 0)
        {
            return null;
        }

        var picked = baseDrops[nextRandom(baseDrops.Count)];
        return new TemporaryItem { Definition = picked, Durability = 1 };
    }
}
