// <copyright file="ConfigHelper.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

/// <summary>
/// Friendly AdminPanel Config Helper for Skill Mana/AG/Buff Duration, Drop-Rate, Chaos Mix,
/// Per-Map Monster Tuning, and Event/Boss Schedule presets (<c>UX-RAW-01</c>, <c>UX-RAW-02</c>, <c>UX-RAW-03</c>).
/// </summary>
public partial class ConfigHelper : ComponentBase, IAsyncDisposable
{
    private CancellationTokenSource? _disposeCts;
    private IContext? _persistenceContext;
    private GameConfiguration? _gameConfiguration;
    private List<Skill> _skills = [];

    private bool _isLoading = true;
    private bool _isSaving;
    private string? _statusMessage;
    private bool _statusIsError;

    private string _selectedSkillPresetId = "classic-standard";
    private double _manaMultiplier = 1.00;
    private double _abilityMultiplier = 1.00;
    private double _buffDurationMultiplier = 1.00;
    private string _skillFilter = string.Empty;

    private string _selectedDropPresetId = "balanced-official";
    private double _dropChanceMultiplier = 1.00;
    private ConfigHelperPresetService.DropPresetScope _dropScope = ConfigHelperPresetService.DropPresetScope.All;
    private bool _applyGeneralDropSettings = true;
    private int _itemDropDurationSeconds = 60;
    private int _moneyDropDurationSeconds = 45;
    private byte _maxItemOptionLevel = 4;
    private byte _excellentDropLevelDelta = 25;

    private string _selectedChaosPresetId = "balanced-standard";
    private double _chaosSuccessMultiplier = 1.00;
    private double _chaosZenMultiplier = 1.00;
    private byte _chaosMaxSuccessCap = 85;
    private ConfigHelperPresetService.ChaosMixPresetScope _chaosScope = ConfigHelperPresetService.ChaosMixPresetScope.ChaosMachineOnly;

    private string _selectedMonsterPresetId = "balanced-vanilla";
    private ConfigHelperPresetService.MonsterMapScope _monsterMapScope = ConfigHelperPresetService.MonsterMapScope.StarterMaps;
    private short? _selectedMonsterMapNumber;
    private double _monsterHealthMultiplier = 1.00;
    private double _monsterDamageMultiplier = 1.00;
    private double _monsterDefenseMultiplier = 1.00;
    private List<GameMapDefinition> _maps = [];

    private ConfigHelperPresetService.ScheduleTargetKind _scheduleTarget = ConfigHelperPresetService.ScheduleTargetKind.AllEventsAndBosses;
    private string _selectedSchedulePresetId = "3h";
    private int _scheduleIntervalMinutes = ConfigHelperPresetService.DarkElfS9DefaultRespawnMinutes;
    private string _scheduleStartTimeText = "00:00";
    private ConfigHelperPresetService.EventBossScheduleState _scheduleState = new();
    private ConfigHelperPresetService.ScheduleRollbackSnapshot? _scheduleRollbackSnapshot;
    private PlugInSettingsEdit? _bloodCastleEdit;
    private bool _bloodCastleActive = true;
    private PlugInSettingsEdit? _devilSquareEdit;
    private bool _devilSquareActive = true;
    private PlugInSettingsEdit? _chaosCastleEdit;
    private bool _chaosCastleActive = true;
    private PlugInSettingsEdit? _illusionTempleEdit;
    private bool _illusionTempleActive = true;
    private PlugInSettingsEdit? _worldBossesEdit;
    private bool _worldBossesActive = true;
    private bool _scheduleDirty;

    private string _selectedPvpSiegePresetId = "classic-retail";
    private ConfigHelperPresetService.PvpSiegeState _pvpSiegeState = new();
    private ConfigHelperPresetService.PvpSiegeRollbackSnapshot? _pvpSiegeRollbackSnapshot;
    private PlugInSettingsEdit? _combatLimitsEdit;
    private bool _combatLimitsActive = true;
    private PlugInSettingsEdit? _rateTuningEdit;
    private bool _rateTuningActive = true;
    private PlugInSettingsEdit? _pkClearEdit;
    private bool _pkClearActive = true;
    private PlugInSettingsEdit? _gensEdit;
    private bool _gensActive = true;
    private PlugInSettingsEdit? _castleSiegeServerEdit;
    private bool _castleSiegeServerActive = true;
    private bool _pvpSiegeDirty;

    private bool _pvpCombatLimitsEnabled;
    private int _pvpDamageReductionPercent;
    private int _pvpSiegeDamageReductionPercent;
    private int _pvpMaxDamagePerHit;
    private int _pvpClassDamagePercent = 100;
    private int _pkClearZenCostPerKill = 1_000_000;
    private bool _pkClearAllowRegularPlayers = true;
    private int _duelMaxScore = 10;
    private int _duelEntranceFee = 30_000;
    private int _duelMinLevel = 30;
    private int _duelMaxSpectators = 10;
    private int _gensMinLevel = 50;
    private int _gensStartingContribution = 10;
    private int _gensRejoinWaitHours;
    private int _gensRewardStartDay = 1;
    private int _gensRewardEndDay = 7;
    private int _gensRankingIntervalHours = 2;
    private double _gensRankContributionMultiplier = 1.00;
    private double _gensRewardCountMultiplier = 1.00;
    private bool _gensAllowPartyWithOtherGens;
    private bool _siegeEnabled = true;
    private int _siegeCrownHoldSeconds = 30;
    private int _siegeRegisterMinLevel = 200;
    private int _siegeRegisterMinMembers = 20;
    private int _siegeMaxAttackingGuilds = 3;
    private bool _siegeLordsMixEnabled = true;
    private int _siegeLordsMixLimit;
    private int _siegeOpposingDamageReductionPercent = 40;
    private DayOfWeek _siegeBattleDay = DayOfWeek.Sunday;
    private string _siegeBattleTimeText = "20:00";

    private string _selectedEconomyPresetId = "classic-retail";
    private ConfigHelperPresetService.EconomyState _economyState = new();
    private ConfigHelperPresetService.EconomyRollbackSnapshot? _economyRollbackSnapshot;
    private PlugInSettingsEdit? _playerShopEdit;
    private bool _playerShopActive = true;
    private PlugInSettingsEdit? _goblinPointsEdit;
    private bool _goblinPointsActive = true;
    private PlugInSettingsEdit? _auctionEdit;
    private bool _auctionActive = true;
    private PlugInSettingsEdit? _marketEdit;
    private bool _marketActive = true;
    private PlugInSettingsEdit? _escrowEdit;
    private bool _escrowActive = true;
    private PlugInSettingsEdit? _multiVaultEdit;
    private bool _multiVaultActive = true;
    private PlugInSettingsEdit? _offlineTradeEdit;
    private bool _offlineTradeActive = true;
    private bool _economyDirty;

    private int _ecoMaxInventoryMoney = 2_000_000_000;
    private int _ecoMaxVaultMoney = 2_000_000_000;
    private bool _ecoClampMoneyOnPickup;
    private int _ecoZenDropMultiplierPercent = 100;
    private int _ecoShopMaxCoinAmount = 1_000_000;
    private int _ecoShopMaxItemAmount = 1_000;
    private int _ecoGoblinPointsPerInterval = 10;
    private double _ecoAuctionFeePercent = 5.0;
    private int _ecoAuctionListingZenFee = 10_000;
    private int _ecoMaxAuctionsPerAccount = 5;
    private double _ecoMarketFeePercent = 5.0;
    private int _ecoMarketListingZenFee = 10_000;
    private int _ecoMaxMarketListingsPerAccount = 10;
    private double _ecoEscrowFeePercent = 2.5;
    private int _ecoDefaultVaultCount = 2;
    private int _ecoMaxVaultsPerAccount = 5;
    private int _ecoVipExtraVaults = 1;
    private int _ecoPurchaseExtraVaultCost = 200;
    private int _ecoOfflineTradeMaxDurationHours = 48;
    private int _ecoOfflineTradeOpenFeeZen;
    private int _ecoOfflineTradeMinimumLevel = 6;
    private bool _ecoOfflineTradeAllowCoinCurrencies = true;
    private double _ecoBlessDropMultiplier = 1.00;
    private double _ecoSoulDropMultiplier = 1.00;
    private double _ecoChaosDropMultiplier = 1.00;
    private double _ecoLifeDropMultiplier = 1.00;
    private double _ecoCreationDropMultiplier = 1.00;

    private string _selectedProgressionPresetId = "classic-hard";
    private ConfigHelperPresetService.ProgressionState _progressionState = new();
    private ConfigHelperPresetService.ProgressionRollbackSnapshot? _progressionRollbackSnapshot;
    private PlugInSettingsEdit? _resetOptionsEdit;
    private bool _resetOptionsActive = true;
    private bool _progressionDirty;

    private double _progExperienceRate = 1.0;
    private List<(int ServerId, double ExperienceRate)> _serverExpMultipliers = [];
    private double _progMasterExperienceRate = 1.0;
    private int _progMaximumLevel = 400;
    private int _progMaximumMasterLevel = 200;
    private int _progMinMonsterLevelForMasterExp = 95;
    private bool _progPreventExpOverflow;
    private int _progMaximumResets;
    private int _progTier1RequiredLevel = 350;
    private int _progTier1LevelAfterReset = 1;
    private int _progTier1Zen = 5_000_000;
    private bool _progTier1ZenTimesReset = true;
    private int _progTier1Points = 500;
    private int _progTier1DailyLimit = 20;
    private int _progTier2RequiredLevel = 380;
    private int _progTier2LevelAfterReset = 1;
    private int _progTier2Zen = 10_000_000;
    private bool _progTier2ZenTimesReset = true;
    private int _progTier2Points = 600;
    private int _progTier2DailyLimit = 10;
    private int _progTier3RequiredLevel = 400;
    private int _progTier3LevelAfterReset = 1;
    private int _progTier3Zen = 20_000_000;
    private bool _progTier3ZenTimesReset = true;
    private int _progTier3Points = 700;
    private int _progTier3DailyLimit = 5;
    private bool _progRelifeEnabled = true;
    private int _progRelifeResetsNeeded = 50;
    private int _progRelifeRequiredLevel = 400;
    private int _progRelifeLevelAfterRelife = 1;
    private int _progRelifeZen = 50_000_000;
    private int _progRelifePointsPerRelife = 2_000;
    private int _progRelifeMaximumRelifes = 10;
    private int _progRelifeDailyLimit = 1;
    private List<ConfigHelperPresetService.ClassProgressionRow> _progClassRows = ConfigHelperPresetService.CreateDefaultClassProgressionRows();

    private string _selectedShopVipPresetId = "standard-retail";
    private ConfigHelperPresetService.ShopVipState _shopVipState = new();
    private ConfigHelperPresetService.ShopVipRollbackSnapshot? _shopVipRollbackSnapshot;
    private PlugInSettingsEdit? _vipEdit;
    private bool _vipActive = true;
    private bool _shopVipDirty;

    private int _shopVipGlobalDiscountPercent;
    private bool _shopVipEnabled;
    private bool _shopVipShowChatBadge = true;
    private int _shopVipBronzeWeeklyPrice = 100;
    private int _shopVipSilverWeeklyPrice = 200;
    private int _shopVipGoldWeeklyPrice = 300;
    private double _shopCashShopMultiplier = 1.00;
    private List<ConfigHelperPresetService.ShopPricingItemRow> _shopVipItemRows = ConfigHelperPresetService.CreateDefaultShopPricingRows();

    private string _selectedGuildPartySocialPresetId = "classic-retail";
    private ConfigHelperPresetService.GuildPartySocialState _guildPartySocialState = new();
    private ConfigHelperPresetService.GuildPartySocialRollbackSnapshot? _guildPartySocialRollbackSnapshot;
    private PlugInSettingsEdit? _guildLimitsEdit;
    private bool _guildLimitsActive = true;
    private PlugInSettingsEdit? _postCommandEdit;
    private bool _postCommandActive = true;
    private PlugInSettingsEdit? _chatSpamGuardEdit;
    private bool _chatSpamGuardActive = true;
    private bool _guildPartySocialDirty;

    private string _selectedSecurityPresetId = "public-balanced";
    private ConfigHelperPresetService.SecurityGuardState _securityGuardState = new();
    private ConfigHelperPresetService.SecurityGuardRollbackSnapshot? _securityGuardRollbackSnapshot;
    private PlugInSettingsEdit? _antiCheatEdit;
    private bool _antiCheatActive = true;
    private PlugInSettingsEdit? _accountSafetyEdit;
    private bool _accountSafetyActive = true;
    private bool _securityGuardDirty;

    private string _selectedSeasonNinePresetId = "s9-retail";
    private ConfigHelperPresetService.SeasonNineState _seasonNineState = new();
    private ConfigHelperPresetService.SeasonNineRollbackSnapshot? _seasonNineRollbackSnapshot;
    private PlugInSettingsEdit? _seasonNineEdit;
    private bool _seasonNineActive = true;
    private bool _seasonNineDirty;

    private string _catalogSearchQuery = string.Empty;
    private string _catalogSeasonFilter = ConfigHelperPresetService.CatalogSeasonCurrent;
    private string? _previewedCatalogEntryId;
    private string? _seasonGuardOverride;
    private bool _hideNonApplicableSections;

    private string _presetJsonText = string.Empty;
    private string? _presetIoError;
    private string? _presetIoSuccess;
    private ConfigHelperPresetService.ConfigHelperPresetDocument? _pendingImportDocument;
    private IReadOnlyList<ConfigHelperPresetService.PresetDiffRow> _pendingImportDiffRows = [];
    private bool _hasPreviewedImport;
    private short _s9MasterLevelMaxCap = 330;
    private double _s9MuunEvoPointMultiplier = 1.0;
    private bool _s9PentagramMaterialsEnabled = true;
    private bool _s9PentagramMonstersHaveElements = true;
    private int _s9PentagramCriticalBonusPct = 20;

    private int _secPreAuthMaxConcurrentPerIp = 64;
    private int _secAntiCheatMaxConnectionsPerIp = 3;

    private int _rawItemDropDurationSeconds = 60;
    private int _rawMoneyDropDurationSeconds = 45;
    private byte _rawMaxItemOptionLevel = 4;
    private byte _rawExcellentDropLevelDelta = 25;
    private bool _confirmOverwriteManualOverrides;
    private ConfigHelperPresetService.ConfigHelperPresetDocument? _liveManualBaseline;
    private readonly HashSet<string> _sectionsWithLiveManualOverrides = new(StringComparer.OrdinalIgnoreCase);
    private ConfigHelperRollbackJournal? _fallbackRollbackJournal;
    private readonly Dictionary<string, RollbackEntityPayload> _rollbackEntityPayloads = new(StringComparer.Ordinal);
    private bool _showRollbackHistory;
    private int _secLoginLimitsMaxWindowsPerIp = 3;
    private bool _secExemptLoopback = true;
    private int _secAccountSafetyMaxWrongTries = 5;
    private int _secAccountSafetyLockoutMinutes = 30;
    private int _secPreAuthMalformedIpStrikeThreshold = 25;
    private int _secPreAuthBanSeconds = 120;
    private bool _secDetectPacketFlood = true;
    private int _secPacketFloodWindowSeconds = 5;
    private int _secPacketFloodMaxPacketsPerWindow = 300;
    private int _secPacketFloodSustainedWindows = 3;
    private int _secChatMaximumRepeats = 3;
    private int _secChatRepeatSeconds = 10;
    private int _secChatMaximumLines = 8;
    private int _secChatLineSeconds = 5;
    private int _secPostEscrowTradeCooldownHours = 24;
    private bool _secRequirePinForTrade = true;

    private int _gpsGuildMinCreateLevel = 150;
    private int _gpsGuildMaxMembers = 80;
    private int _gpsMaxAlliances = 5;
    private int _gpsAllianceMinGuildMembers = 10;
    private int _gpsParty2ExpPercent = 160;
    private int _gpsParty2DiffClassExpPercent;
    private int _gpsParty3ExpPercent = 180;
    private int _gpsParty3DiffClassExpPercent = 230;
    private int _gpsParty4ExpPercent = 200;
    private int _gpsParty4DiffClassExpPercent = 270;
    private int _gpsParty5ExpPercent = 220;
    private int _gpsParty5DiffClassExpPercent = 300;
    private int _gpsPostMinLevel;
    private int _gpsPostZenCost = 1_000;
    private int _gpsPostCooldownSeconds = 5;
    private int _gpsWhisperMinLevel;

    /// <summary>Gets or sets the optional clock override used for deterministic trigger previews in tests.</summary>
    internal Func<DateTimeOffset> Clock { get; set; } = static () => DateTimeOffset.UtcNow;

    /// <summary>Gets or sets an optional Classic 0.97d mode override used in unit tests.</summary>
    internal bool? ClassicModeOverride { get; set; }

    /// <summary>Gets or sets an optional Season 9 mode override used in unit tests.</summary>
    internal bool? SeasonNineOverride { get; set; }

    private bool IsClassicSeason =>
        this.ClassicModeOverride
        ?? (this._seasonGuardOverride is not null
            ? string.Equals(this.ActiveSeasonForMatrix, ConfigHelperSeasonApplicabilityMatrix.SeasonClassic, StringComparison.OrdinalIgnoreCase)
            : string.Equals(
                this.Services is not null ? AdminPanelSeason.Of(this.Services) : HnmoSeasonInstance.Current,
                HnmoSeasonInstance.Classic,
                StringComparison.OrdinalIgnoreCase));

    private bool IsSeasonNine =>
        this.SeasonNineOverride
        ?? (this._seasonGuardOverride is not null
            ? string.Equals(this.ActiveSeasonForMatrix, ConfigHelperSeasonApplicabilityMatrix.SeasonNine, StringComparison.OrdinalIgnoreCase)
            : string.Equals(
                this.Services is not null ? AdminPanelSeason.Of(this.Services) : HnmoSeasonInstance.Current,
                HnmoSeasonInstance.SeasonNine,
                StringComparison.OrdinalIgnoreCase));

    /// <summary>Gets or sets the service provider for optional AdminPanel services.</summary>
    [Inject]
    public IServiceProvider? Services { get; set; }

    /// <summary>Gets or sets the policy guard.</summary>
    [Inject]
    public AdminPolicyGuard PolicyGuard { get; set; } = null!;

    /// <summary>Gets or sets the game configuration data source.</summary>
    [Inject]
    public IDataSource<GameConfiguration> DataSource { get; set; } = null!;

    /// <summary>Gets or sets the toast service.</summary>
    [Inject]
    public IToastService ToastService { get; set; } = null!;

    /// <summary>Gets or sets the logger.</summary>
    [Inject]
    public ILogger<ConfigHelper> Logger { get; set; } = null!;

    /// <summary>Gets or sets the optional loading overlay service.</summary>
    [Inject]
    public LoadingOverlayService? LoadingService { get; set; }

    /// <summary>Gets or sets the optional JS runtime for clipboard copy.</summary>
    [Inject]
    public IJSRuntime? JsRuntime { get; set; }

    private ConfigHelperRollbackJournal Journal =>
        (this.Services?.GetService(typeof(ConfigHelperRollbackJournal)) as ConfigHelperRollbackJournal)
        ?? (this._fallbackRollbackJournal ??= new ConfigHelperRollbackJournal(clock: this.Clock));

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private IEnumerable<Skill> FilteredSkills =>
        string.IsNullOrWhiteSpace(this._skillFilter)
            ? this._skills
            : this._skills.Where(s =>
                s.Number.ToString(CultureInfo.InvariantCulture).Contains(this._skillFilter.Trim(), StringComparison.OrdinalIgnoreCase)
                || (s.Name.ToString()?.Contains(this._skillFilter.Trim(), StringComparison.OrdinalIgnoreCase) ?? false)
                || (s.Name.ValueInNeutralLanguage?.Contains(this._skillFilter.Trim(), StringComparison.OrdinalIgnoreCase) ?? false));

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await (this._disposeCts?.CancelAsync() ?? Task.CompletedTask).ConfigureAwait(false);
        this._disposeCts?.Dispose();
        this._disposeCts = null;
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this._disposeCts = new CancellationTokenSource();
        await this.LoadDataAsync(this._disposeCts.Token).ConfigureAwait(true);
    }

    private static string L(string en, string vi) => IsVi ? vi : en;

    private async Task LoadDataAsync(CancellationToken cancellationToken)
    {
        this._isLoading = true;
        using var loading = this.LoadingService?.ShowLoadingIndicator();
        try
        {
            this._persistenceContext = await this.DataSource.GetContextAsync(cancellationToken).ConfigureAwait(true);
            var config = await this.DataSource.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(true);
            this._gameConfiguration = config;
            this._skills = config.Skills.OrderBy(s => s.Number).ToList();
            this._maps = config.Maps.OrderBy(m => m.Number).ToList();
            if (!this._selectedMonsterMapNumber.HasValue && this._maps.Count > 0)
            {
                this._selectedMonsterMapNumber = this._maps[0].Number;
            }

            this._rawItemDropDurationSeconds = (int)Math.Round(config.ItemDropDuration.TotalSeconds);
            this._rawMoneyDropDurationSeconds = (int)Math.Round(config.MoneyDropDuration.TotalSeconds);
            this._rawMaxItemOptionLevel = config.MaximumItemOptionLevelDrop;
            this._rawExcellentDropLevelDelta = config.ExcellentItemDropLevelDelta;

            this._itemDropDurationSeconds = Math.Clamp(
                this._rawItemDropDurationSeconds,
                ConfigHelperPresetService.MinDropDurationSeconds,
                ConfigHelperPresetService.MaxDropDurationSeconds);
            this._moneyDropDurationSeconds = Math.Clamp(
                this._rawMoneyDropDurationSeconds,
                ConfigHelperPresetService.MinDropDurationSeconds,
                ConfigHelperPresetService.MaxDropDurationSeconds);
            this._maxItemOptionLevel = Math.Clamp(
                this._rawMaxItemOptionLevel,
                ConfigHelperPresetService.MinMaxItemOptionLevel,
                ConfigHelperPresetService.MaxMaxItemOptionLevel);
            this._excellentDropLevelDelta = this._rawExcellentDropLevelDelta;

            await this.LoadScheduleStateAsync(config, cancellationToken).ConfigureAwait(true);
            await this.LoadPvpSiegeStateAsync(config, cancellationToken).ConfigureAwait(true);
            await this.LoadEconomyStateAsync(config, cancellationToken).ConfigureAwait(true);
            await this.LoadProgressionStateAsync(config, cancellationToken).ConfigureAwait(true);
            await this.LoadShopVipStateAsync(config, cancellationToken).ConfigureAwait(true);
            await this.LoadGuildPartySocialStateAsync(config, cancellationToken).ConfigureAwait(true);
            await this.LoadSecurityGuardStateAsync(cancellationToken).ConfigureAwait(true);
            await this.LoadSeasonNineStateAsync(cancellationToken).ConfigureAwait(true);

            this.InitializeConflictBaseline();
        }
        catch (OperationCanceledException)
        {
            // Expected on navigation away.
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading config helper data");
            this.SetStatus(L("Failed to load configuration.", "Không thể tải dữ liệu cấu hình."), isError: true);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private void SelectSkillPreset(ConfigHelperPresetService.SkillPresetDefinition preset)
    {
        this._selectedSkillPresetId = preset.Id;
        this._manaMultiplier = preset.Options.ManaMultiplier;
        this._abilityMultiplier = preset.Options.AbilityMultiplier;
        this._buffDurationMultiplier = preset.Options.BuffDurationMultiplier;
    }

    private void SelectDropPreset(ConfigHelperPresetService.DropPresetDefinition preset)
    {
        this._selectedDropPresetId = preset.Id;
        this._dropChanceMultiplier = preset.Options.DropChanceMultiplier;
        this._dropScope = preset.Options.Scope;
        this._applyGeneralDropSettings = preset.Options.ApplyGeneralDropSettings;
        this._itemDropDurationSeconds = preset.Options.ItemDropDurationSeconds;
        this._moneyDropDurationSeconds = preset.Options.MoneyDropDurationSeconds;
        this._maxItemOptionLevel = preset.Options.MaxItemOptionLevel;
        this._excellentDropLevelDelta = preset.Options.ExcellentDropLevelDelta;
    }

    private void SelectChaosPreset(ConfigHelperPresetService.ChaosMixPresetDefinition preset)
    {
        this._selectedChaosPresetId = preset.Id;
        this._chaosSuccessMultiplier = preset.Options.SuccessRateMultiplier;
        this._chaosZenMultiplier = preset.Options.ZenCostMultiplier;
        this._chaosMaxSuccessCap = preset.Options.MaxSuccessPercentCap;
        this._chaosScope = preset.Options.Scope;
    }

    private void SelectMonsterPreset(ConfigHelperPresetService.MonsterPresetDefinition preset)
    {
        this._selectedMonsterPresetId = preset.Id;
        this._monsterHealthMultiplier = preset.HealthMultiplier;
        this._monsterDamageMultiplier = preset.DamageMultiplier;
        this._monsterDefenseMultiplier = preset.DefenseMultiplier;
    }

    private void SelectSchedulePreset(ConfigHelperPresetService.ScheduleIntervalPresetDefinition preset)
    {
        this._selectedSchedulePresetId = preset.Id;
        this._scheduleIntervalMinutes = preset.IntervalMinutes;
    }

    private async Task LoadScheduleStateAsync(GameConfiguration config, CancellationToken cancellationToken)
    {
        var darkElf = config.Monsters.FirstOrDefault(m => m.Number == ConfigHelperPresetService.DarkElfMonsterNumber);
        if (this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider persistence)
        {
            var (_, bcActive, bcSaved) = await PlugInSettings.ReadStoredAsync<BloodCastleStartConfiguration>(persistence, typeof(BloodCastleStartPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, dsActive, dsSaved) = await PlugInSettings.ReadStoredAsync<DevilSquareStartConfiguration>(persistence, typeof(DevilSquareStartPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, ccActive, ccSaved) = await PlugInSettings.ReadStoredAsync<ChaosCastleStartConfiguration>(persistence, typeof(ChaosCastleStartPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, itActive, itSaved) = await PlugInSettings.ReadStoredAsync<IllusionTempleStartConfiguration>(persistence, typeof(IllusionTempleStartPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, wbActive, wbSaved) = await PlugInSettings.ReadStoredAsync<WorldBossesConfiguration>(persistence, typeof(WorldBossesPlugIn), cancellationToken).ConfigureAwait(true);

            this._bloodCastleActive = bcActive;
            this._devilSquareActive = dsActive;
            this._chaosCastleActive = ccActive;
            this._illusionTempleActive = itActive;
            this._worldBossesActive = wbActive;

            this._bloodCastleEdit = PlugInSettingsEdit.Of(typeof(BloodCastleStartPlugIn), bcSaved, bcActive);
            this._devilSquareEdit = PlugInSettingsEdit.Of(typeof(DevilSquareStartPlugIn), dsSaved, dsActive);
            this._chaosCastleEdit = PlugInSettingsEdit.Of(typeof(ChaosCastleStartPlugIn), ccSaved, ccActive);
            this._illusionTempleEdit = PlugInSettingsEdit.Of(typeof(IllusionTempleStartPlugIn), itSaved, itActive);
            this._worldBossesEdit = PlugInSettingsEdit.Of(typeof(WorldBossesPlugIn), wbSaved, wbActive);

            this._scheduleState = new ConfigHelperPresetService.EventBossScheduleState
            {
                BloodCastle = bcSaved ?? BloodCastleStartConfiguration.Default,
                DevilSquare = dsSaved ?? DevilSquareStartConfiguration.Default,
                ChaosCastle = ccSaved ?? ChaosCastleStartConfiguration.Default,
                IllusionTemple = itSaved ?? IllusionTempleStartConfiguration.Default,
                WorldBosses = wbSaved ?? new WorldBossesConfiguration(),
                DarkElf412 = darkElf,
            };
        }
        else
        {
            this._scheduleState = new ConfigHelperPresetService.EventBossScheduleState
            {
                BloodCastle = BloodCastleStartConfiguration.Default,
                DevilSquare = DevilSquareStartConfiguration.Default,
                ChaosCastle = ChaosCastleStartConfiguration.Default,
                IllusionTemple = IllusionTempleStartConfiguration.Default,
                WorldBosses = new WorldBossesConfiguration(),
                DarkElf412 = darkElf,
            };
        }

        this._scheduleRollbackSnapshot = null;
        this._scheduleDirty = false;
    }

    private async Task LoadPvpSiegeStateAsync(GameConfiguration config, CancellationToken cancellationToken)
    {
        if (this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider persistence)
        {
            var (_, clActive, clSaved) = await PlugInSettings.ReadStoredAsync<CombatLimitsConfiguration>(persistence, typeof(CombatLimitsPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, rtActive, rtSaved) = await PlugInSettings.ReadStoredAsync<RateTuningConfiguration>(persistence, typeof(RateTuningPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, pkActive, pkSaved) = await PlugInSettings.ReadStoredAsync<PkClearChatCommandPlugIn.PKClearConfiguration>(persistence, typeof(PkClearChatCommandPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, csActive, csSaved) = await PlugInSettings.ReadStoredAsync<CastleSiegeServerConfiguration>(persistence, typeof(CastleSiegePlugIn), cancellationToken).ConfigureAwait(true);

            this._combatLimitsActive = clActive;
            this._rateTuningActive = rtActive;
            this._pkClearActive = pkActive;
            this._castleSiegeServerActive = csActive;

            this._combatLimitsEdit = PlugInSettingsEdit.Of(typeof(CombatLimitsPlugIn), clSaved, clActive);
            this._rateTuningEdit = PlugInSettingsEdit.Of(typeof(RateTuningPlugIn), rtSaved, rtActive);
            this._pkClearEdit = PlugInSettingsEdit.Of(typeof(PkClearChatCommandPlugIn), pkSaved, pkActive);
            this._castleSiegeServerEdit = PlugInSettingsEdit.Of(typeof(CastleSiegePlugIn), csSaved, csActive);

            GensConfiguration? gensSaved = null;
            if (!this.IsClassicSeason)
            {
                var (_, gActive, gSaved) = await PlugInSettings.ReadStoredAsync<GensConfiguration>(persistence, typeof(GensFeaturePlugIn), cancellationToken).ConfigureAwait(true);
                this._gensActive = gActive;
                this._gensEdit = PlugInSettingsEdit.Of(typeof(GensFeaturePlugIn), gSaved, gActive);
                gensSaved = gSaved ?? new GensConfiguration();
            }

            this._pvpSiegeState = new ConfigHelperPresetService.PvpSiegeState
            {
                CombatLimits = clSaved ?? new CombatLimitsConfiguration(),
                RateTuning = rtSaved ?? new RateTuningConfiguration(),
                PkClear = pkSaved ?? new PkClearChatCommandPlugIn.PKClearConfiguration(),
                Duel = config.DuelConfiguration,
                Gens = gensSaved,
                CastleSiege = config.CastleSiegeConfiguration,
                CastleSiegeServer = csSaved ?? new CastleSiegeServerConfiguration(),
            };
        }
        else
        {
            this._pvpSiegeState = new ConfigHelperPresetService.PvpSiegeState
            {
                CombatLimits = new CombatLimitsConfiguration(),
                RateTuning = new RateTuningConfiguration(),
                PkClear = new PkClearChatCommandPlugIn.PKClearConfiguration(),
                Duel = config.DuelConfiguration,
                Gens = this.IsClassicSeason ? null : new GensConfiguration(),
                CastleSiege = config.CastleSiegeConfiguration,
                CastleSiegeServer = new CastleSiegeServerConfiguration(),
            };
        }

        this.SyncPvpSiegeFieldsFromState();
        this._pvpSiegeRollbackSnapshot = null;
        this._pvpSiegeDirty = false;
    }

    private void SyncPvpSiegeFieldsFromState()
    {
        if (this._pvpSiegeState.CombatLimits is { } cl)
        {
            this._pvpCombatLimitsEnabled = cl.Enabled;
            this._pvpDamageReductionPercent = Math.Clamp(cl.PvpDamageReductionPercent, ConfigHelperPresetService.MinDamageReductionPercent, ConfigHelperPresetService.MaxDamageReductionPercent);
            this._pvpSiegeDamageReductionPercent = Math.Clamp(cl.CastleSiegeDamageReductionPercent, ConfigHelperPresetService.MinDamageReductionPercent, ConfigHelperPresetService.MaxDamageReductionPercent);
            this._pvpMaxDamagePerHit = Math.Clamp(cl.MaxDamagePerHit, ConfigHelperPresetService.MinMaxDamagePerHit, ConfigHelperPresetService.MaxMaxDamagePerHit);
        }

        if (this._pvpSiegeState.RateTuning is { } rt && rt.ClassDamageRates.Count > 0)
        {
            this._pvpClassDamagePercent = Math.Clamp(
                (int)Math.Round(rt.ClassDamageRates.Average(c => c.PvpDamagePercent)),
                ConfigHelperPresetService.MinPvpClassDamagePercent,
                ConfigHelperPresetService.MaxPvpClassDamagePercent);
        }

        if (this._pvpSiegeState.PkClear is { } pk)
        {
            this._pkClearZenCostPerKill = Math.Clamp(pk.ZenCostPerKill, ConfigHelperPresetService.MinPkClearZenCost, ConfigHelperPresetService.MaxPkClearZenCost);
            this._pkClearAllowRegularPlayers = pk.AllowRegularPlayers;
        }

        if (this._pvpSiegeState.Duel is { } duel)
        {
            this._duelMaxScore = Math.Clamp(duel.MaximumScore, ConfigHelperPresetService.MinDuelMaxScore, ConfigHelperPresetService.MaxDuelMaxScore);
            this._duelEntranceFee = Math.Clamp(duel.EntranceFee, ConfigHelperPresetService.MinDuelEntranceFee, ConfigHelperPresetService.MaxDuelEntranceFee);
            this._duelMinLevel = Math.Clamp(duel.MinimumCharacterLevel, ConfigHelperPresetService.MinCharacterRuleLevel, ConfigHelperPresetService.MaxCharacterRuleLevel);
            this._duelMaxSpectators = Math.Clamp(duel.MaximumSpectatorsPerDuelRoom, ConfigHelperPresetService.MinDuelSpectators, ConfigHelperPresetService.MaxDuelSpectators);
        }

        if (!this.IsClassicSeason && this._pvpSiegeState.Gens is { } gens)
        {
            this._gensMinLevel = Math.Clamp(gens.MinimumLevel, ConfigHelperPresetService.MinCharacterRuleLevel, ConfigHelperPresetService.MaxCharacterRuleLevel);
            this._gensStartingContribution = Math.Clamp(gens.StartingContribution, ConfigHelperPresetService.MinGensStartingContribution, ConfigHelperPresetService.MaxGensStartingContribution);
            this._gensRejoinWaitHours = Math.Clamp((int)Math.Round(gens.RejoinWaitTime.TotalHours), ConfigHelperPresetService.MinGensRejoinWaitHours, ConfigHelperPresetService.MaxGensRejoinWaitHours);
            this._gensRewardStartDay = Math.Clamp(gens.RewardStartDay, ConfigHelperPresetService.MinGensRewardDay, ConfigHelperPresetService.MaxGensRewardDay);
            this._gensRewardEndDay = Math.Clamp(gens.RewardEndDay, this._gensRewardStartDay, ConfigHelperPresetService.MaxGensRewardDay);
            this._gensRankingIntervalHours = Math.Clamp((int)Math.Round(gens.RankingInterval.TotalHours), ConfigHelperPresetService.MinGensRankingIntervalHours, ConfigHelperPresetService.MaxGensRankingIntervalHours);
            this._gensAllowPartyWithOtherGens = gens.AllowPartyWithOtherGens;
            this._gensRankContributionMultiplier = 1.00;
            this._gensRewardCountMultiplier = 1.00;
        }

        if (this._pvpSiegeState.CastleSiege is { } siege)
        {
            this._siegeEnabled = siege.Enabled;
            this._siegeCrownHoldSeconds = Math.Clamp(siege.CrownHoldTimeSeconds, ConfigHelperPresetService.MinSiegeCrownHoldSeconds, ConfigHelperPresetService.MaxSiegeCrownHoldSeconds);
            this._siegeRegisterMinLevel = Math.Clamp(siege.RegisterMinLevel, ConfigHelperPresetService.MinCharacterRuleLevel, ConfigHelperPresetService.MaxCharacterRuleLevel);
            this._siegeRegisterMinMembers = Math.Clamp(siege.RegisterMinMembers, ConfigHelperPresetService.MinSiegeRegisterMembers, ConfigHelperPresetService.MaxSiegeRegisterMembers);
            this._siegeMaxAttackingGuilds = Math.Clamp(siege.MaxAttackingGuilds, ConfigHelperPresetService.MinSiegeMaxAttackingGuilds, ConfigHelperPresetService.MaxSiegeMaxAttackingGuilds);
            this._siegeLordsMixEnabled = siege.LordsMixEnabled;
            this._siegeLordsMixLimit = Math.Clamp(siege.LordsMixLimit, ConfigHelperPresetService.MinSiegeLordsMixLimit, ConfigHelperPresetService.MaxSiegeLordsMixLimit);

            if (siege.StateSchedule?.FirstOrDefault(e => e.State == CastleSiegeState.Start) is { } startEntry)
            {
                this._siegeBattleDay = startEntry.DayOfWeek;
                this._siegeBattleTimeText = $"{startEntry.Hour:00}:{startEntry.Minute:00}";
            }
        }

        if (this._pvpSiegeState.CastleSiegeServer is { } siegeServer)
        {
            this._siegeOpposingDamageReductionPercent = Math.Clamp(siegeServer.OpposingSideDamageReductionPercent, ConfigHelperPresetService.MinDamageReductionPercent, ConfigHelperPresetService.MaxDamageReductionPercent);
        }
    }

    private void SelectPvpSiegePreset(ConfigHelperPresetService.PvpSiegePresetDefinition preset)
    {
        this._selectedPvpSiegePresetId = preset.Id;
        var o = preset.Options;
        this._pvpCombatLimitsEnabled = o.CombatLimitsEnabled;
        this._pvpDamageReductionPercent = o.PvpDamageReductionPercent;
        this._pvpSiegeDamageReductionPercent = o.CastleSiegeDamageReductionPercent;
        this._pvpMaxDamagePerHit = o.MaxDamagePerHit;
        this._pvpClassDamagePercent = o.PvpClassDamagePercent;
        this._pkClearZenCostPerKill = o.PkClearZenCostPerKill;
        this._pkClearAllowRegularPlayers = o.PkClearAllowRegularPlayers;
        this._duelMaxScore = o.DuelMaxScore;
        this._duelEntranceFee = o.DuelEntranceFee;
        this._duelMinLevel = o.DuelMinLevel;
        this._duelMaxSpectators = o.DuelMaxSpectators;
        this._gensMinLevel = o.GensMinLevel;
        this._gensStartingContribution = o.GensStartingContribution;
        this._gensRejoinWaitHours = o.GensRejoinWaitHours;
        this._gensRewardStartDay = o.GensRewardStartDay;
        this._gensRewardEndDay = o.GensRewardEndDay;
        this._gensRankingIntervalHours = o.GensRankingIntervalHours;
        this._gensRankContributionMultiplier = o.GensRankContributionMultiplier;
        this._gensRewardCountMultiplier = o.GensRewardCountMultiplier;
        this._gensAllowPartyWithOtherGens = o.GensAllowPartyWithOtherGens;
        this._siegeEnabled = o.SiegeEnabled;
        this._siegeCrownHoldSeconds = o.SiegeCrownHoldSeconds;
        this._siegeRegisterMinLevel = o.SiegeRegisterMinLevel;
        this._siegeRegisterMinMembers = o.SiegeRegisterMinMembers;
        this._siegeMaxAttackingGuilds = o.SiegeMaxAttackingGuilds;
        this._siegeLordsMixEnabled = o.SiegeLordsMixEnabled;
        this._siegeLordsMixLimit = o.SiegeLordsMixLimit;
        this._siegeOpposingDamageReductionPercent = o.SiegeOpposingDamageReductionPercent;
        this._siegeBattleDay = o.SiegeBattleDay;
        this._siegeBattleTimeText = $"{o.SiegeBattleHour:00}:{o.SiegeBattleMinute:00}";
    }

    private ConfigHelperPresetService.PvpSiegeTuningOptions CurrentPvpSiegeOptions(out bool validBattleTime)
    {
        validBattleTime = TimeOnly.TryParseExact(this._siegeBattleTimeText, ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed);
        var battleHour = validBattleTime ? parsed.Hour : -1;
        var battleMinute = validBattleTime ? parsed.Minute : -1;
        return new ConfigHelperPresetService.PvpSiegeTuningOptions(
            this._pvpCombatLimitsEnabled,
            this._pvpDamageReductionPercent,
            this._pvpSiegeDamageReductionPercent,
            this._pvpMaxDamagePerHit,
            this._pvpClassDamagePercent,
            this._pkClearZenCostPerKill,
            this._pkClearAllowRegularPlayers,
            this._duelMaxScore,
            this._duelEntranceFee,
            this._duelMinLevel,
            this._duelMaxSpectators,
            this._gensMinLevel,
            this._gensStartingContribution,
            this._gensRejoinWaitHours,
            this._gensRewardStartDay,
            this._gensRewardEndDay,
            this._gensRankingIntervalHours,
            this._gensRankContributionMultiplier,
            this._gensRewardCountMultiplier,
            this._gensAllowPartyWithOtherGens,
            this._siegeEnabled,
            this._siegeCrownHoldSeconds,
            this._siegeRegisterMinLevel,
            this._siegeRegisterMinMembers,
            this._siegeMaxAttackingGuilds,
            this._siegeLordsMixEnabled,
            this._siegeLordsMixLimit,
            this._siegeOpposingDamageReductionPercent,
            this._siegeBattleDay,
            battleHour,
            battleMinute);
    }

    private ConfigHelperPresetService.PvpSiegePresetPreview BuildPvpSiegePreview()
    {
        var opts = this.CurrentPvpSiegeOptions(out var validTime);
        if (!validTime)
        {
            opts = opts with { SiegeBattleHour = 20, SiegeBattleMinute = 0 };
        }

        return ConfigHelperPresetService.PreviewPvpSiegeTuning(this._pvpSiegeState, opts, this.IsClassicSeason, IsVi);
    }

    private void ApplyPvpSiegePreset()
    {
        if (!this.EnsureOverwriteConfirmedForSection("pvpSiege"))
        {
            return;
        }

        var opts = this.CurrentPvpSiegeOptions(out var validTime);
        if (!validTime)
        {
            this.SetStatus(
                L("Castle Siege battle start time must be in HH:mm format (00:00 – 23:59).", "Giờ bắt đầu Công thành phải theo định dạng HH:mm (00:00 – 23:59)."),
                isError: true);
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        var result = ConfigHelperPresetService.ApplyPvpSiegeTuning(this._pvpSiegeState, opts, this.IsClassicSeason, IsVi);
        if (!result.Success)
        {
            this.SetStatus(result.ErrorMessage ?? L("Invalid PvP / Siege tuning values.", "Thông số PvP / Công thành không hợp lệ."), isError: true);
            return;
        }

        this._pvpSiegeRollbackSnapshot = result.RollbackSnapshot;
        this._pvpSiegeDirty = true;
        this.MarkSectionSyncedAfterApply("pvpSiege");
        this.CommitRollbackSnapshotAfterApply(
            before,
            "PvP & Castle Siege",
            "PvP & Công thành",
            $"Applied PvP / Duel / Siege tuning ({result.UpdatedSectionsCount} sections updated).",
            $"Đã áp dụng cấu hình PvP / Thách đấu / Công thành ({result.UpdatedSectionsCount} mục được cập nhật).");
        this.SetStatus(
            L($"Applied PvP / Duel / Siege tuning ({result.UpdatedSectionsCount} sections updated). Click Save Changes to persist.",
              $"Đã áp dụng cấu hình PvP / Thách đấu / Công thành ({result.UpdatedSectionsCount} mục được cập nhật). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ResetPvpSiegeDefaults()
    {
        var result = ConfigHelperPresetService.ResetPvpSiegeToDefaults(this._pvpSiegeState, this.IsClassicSeason);
        this._pvpSiegeRollbackSnapshot = result.RollbackSnapshot;
        this._pvpSiegeDirty = true;
        this.SelectPvpSiegePreset(ConfigHelperPresetService.PvpSiegePresets[0]);
        this.SetStatus(
            L("Reset PvP, PK Clear, Duel, Gens, and Castle Siege settings to Classic Retail defaults. Click Save Changes to persist.",
              "Đã khôi phục PvP, Rửa tội, Thách đấu, Gens và Công thành về mặc định Classic Retail. Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void RollbackPvpSiegePreset()
    {
        if (this._pvpSiegeRollbackSnapshot is null)
        {
            return;
        }

        var restored = ConfigHelperPresetService.RollbackPvpSiegeSnapshot(this._pvpSiegeState, this._pvpSiegeRollbackSnapshot, this.IsClassicSeason);
        this._pvpSiegeRollbackSnapshot = null;
        this._pvpSiegeDirty = true;
        this.SyncPvpSiegeFieldsFromState();
        this.SetStatus(
            L($"Rolled back {restored} PvP / Siege configuration sections.",
              $"Đã hoàn tác {restored} mục cấu hình PvP / Công thành."),
            isError: false);
    }

    private async Task LoadEconomyStateAsync(GameConfiguration config, CancellationToken cancellationToken)
    {
        if (this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider persistence)
        {
            var (_, psActive, psSaved) = await PlugInSettings.ReadStoredAsync<PlayerShopCurrenciesConfiguration>(persistence, typeof(PlayerShopCurrenciesFeaturePlugIn), cancellationToken).ConfigureAwait(true);
            var (_, gpActive, gpSaved) = await PlugInSettings.ReadStoredAsync<GoblinPointsForPlayTimeConfiguration>(persistence, typeof(GoblinPointsForPlayTimePlugIn), cancellationToken).ConfigureAwait(true);
            var (_, aucActive, aucSaved) = await PlugInSettings.ReadStoredAsync<AuctionConfiguration>(persistence, typeof(ItemAuctionPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, mktActive, mktSaved) = await PlugInSettings.ReadStoredAsync<MarketConfiguration>(persistence, typeof(MarketPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, escActive, escSaved) = await PlugInSettings.ReadStoredAsync<EscrowConfiguration>(persistence, typeof(EscrowContractsPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, mvActive, mvSaved) = await PlugInSettings.ReadStoredAsync<MultiVaultConfiguration>(persistence, typeof(MultiVaultPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, otActive, otSaved) = await PlugInSettings.ReadStoredAsync<OfflineTradeConfiguration>(persistence, typeof(OfflineTradePlugIn), cancellationToken).ConfigureAwait(true);

            this._playerShopActive = psActive;
            this._goblinPointsActive = gpActive;
            this._auctionActive = aucActive;
            this._marketActive = mktActive;
            this._escrowActive = escActive;
            this._multiVaultActive = mvActive;
            this._offlineTradeActive = otActive;

            this._playerShopEdit = PlugInSettingsEdit.Of(typeof(PlayerShopCurrenciesFeaturePlugIn), psSaved, psActive);
            this._goblinPointsEdit = PlugInSettingsEdit.Of(typeof(GoblinPointsForPlayTimePlugIn), gpSaved, gpActive);
            this._auctionEdit = PlugInSettingsEdit.Of(typeof(ItemAuctionPlugIn), aucSaved, aucActive);
            this._marketEdit = PlugInSettingsEdit.Of(typeof(MarketPlugIn), mktSaved, mktActive);
            this._escrowEdit = PlugInSettingsEdit.Of(typeof(EscrowContractsPlugIn), escSaved, escActive);
            this._multiVaultEdit = PlugInSettingsEdit.Of(typeof(MultiVaultPlugIn), mvSaved, mvActive);
            this._offlineTradeEdit = PlugInSettingsEdit.Of(typeof(OfflineTradePlugIn), otSaved, otActive);

            this._economyState = new ConfigHelperPresetService.EconomyState
            {
                GameConfiguration = config,
                RateTuning = this._pvpSiegeState.RateTuning,
                PlayerShopCurrencies = psSaved ?? new PlayerShopCurrenciesConfiguration(),
                GoblinPoints = gpSaved ?? new GoblinPointsForPlayTimeConfiguration(),
                Auction = aucSaved ?? new AuctionConfiguration(),
                Market = mktSaved ?? new MarketConfiguration(),
                Escrow = escSaved ?? new EscrowConfiguration(),
                MultiVault = mvSaved ?? new MultiVaultConfiguration(),
                OfflineTrade = otSaved ?? new OfflineTradeConfiguration(),
            };
        }
        else
        {
            this._economyState = new ConfigHelperPresetService.EconomyState
            {
                GameConfiguration = config,
                RateTuning = this._pvpSiegeState.RateTuning,
                PlayerShopCurrencies = new PlayerShopCurrenciesConfiguration(),
                GoblinPoints = new GoblinPointsForPlayTimeConfiguration(),
                Auction = new AuctionConfiguration(),
                Market = new MarketConfiguration(),
                Escrow = new EscrowConfiguration(),
                MultiVault = new MultiVaultConfiguration(),
                OfflineTrade = new OfflineTradeConfiguration(),
            };
        }

        this.SyncEconomyFieldsFromState();
        this._economyRollbackSnapshot = null;
        this._economyDirty = false;
    }

    private void SyncEconomyFieldsFromState()
    {
        if (this._economyState.GameConfiguration is { } gc)
        {
            this._ecoMaxInventoryMoney = gc.MaximumInventoryMoney;
            this._ecoMaxVaultMoney = gc.MaximumVaultMoney;
            this._ecoClampMoneyOnPickup = gc.ClampMoneyOnPickup;
        }

        if (this._economyState.RateTuning is { } rt)
        {
            this._ecoZenDropMultiplierPercent = rt.ZenDropMultiplierPercent;
        }

        if (this._economyState.PlayerShopCurrencies is { } shop)
        {
            this._ecoShopMaxCoinAmount = shop.MaximumCoinAmount;
            this._ecoShopMaxItemAmount = shop.MaximumItemAmount;
        }

        if (this._economyState.GoblinPoints is { } gp)
        {
            this._ecoGoblinPointsPerInterval = gp.Points;
        }

        if (this._economyState.Auction is { } auction)
        {
            this._ecoAuctionFeePercent = auction.FeePercent;
            this._ecoAuctionListingZenFee = auction.ListingZenFee;
            this._ecoMaxAuctionsPerAccount = auction.MaxAuctionsPerAccount;
        }

        if (this._economyState.Market is { } market)
        {
            this._ecoMarketFeePercent = market.FeePercent;
            this._ecoMarketListingZenFee = market.ListingZenFee;
            this._ecoMaxMarketListingsPerAccount = market.MaxListingsPerAccount;
        }

        if (this._economyState.Escrow is { } escrow)
        {
            this._ecoEscrowFeePercent = escrow.FeePercent;
        }

        if (this._economyState.MultiVault is { } vault)
        {
            this._ecoDefaultVaultCount = vault.DefaultVaultCount;
            this._ecoMaxVaultsPerAccount = vault.MaxVaultsPerAccount;
            this._ecoVipExtraVaults = vault.VipExtraVaults;
            this._ecoPurchaseExtraVaultCost = vault.PurchaseExtraVaultCost;
        }

        if (this._economyState.OfflineTrade is { } offtrade)
        {
            this._ecoOfflineTradeMaxDurationHours = offtrade.MaxDurationHours;
            this._ecoOfflineTradeOpenFeeZen = offtrade.OpenFeeZen;
            this._ecoOfflineTradeMinimumLevel = offtrade.MinimumLevel;
            this._ecoOfflineTradeAllowCoinCurrencies = offtrade.AllowCoinCurrencies;
        }
    }

    private void SelectEconomyPreset(ConfigHelperPresetService.EconomyPresetDefinition preset)
    {
        this._selectedEconomyPresetId = preset.Id;
        var o = preset.Options;
        this._ecoMaxInventoryMoney = o.MaxInventoryMoney;
        this._ecoMaxVaultMoney = o.MaxVaultMoney;
        this._ecoClampMoneyOnPickup = o.ClampMoneyOnPickup;
        this._ecoZenDropMultiplierPercent = o.ZenDropMultiplierPercent;
        this._ecoShopMaxCoinAmount = o.ShopMaxCoinAmount;
        this._ecoShopMaxItemAmount = o.ShopMaxItemAmount;
        this._ecoGoblinPointsPerInterval = o.GoblinPointsPerInterval;
        this._ecoAuctionFeePercent = o.AuctionFeePercent;
        this._ecoAuctionListingZenFee = o.AuctionListingZenFee;
        this._ecoMaxAuctionsPerAccount = o.MaxAuctionsPerAccount;
        this._ecoMarketFeePercent = o.MarketFeePercent;
        this._ecoMarketListingZenFee = o.MarketListingZenFee;
        this._ecoMaxMarketListingsPerAccount = o.MaxMarketListingsPerAccount;
        this._ecoEscrowFeePercent = o.EscrowFeePercent;
        this._ecoDefaultVaultCount = o.DefaultVaultCount;
        this._ecoMaxVaultsPerAccount = o.MaxVaultsPerAccount;
        this._ecoVipExtraVaults = o.VipExtraVaults;
        this._ecoPurchaseExtraVaultCost = o.PurchaseExtraVaultCost;
        this._ecoOfflineTradeMaxDurationHours = o.OfflineTradeMaxDurationHours;
        this._ecoOfflineTradeOpenFeeZen = o.OfflineTradeOpenFeeZen;
        this._ecoOfflineTradeMinimumLevel = o.OfflineTradeMinimumLevel;
        this._ecoOfflineTradeAllowCoinCurrencies = o.OfflineTradeAllowCoinCurrencies;
        this._ecoBlessDropMultiplier = o.BlessDropMultiplier;
        this._ecoSoulDropMultiplier = o.SoulDropMultiplier;
        this._ecoChaosDropMultiplier = o.ChaosDropMultiplier;
        this._ecoLifeDropMultiplier = o.LifeDropMultiplier;
        this._ecoCreationDropMultiplier = o.CreationDropMultiplier;
    }

    private ConfigHelperPresetService.EconomyTuningOptions CurrentEconomyOptions() =>
        new(
            this._ecoMaxInventoryMoney,
            this._ecoMaxVaultMoney,
            this._ecoClampMoneyOnPickup,
            this._ecoZenDropMultiplierPercent,
            this._ecoShopMaxCoinAmount,
            this._ecoShopMaxItemAmount,
            this._ecoGoblinPointsPerInterval,
            this._ecoAuctionFeePercent,
            this._ecoAuctionListingZenFee,
            this._ecoMaxAuctionsPerAccount,
            this._ecoMarketFeePercent,
            this._ecoMarketListingZenFee,
            this._ecoMaxMarketListingsPerAccount,
            this._ecoEscrowFeePercent,
            this._ecoDefaultVaultCount,
            this._ecoMaxVaultsPerAccount,
            this._ecoVipExtraVaults,
            this._ecoPurchaseExtraVaultCost,
            this._ecoOfflineTradeMaxDurationHours,
            this._ecoOfflineTradeOpenFeeZen,
            this._ecoOfflineTradeMinimumLevel,
            this._ecoOfflineTradeAllowCoinCurrencies,
            this._ecoBlessDropMultiplier,
            this._ecoSoulDropMultiplier,
            this._ecoChaosDropMultiplier,
            this._ecoLifeDropMultiplier,
            this._ecoCreationDropMultiplier);

    private ConfigHelperPresetService.EconomyPresetPreview BuildEconomyPreview() =>
        ConfigHelperPresetService.PreviewEconomyTuning(this._economyState, this.CurrentEconomyOptions(), IsVi);

    private void ApplyEconomyPreset()
    {
        if (!this.EnsureOverwriteConfirmedForSection("economy"))
        {
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        var result = ConfigHelperPresetService.ApplyEconomyTuning(this._economyState, this.CurrentEconomyOptions(), IsVi);
        if (!result.Success)
        {
            this.SetStatus(result.ErrorMessage ?? L("Invalid economy tuning values.", "Thông số kinh tế không hợp lệ."), isError: true);
            return;
        }

        this._economyRollbackSnapshot = result.RollbackSnapshot;
        this._economyDirty = true;
        this.MarkSectionSyncedAfterApply("economy");
        this.CommitRollbackSnapshotAfterApply(
            before,
            "Economy & Trade",
            "Kinh tế & Giao dịch",
            $"Applied economy tuning ({result.UpdatedSectionsCount} sections, {result.UpdatedJewelGroupsCount} jewel drop groups updated).",
            $"Đã áp dụng cấu hình kinh tế ({result.UpdatedSectionsCount} mục, {result.UpdatedJewelGroupsCount} nhóm rơi Ngọc).");
        this.SetStatus(
            L($"Applied economy tuning ({result.UpdatedSectionsCount} sections, {result.UpdatedJewelGroupsCount} jewel drop groups updated). Click Save Changes to persist.",
              $"Đã áp dụng cấu hình kinh tế ({result.UpdatedSectionsCount} mục, {result.UpdatedJewelGroupsCount} nhóm rơi Ngọc). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ResetEconomyDefaults()
    {
        var result = ConfigHelperPresetService.ResetEconomyToDefaults(this._economyState);
        this._economyRollbackSnapshot = result.RollbackSnapshot;
        this._economyDirty = true;
        this.SelectEconomyPreset(ConfigHelperPresetService.EconomyPresets[0]);
        this.SetStatus(
            L("Reset Economy, Currency Caps, Trade/Auction Fees & Jewel Rates to Classic Retail defaults. Click Save Changes to persist.",
              "Đã khôi phục Kinh tế, Trần tiền tệ, Thuế giao dịch & Tỉ lệ Ngọc về mặc định Classic Retail. Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void RollbackEconomyPreset()
    {
        if (this._economyRollbackSnapshot is null)
        {
            return;
        }

        var restored = ConfigHelperPresetService.RollbackEconomySnapshot(this._economyState, this._economyRollbackSnapshot);
        this._economyRollbackSnapshot = null;
        this._economyDirty = true;
        this.SyncEconomyFieldsFromState();
        this.SetStatus(
            L($"Rolled back {restored} economy configuration sections.",
              $"Đã hoàn tác {restored} mục cấu hình kinh tế."),
            isError: false);
    }

    private string EffectiveExpSummary
    {
        get
        {
            var baseRate = this._progExperienceRate > 0 ? this._progExperienceRate : 1.0;
            if (this._serverExpMultipliers.Count == 0)
            {
                return L(
                    "Multiplies with each server's EXP rate in Servers.",
                    "Nhân với hệ số EXP riêng của từng server ở trang Server.");
            }

            if (this._serverExpMultipliers.Count == 1)
            {
                var srv = this._serverExpMultipliers[0];
                var srvRate = srv.ExperienceRate > 0 ? srv.ExperienceRate : 1.0;
                var total = Math.Round(baseRate * srvRate, 2);
                var expr = $"{baseRate.ToString("0.##", CultureInfo.InvariantCulture)} × {srvRate.ToString("0.##", CultureInfo.InvariantCulture)} = {total.ToString("0.##", CultureInfo.InvariantCulture)}×";
                return L($"Players get: {expr}", $"Thực nhận: {expr}");
            }

            var parts = this._serverExpMultipliers.Select(srv =>
            {
                var srvRate = srv.ExperienceRate > 0 ? srv.ExperienceRate : 1.0;
                var total = Math.Round(baseRate * srvRate, 2);
                return $"#{srv.ServerId + 1}: {baseRate.ToString("0.##", CultureInfo.InvariantCulture)} × {srvRate.ToString("0.##", CultureInfo.InvariantCulture)} = {total.ToString("0.##", CultureInfo.InvariantCulture)}×";
            });
            var joined = string.Join(" · ", parts);
            return L($"Players get: {joined}", $"Thực nhận: {joined}");
        }
    }

    private IEnumerable<ConfigHelperPresetService.ClassProgressionRow> VisibleProgressionClassRows =>
        this.IsClassicSeason
            ? this._progClassRows.Where(r => !ConfigHelperPresetService.IsClassicHiddenClassLine(r.ClassLine))
            : this._progClassRows;

    private async Task LoadProgressionStateAsync(GameConfiguration config, CancellationToken cancellationToken)
    {
        if (this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider persistence)
        {
            var (_, resetActive, resetSaved) = await PlugInSettings.ReadStoredAsync<ResetOptionsConfiguration>(
                persistence,
                typeof(ResetOptionsPlugIn),
                cancellationToken).ConfigureAwait(true);
            this._resetOptionsActive = resetActive;
            this._resetOptionsEdit = PlugInSettingsEdit.Of(typeof(ResetOptionsPlugIn), resetSaved, resetActive);

            this._progressionState = new ConfigHelperPresetService.ProgressionState
            {
                GameConfiguration = config,
                ResetOptions = resetSaved ?? new ResetOptionsConfiguration(),
                RateTuning = this._pvpSiegeState.RateTuning ?? new RateTuningConfiguration(),
            };
        }
        else
        {
            this._progressionState = new ConfigHelperPresetService.ProgressionState
            {
                GameConfiguration = config,
                ResetOptions = new ResetOptionsConfiguration(),
                RateTuning = this._pvpSiegeState.RateTuning ?? new RateTuningConfiguration(),
            };
        }

        this._serverExpMultipliers = [];
        if (this.Services?.GetService(typeof(ServerSettingsOperations)) is ServerSettingsOperations serverSettingsOps)
        {
            try
            {
                var loadedServers = await serverSettingsOps.LoadAsync(cancellationToken).ConfigureAwait(true);
                this._serverExpMultipliers = [.. loadedServers.Select(s => (s.ServerId, (double)(s.ExperienceRate > 0f ? s.ExperienceRate : 1f)))];
            }
            catch (Exception ex)
            {
                // Leave empty; hint falls back to explaining the multiplication.
                this.Logger?.LogDebug(ex, "Could not load per-server EXP rates for ConfigHelper.");
            }
        }

        this.SyncProgressionFieldsFromState();
        this._progressionRollbackSnapshot = null;
        this._progressionDirty = false;
    }

    private void SyncProgressionFieldsFromState()
    {
        if (this._progressionState.GameConfiguration is { } gc)
        {
            this._progExperienceRate = gc.ExperienceRate > 0f
                ? Math.Clamp(Math.Round(gc.ExperienceRate, 2), ConfigHelperPresetService.MinExperienceRate, ConfigHelperPresetService.MaxExperienceRate)
                : 1.0;
            this._progMaximumLevel = gc.MaximumLevel > 0
                ? Math.Clamp((int)gc.MaximumLevel, ConfigHelperPresetService.MinMaxLevel, ConfigHelperPresetService.MaxMaxLevel)
                : 400;
            this._progPreventExpOverflow = gc.PreventExperienceOverflow;

            if (!this.IsClassicSeason)
            {
                this._progMasterExperienceRate = gc.MasterExperienceRate > 0f
                    ? Math.Clamp(Math.Round(gc.MasterExperienceRate, 2), ConfigHelperPresetService.MinExperienceRate, ConfigHelperPresetService.MaxExperienceRate)
                    : 1.0;
                this._progMaximumMasterLevel = Math.Clamp((int)gc.MaximumMasterLevel, ConfigHelperPresetService.MinMaxMasterLevel, ConfigHelperPresetService.MaxMaxMasterLevel);
                this._progMinMonsterLevelForMasterExp = gc.MinimumMonsterLevelForMasterExperience > 0
                    ? Math.Clamp((int)gc.MinimumMonsterLevelForMasterExperience, ConfigHelperPresetService.MinMasterMonsterLevel, ConfigHelperPresetService.MaxMasterMonsterLevel)
                    : 95;
            }
        }

        if (this._progressionState.ResetOptions is { } reset)
        {
            this._progMaximumResets = Math.Clamp(reset.MaximumResets, 0, ConfigHelperPresetService.MaxMaximumResets);
            var t1 = reset.Tiers.ElementAtOrDefault(0);
            var t2 = reset.Tiers.ElementAtOrDefault(1);
            var t3 = reset.Tiers.ElementAtOrDefault(2);
            if (t1 is not null)
            {
                this._progTier1RequiredLevel = Math.Clamp(t1.RequiredLevel, ConfigHelperPresetService.MinResetRequiredLevel, ConfigHelperPresetService.MaxResetRequiredLevel);
                this._progTier1LevelAfterReset = Math.Clamp(t1.LevelAfterReset, ConfigHelperPresetService.MinLevelAfterReset, ConfigHelperPresetService.MaxLevelAfterReset);
                this._progTier1Zen = Math.Clamp(t1.Zen, 0, ConfigHelperPresetService.MaxResetZenCost);
                this._progTier1ZenTimesReset = t1.ZenTimesResetNumber;
                this._progTier1Points = Math.Clamp(t1.Points, 0, ConfigHelperPresetService.MaxPointsPerReset);
                this._progTier1DailyLimit = Math.Clamp(t1.DailyLimit, 0, ConfigHelperPresetService.MaxDailyResets);
            }

            if (t2 is not null)
            {
                this._progTier2RequiredLevel = Math.Clamp(t2.RequiredLevel, ConfigHelperPresetService.MinResetRequiredLevel, ConfigHelperPresetService.MaxResetRequiredLevel);
                this._progTier2LevelAfterReset = Math.Clamp(t2.LevelAfterReset, ConfigHelperPresetService.MinLevelAfterReset, ConfigHelperPresetService.MaxLevelAfterReset);
                this._progTier2Zen = Math.Clamp(t2.Zen, 0, ConfigHelperPresetService.MaxResetZenCost);
                this._progTier2ZenTimesReset = t2.ZenTimesResetNumber;
                this._progTier2Points = Math.Clamp(t2.Points, 0, ConfigHelperPresetService.MaxPointsPerReset);
                this._progTier2DailyLimit = Math.Clamp(t2.DailyLimit, 0, ConfigHelperPresetService.MaxDailyResets);
            }

            if (t3 is not null)
            {
                this._progTier3RequiredLevel = Math.Clamp(t3.RequiredLevel, ConfigHelperPresetService.MinResetRequiredLevel, ConfigHelperPresetService.MaxResetRequiredLevel);
                this._progTier3LevelAfterReset = Math.Clamp(t3.LevelAfterReset, ConfigHelperPresetService.MinLevelAfterReset, ConfigHelperPresetService.MaxLevelAfterReset);
                this._progTier3Zen = Math.Clamp(t3.Zen, 0, ConfigHelperPresetService.MaxResetZenCost);
                this._progTier3ZenTimesReset = t3.ZenTimesResetNumber;
                this._progTier3Points = Math.Clamp(t3.Points, 0, ConfigHelperPresetService.MaxPointsPerReset);
                this._progTier3DailyLimit = Math.Clamp(t3.DailyLimit, 0, ConfigHelperPresetService.MaxDailyResets);
            }

            this._progRelifeEnabled = reset.Relife.Enabled;
            this._progRelifeResetsNeeded = Math.Clamp(reset.Relife.ResetsNeeded, ConfigHelperPresetService.MinRelifeResetsNeeded, ConfigHelperPresetService.MaxRelifeResetsNeeded);
            this._progRelifeRequiredLevel = Math.Clamp(reset.Relife.RequiredLevel, ConfigHelperPresetService.MinResetRequiredLevel, ConfigHelperPresetService.MaxResetRequiredLevel);
            this._progRelifeLevelAfterRelife = Math.Clamp(reset.Relife.LevelAfterRelife, ConfigHelperPresetService.MinLevelAfterReset, ConfigHelperPresetService.MaxLevelAfterReset);
            this._progRelifeZen = Math.Clamp(reset.Relife.Zen, 0, ConfigHelperPresetService.MaxResetZenCost);
            this._progRelifePointsPerRelife = Math.Clamp(reset.Relife.PointsPerRelife, 0, ConfigHelperPresetService.MaxPointsPerRelife);
            this._progRelifeMaximumRelifes = Math.Clamp(reset.Relife.MaximumRelifes, 0, ConfigHelperPresetService.MaxMaximumRelifes);
            this._progRelifeDailyLimit = Math.Clamp(reset.Relife.DailyLimit, 0, ConfigHelperPresetService.MaxDailyRelifes);
        }

        var rows = ConfigHelperPresetService.CreateDefaultClassProgressionRows();
        foreach (var row in rows)
        {
            row.PointsPerLevel = ConfigHelperPresetService.ReadClassPointsPerLevel(this._progressionState.GameConfiguration, row.ClassLine, this.IsClassicSeason);
            row.DefensePercent = ConfigHelperPresetService.ReadClassDefensePercent(this._progressionState.GameConfiguration, row.ClassLine, this.IsClassicSeason);
            if (this._progressionState.RateTuning?.ClassDamageRates.FirstOrDefault(c => c.ClassLine == row.ClassLine) is { } rate)
            {
                row.PvpDamagePercent = Math.Clamp(rate.PvpDamagePercent, ConfigHelperPresetService.MinClassMultiplierPercent, ConfigHelperPresetService.MaxClassMultiplierPercent);
                row.PvmDamagePercent = Math.Clamp(rate.PvmDamagePercent, ConfigHelperPresetService.MinClassMultiplierPercent, ConfigHelperPresetService.MaxClassMultiplierPercent);
            }
        }

        this._progClassRows = rows;
    }

    private void SelectProgressionPreset(ConfigHelperPresetService.ProgressionPresetDefinition preset)
    {
        this._selectedProgressionPresetId = preset.Id;
        var o = preset.Options;
        this._progExperienceRate = o.ExperienceRate;
        if (!this.IsClassicSeason)
        {
            this._progMasterExperienceRate = o.MasterExperienceRate;
            this._progMaximumMasterLevel = o.MaximumMasterLevel;
            this._progMinMonsterLevelForMasterExp = o.MinimumMonsterLevelForMasterExperience;
        }

        this._progMaximumLevel = o.MaximumLevel;
        this._progPreventExpOverflow = o.PreventExperienceOverflow;
        this._progMaximumResets = o.MaximumResets;
        this._progTier1RequiredLevel = o.Tier1RequiredLevel;
        this._progTier1LevelAfterReset = o.Tier1LevelAfterReset;
        this._progTier1Zen = o.Tier1Zen;
        this._progTier1ZenTimesReset = o.Tier1ZenTimesResetNumber;
        this._progTier1Points = o.Tier1Points;
        this._progTier1DailyLimit = o.Tier1DailyLimit;
        this._progTier2RequiredLevel = o.Tier2RequiredLevel;
        this._progTier2LevelAfterReset = o.Tier2LevelAfterReset;
        this._progTier2Zen = o.Tier2Zen;
        this._progTier2ZenTimesReset = o.Tier2ZenTimesResetNumber;
        this._progTier2Points = o.Tier2Points;
        this._progTier2DailyLimit = o.Tier2DailyLimit;
        this._progTier3RequiredLevel = o.Tier3RequiredLevel;
        this._progTier3LevelAfterReset = o.Tier3LevelAfterReset;
        this._progTier3Zen = o.Tier3Zen;
        this._progTier3ZenTimesReset = o.Tier3ZenTimesResetNumber;
        this._progTier3Points = o.Tier3Points;
        this._progTier3DailyLimit = o.Tier3DailyLimit;
        this._progRelifeEnabled = o.RelifeEnabled;
        this._progRelifeResetsNeeded = o.RelifeResetsNeeded;
        this._progRelifeRequiredLevel = o.RelifeRequiredLevel;
        this._progRelifeLevelAfterRelife = o.RelifeLevelAfterRelife;
        this._progRelifeZen = o.RelifeZen;
        this._progRelifePointsPerRelife = o.RelifePointsPerRelife;
        this._progRelifeMaximumRelifes = o.RelifeMaximumRelifes;
        this._progRelifeDailyLimit = o.RelifeDailyLimit;
        this._progClassRows = o.ClassRows.Select(r => r.Clone()).ToList();
    }

    private ConfigHelperPresetService.ProgressionTuningOptions CurrentProgressionOptions() =>
        new(
            this._progExperienceRate,
            this._progMasterExperienceRate,
            this._progMaximumLevel,
            this._progMaximumMasterLevel,
            this._progMinMonsterLevelForMasterExp,
            this._progPreventExpOverflow,
            this._progMaximumResets,
            this._progTier1RequiredLevel,
            this._progTier1LevelAfterReset,
            this._progTier1Zen,
            this._progTier1ZenTimesReset,
            this._progTier1Points,
            this._progTier1DailyLimit,
            this._progTier2RequiredLevel,
            this._progTier2LevelAfterReset,
            this._progTier2Zen,
            this._progTier2ZenTimesReset,
            this._progTier2Points,
            this._progTier2DailyLimit,
            this._progTier3RequiredLevel,
            this._progTier3LevelAfterReset,
            this._progTier3Zen,
            this._progTier3ZenTimesReset,
            this._progTier3Points,
            this._progTier3DailyLimit,
            this._progRelifeEnabled,
            this._progRelifeResetsNeeded,
            this._progRelifeRequiredLevel,
            this._progRelifeLevelAfterRelife,
            this._progRelifeZen,
            this._progRelifePointsPerRelife,
            this._progRelifeMaximumRelifes,
            this._progRelifeDailyLimit,
            this._progClassRows);

    private ConfigHelperPresetService.ProgressionPresetPreview BuildProgressionPreview() =>
        ConfigHelperPresetService.PreviewProgressionTuning(
            this._progressionState,
            this.CurrentProgressionOptions(),
            this.IsClassicSeason,
            IsVi);

    private void ApplyProgressionPreset()
    {
        if (!this.EnsureOverwriteConfirmedForSection("progression"))
        {
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        var result = ConfigHelperPresetService.ApplyProgressionTuning(
            this._progressionState,
            this.CurrentProgressionOptions(),
            this.IsClassicSeason,
            IsVi);
        if (!result.Success)
        {
            this.SetStatus(result.ErrorMessage ?? L("Invalid progression tuning values.", "Thông số tiến trình không hợp lệ."), isError: true);
            return;
        }

        this._progressionRollbackSnapshot = result.RollbackSnapshot;
        this._progressionDirty = true;
        this.MarkSectionSyncedAfterApply("progression");
        this.CommitRollbackSnapshotAfterApply(
            before,
            "EXP, Reset & Relife",
            "EXP, Reset & Relife",
            $"Applied progression tuning ({result.UpdatedSectionsCount} sections, {result.UpdatedClassesCount} classes updated).",
            $"Đã áp dụng cấu hình tiến trình ({result.UpdatedSectionsCount} mục, {result.UpdatedClassesCount} lớp nhân vật).");
        this.SetStatus(
            L($"Applied progression tuning ({result.UpdatedSectionsCount} sections, {result.UpdatedClassesCount} classes updated). Click Save Changes to persist.",
              $"Đã áp dụng cấu hình tiến trình ({result.UpdatedSectionsCount} mục, {result.UpdatedClassesCount} lớp nhân vật). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ResetProgressionDefaults()
    {
        var result = ConfigHelperPresetService.ResetProgressionToDefaults(this._progressionState, this.IsClassicSeason);
        this._progressionRollbackSnapshot = result.RollbackSnapshot;
        this._progressionDirty = true;
        this.SelectProgressionPreset(ConfigHelperPresetService.ProgressionPresets[0]);
        this.SetStatus(
            L("Reset Progression, Reset/Relife Curves & Class Multipliers to Classic Hard defaults. Click Save Changes to persist.",
              "Đã khôi phục Tiến trình, Đường cong Reset/Relife & Hệ số Phái về mặc định Cổ Điển Khó. Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void RollbackProgressionPreset()
    {
        if (this._progressionRollbackSnapshot is null)
        {
            return;
        }

        var restored = ConfigHelperPresetService.RollbackProgressionSnapshot(this._progressionState, this._progressionRollbackSnapshot);
        this._progressionRollbackSnapshot = null;
        this._progressionDirty = true;
        this.SyncProgressionFieldsFromState();
        this.SetStatus(
            L($"Rolled back {restored} progression configuration sections.",
              $"Đã hoàn tác {restored} mục cấu hình tiến trình."),
            isError: false);
    }

    private async Task LoadShopVipStateAsync(GameConfiguration config, CancellationToken cancellationToken)
    {
        if (this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider persistence)
        {
            var (_, vipActive, vipSaved) = await PlugInSettings.ReadStoredAsync<VipConfiguration>(
                persistence,
                typeof(VipPlugIn),
                cancellationToken).ConfigureAwait(true);
            this._vipActive = vipActive;
            this._vipEdit = PlugInSettingsEdit.Of(typeof(VipPlugIn), vipSaved, vipActive);

            this._shopVipState = new ConfigHelperPresetService.ShopVipState
            {
                CashShopConfiguration = config.CashShopConfiguration,
                VipConfiguration = vipSaved ?? new VipConfiguration(),
            };
        }
        else
        {
            this._shopVipState = new ConfigHelperPresetService.ShopVipState
            {
                CashShopConfiguration = config.CashShopConfiguration,
                VipConfiguration = new VipConfiguration(),
            };
        }

        this.SyncShopVipFieldsFromState();
        this._shopVipRollbackSnapshot = null;
        this._shopVipDirty = false;
    }

    private void SyncShopVipFieldsFromState()
    {
        if (this._shopVipState.VipConfiguration is { } vip)
        {
            this._shopVipEnabled = vip.Enabled;
            this._shopVipShowChatBadge = vip.ShowChatBadge;

            var bronze = vip.Levels.FirstOrDefault(l => l.Id == 1)?.Offers.FirstOrDefault(o => o.Days == 7);
            var silver = vip.Levels.FirstOrDefault(l => l.Id == 2)?.Offers.FirstOrDefault(o => o.Days == 7);
            var gold = vip.Levels.FirstOrDefault(l => l.Id == 3)?.Offers.FirstOrDefault(o => o.Days == 7);

            if (bronze is not null)
            {
                this._shopVipBronzeWeeklyPrice = Math.Clamp(bronze.Price, ConfigHelperPresetService.MinShopPrice, ConfigHelperPresetService.MaxShopPrice);
            }

            if (silver is not null)
            {
                this._shopVipSilverWeeklyPrice = Math.Clamp(silver.Price, ConfigHelperPresetService.MinShopPrice, ConfigHelperPresetService.MaxShopPrice);
            }

            if (gold is not null)
            {
                this._shopVipGoldWeeklyPrice = Math.Clamp(gold.Price, ConfigHelperPresetService.MinShopPrice, ConfigHelperPresetService.MaxShopPrice);
            }
        }
    }

    private void SelectShopVipPreset(ConfigHelperPresetService.ShopVipPresetDefinition preset)
    {
        this._selectedShopVipPresetId = preset.Id;
        var o = preset.Options;
        this._shopVipGlobalDiscountPercent = o.GlobalDiscountPercent;
        this._shopVipEnabled = o.VipEnabled;
        this._shopVipShowChatBadge = o.VipShowChatBadge;
        this._shopVipBronzeWeeklyPrice = o.VipBronzeWeeklyPrice;
        this._shopVipSilverWeeklyPrice = o.VipSilverWeeklyPrice;
        this._shopVipGoldWeeklyPrice = o.VipGoldWeeklyPrice;
        this._shopCashShopMultiplier = o.CashShopPriceMultiplier;
        this._shopVipItemRows = o.Items.Select(r => r.Clone()).ToList();
    }

    private ConfigHelperPresetService.ShopVipTuningOptions CurrentShopVipOptions() =>
        new(
            GlobalDiscountPercent: this._shopVipGlobalDiscountPercent,
            VipEnabled: this._shopVipEnabled,
            VipShowChatBadge: this._shopVipShowChatBadge,
            VipBronzeWeeklyPrice: this._shopVipBronzeWeeklyPrice,
            VipSilverWeeklyPrice: this._shopVipSilverWeeklyPrice,
            VipGoldWeeklyPrice: this._shopVipGoldWeeklyPrice,
            CashShopPriceMultiplier: this._shopCashShopMultiplier,
            Items: this._shopVipItemRows);

    private ConfigHelperPresetService.ShopVipPresetPreview BuildShopVipPreview() =>
        ConfigHelperPresetService.PreviewShopVipTuning(this._shopVipState, this.CurrentShopVipOptions(), IsVi);

    private void ApplyShopVipPreset()
    {
        if (!this.EnsureOverwriteConfirmedForSection("shopVip"))
        {
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        var result = ConfigHelperPresetService.ApplyShopVipTuning(this._shopVipState, this.CurrentShopVipOptions(), IsVi);
        if (!result.Success)
        {
            this.SetStatus(
                result.ErrorMessage ?? L("Invalid Cash Shop / VIP pricing safety configuration.", "Cấu hình an toàn giá Cash Shop / VIP không hợp lệ."),
                isError: true);
            return;
        }

        this._shopVipRollbackSnapshot = result.RollbackSnapshot;
        this._shopVipDirty = true;
        this.SyncShopVipFieldsFromState();
        this.MarkSectionSyncedAfterApply("shopVip");
        this.CommitRollbackSnapshotAfterApply(
            before,
            "Cash Shop & VIP",
            "Cash Shop & VIP",
            $"Applied Cash Shop, VIP & WebShop pricing safety rules ({result.UpdatedCashShopCount} Cash Shop, {result.UpdatedVipCount} VIP tiers, {result.UpdatedWebShopCount} WebShop items).",
            $"Đã áp dụng quy tắc an toàn giá Cash Shop, VIP & WebShop ({result.UpdatedCashShopCount} Cash Shop, {result.UpdatedVipCount} bậc VIP, {result.UpdatedWebShopCount} mục WebShop).");
        this.SetStatus(
            L($"Applied Cash Shop, VIP & WebShop pricing safety rules ({result.UpdatedCashShopCount} Cash Shop, {result.UpdatedVipCount} VIP tiers, {result.UpdatedWebShopCount} WebShop items). Click Save Changes to persist.",
              $"Đã áp dụng quy tắc an toàn giá Cash Shop, VIP & WebShop ({result.UpdatedCashShopCount} Cash Shop, {result.UpdatedVipCount} bậc VIP, {result.UpdatedWebShopCount} mục WebShop). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ResetShopVipDefaults()
    {
        var result = ConfigHelperPresetService.ResetShopVipToDefaults(this._shopVipState, this._shopVipItemRows);
        this._shopVipRollbackSnapshot = result.RollbackSnapshot;
        this._shopVipGlobalDiscountPercent = 0;
        this._shopCashShopMultiplier = 1.00;
        this._selectedShopVipPresetId = "standard-retail";
        this._shopVipDirty = true;
        this.SyncShopVipFieldsFromState();
        this.SetStatus(
            L("Reset Cash Shop, VIP & WebShop pricing to safe defaults. Click Save Changes to persist.",
              "Đã khôi phục giá Cash Shop, VIP & WebShop về mặc định an toàn. Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void RollbackShopVipPreset()
    {
        if (this._shopVipRollbackSnapshot is null)
        {
            return;
        }

        var restored = ConfigHelperPresetService.RollbackShopVipSnapshot(this._shopVipState, this._shopVipRollbackSnapshot, this._shopVipItemRows);
        this._shopVipRollbackSnapshot = null;
        this._shopVipDirty = true;
        this.SyncShopVipFieldsFromState();
        this.SetStatus(
            L($"Rolled back {restored} Cash Shop, VIP & WebShop pricing entries.",
              $"Đã hoàn tác {restored} mục cấu hình giá Cash Shop, VIP & WebShop."),
            isError: false);
    }

    private ConfigHelperPresetService.SkillTuningOptions CurrentSkillOptions() =>
        new(this._manaMultiplier, this._abilityMultiplier, this._buffDurationMultiplier);

    private ConfigHelperPresetService.DropTuningOptions CurrentDropOptions() =>
        new(
            this._dropChanceMultiplier,
            this._dropScope,
            this._applyGeneralDropSettings,
            this._itemDropDurationSeconds,
            this._moneyDropDurationSeconds,
            this._maxItemOptionLevel,
            this._excellentDropLevelDelta);

    private ConfigHelperPresetService.SkillPresetPreview BuildSkillPreview() =>
        ConfigHelperPresetService.PreviewSkillTuning(this._skills, this.CurrentSkillOptions());

    private ConfigHelperPresetService.DropPresetPreview BuildDropPreview() =>
        this._gameConfiguration is null
            ? new ConfigHelperPresetService.DropPresetPreview(0, 0, 0, [])
            : ConfigHelperPresetService.PreviewDropTuning(this._gameConfiguration, this.CurrentDropOptions());

    private ConfigHelperPresetService.ChaosMixTuningOptions CurrentChaosOptions() =>
        new(this._chaosSuccessMultiplier, this._chaosZenMultiplier, this._chaosMaxSuccessCap, this._chaosScope);

    private ConfigHelperPresetService.MonsterTuningOptions CurrentMonsterOptions() =>
        new(
            this._monsterMapScope,
            this._selectedMonsterMapNumber,
            this._monsterHealthMultiplier,
            this._monsterDamageMultiplier,
            this._monsterDefenseMultiplier);

    private ConfigHelperPresetService.ChaosMixPresetPreview BuildChaosPreview() =>
        this._gameConfiguration is null
            ? new ConfigHelperPresetService.ChaosMixPresetPreview(0, 0, 0, [])
            : ConfigHelperPresetService.PreviewChaosMixTuning(this._gameConfiguration, this.CurrentChaosOptions());

    private ConfigHelperPresetService.MonsterPresetPreview BuildMonsterPreview() =>
        this._gameConfiguration is null
            ? new ConfigHelperPresetService.MonsterPresetPreview(0, 0, [])
            : ConfigHelperPresetService.PreviewMonsterTuning(this._gameConfiguration, this.CurrentMonsterOptions());

    private ConfigHelperPresetService.ScheduleTuningOptions CurrentScheduleOptions()
    {
        var startTime = TimeOnly.TryParseExact(this._scheduleStartTimeText, ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : new TimeOnly(0, 0);
        return new ConfigHelperPresetService.ScheduleTuningOptions(
            this._scheduleTarget,
            this._scheduleIntervalMinutes,
            startTime);
    }

    private ConfigHelperPresetService.SchedulePresetPreview BuildSchedulePreview() =>
        ConfigHelperPresetService.PreviewScheduleTuning(
            this._scheduleState,
            this.CurrentScheduleOptions(),
            this.Clock(),
            TimeZoneInfo.Utc,
            IsVi);

    private void ApplySkillPreset()
    {
        if (!this.EnsureOverwriteConfirmedForSection("skill"))
        {
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        var result = ConfigHelperPresetService.ApplySkillTuning(this._skills, this.CurrentSkillOptions(), IsVi);
        if (!result.Success)
        {
            this.SetStatus(result.ErrorMessage ?? L("Invalid skill preset values.", "Thông số gói kỹ năng không hợp lệ."), isError: true);
            return;
        }

        this.MarkSectionSyncedAfterApply("skill");
        this.CommitRollbackSnapshotAfterApply(
            before,
            "Skill Mana / AG & Buffs",
            "Mana / AG & Buff Kỹ năng",
            $"Applied skill preset ({result.UpdatedManaCount} Mana, {result.UpdatedAbilityCount} AG, {result.UpdatedDurationCount} Buff durations updated).",
            $"Đã áp dụng gói kỹ năng ({result.UpdatedManaCount} Mana, {result.UpdatedAbilityCount} AG, {result.UpdatedDurationCount} thời gian buff).");

        this.SetStatus(
            L($"Applied skill preset ({result.UpdatedManaCount} Mana, {result.UpdatedAbilityCount} AG, {result.UpdatedDurationCount} Buff durations updated). Click Save Changes to persist.",
              $"Đã áp dụng gói kỹ năng ({result.UpdatedManaCount} Mana, {result.UpdatedAbilityCount} AG, {result.UpdatedDurationCount} thời gian buff). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ApplyDropPreset()
    {
        if (this._gameConfiguration is null || !this.EnsureOverwriteConfirmedForSection("drop"))
        {
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        var result = ConfigHelperPresetService.ApplyDropTuning(this._gameConfiguration, this.CurrentDropOptions(), IsVi);
        if (!result.Success)
        {
            this.SetStatus(result.ErrorMessage ?? L("Invalid drop preset values.", "Thông số gói tỉ lệ rơi không hợp lệ."), isError: true);
            return;
        }

        this._rawItemDropDurationSeconds = this._itemDropDurationSeconds;
        this._rawMoneyDropDurationSeconds = this._moneyDropDurationSeconds;
        this._rawMaxItemOptionLevel = this._maxItemOptionLevel;
        this._rawExcellentDropLevelDelta = this._excellentDropLevelDelta;
        this.MarkSectionSyncedAfterApply("drop");
        this.CommitRollbackSnapshotAfterApply(
            before,
            "Item Drop Rates",
            "Tỉ lệ rơi vật phẩm",
            $"Applied drop preset ({result.UpdatedGroupsCount} drop groups updated).",
            $"Đã áp dụng gói tỉ lệ rơi ({result.UpdatedGroupsCount} nhóm rơi được cập nhật).");

        this.SetStatus(
            L($"Applied drop preset ({result.UpdatedGroupsCount} drop groups updated). Click Save Changes to persist.",
              $"Đã áp dụng gói tỉ lệ rơi ({result.UpdatedGroupsCount} nhóm rơi được cập nhật). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ApplyChaosPreset()
    {
        if (this._gameConfiguration is null || !this.EnsureOverwriteConfirmedForSection("chaosMix"))
        {
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        var result = ConfigHelperPresetService.ApplyChaosMixTuning(this._gameConfiguration, this.CurrentChaosOptions(), IsVi);
        if (!result.Success)
        {
            this.SetStatus(result.ErrorMessage ?? L("Invalid Chaos Mix preset values.", "Thông số gói Chaos Mix không hợp lệ."), isError: true);
            return;
        }

        this.MarkSectionSyncedAfterApply("chaosMix");
        this.CommitRollbackSnapshotAfterApply(
            before,
            "Chaos Mix Rates",
            "Tỉ lệ Máy Chaos",
            $"Applied Chaos Mix preset ({result.UpdatedCraftingsCount} recipes updated).",
            $"Đã áp dụng gói Chaos Mix ({result.UpdatedCraftingsCount} công thức được cập nhật).");

        this.SetStatus(
            L($"Applied Chaos Mix preset ({result.UpdatedCraftingsCount} recipes updated). Click Save Changes to persist.",
              $"Đã áp dụng gói Chaos Mix ({result.UpdatedCraftingsCount} công thức được cập nhật). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ApplyMonsterPreset()
    {
        if (this._gameConfiguration is null || !this.EnsureOverwriteConfirmedForSection("monster"))
        {
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        var result = ConfigHelperPresetService.ApplyMonsterTuning(this._gameConfiguration, this.CurrentMonsterOptions(), IsVi);
        if (!result.Success)
        {
            this.SetStatus(result.ErrorMessage ?? L("Invalid monster preset values.", "Thông số gói quái vật không hợp lệ."), isError: true);
            return;
        }

        this.MarkSectionSyncedAfterApply("monster");
        this.CommitRollbackSnapshotAfterApply(
            before,
            "Monster Strength",
            "Sức mạnh Quái vật",
            $"Applied monster preset ({result.UpdatedMonstersCount} monsters across {result.UpdatedMapsCount} maps updated).",
            $"Đã áp dụng gói quái vật ({result.UpdatedMonstersCount} quái trên {result.UpdatedMapsCount} bản đồ được cập nhật).");

        this.SetStatus(
            L($"Applied monster preset ({result.UpdatedMonstersCount} monsters across {result.UpdatedMapsCount} maps updated). Click Save Changes to persist.",
              $"Đã áp dụng gói quái vật ({result.UpdatedMonstersCount} quái trên {result.UpdatedMapsCount} bản đồ được cập nhật). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ApplySchedulePreset()
    {
        if (!this.EnsureOverwriteConfirmedForSection("schedule"))
        {
            return;
        }

        if (!TimeOnly.TryParseExact(this._scheduleStartTimeText, ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            this.SetStatus(
                L("Start time must be in HH:mm format (00:00 – 23:59).", "Giờ bắt đầu phải theo định dạng HH:mm (00:00 – 23:59)."),
                isError: true);
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        var result = ConfigHelperPresetService.ApplyScheduleTuning(this._scheduleState, this.CurrentScheduleOptions(), IsVi);
        if (!result.Success)
        {
            this.SetStatus(result.ErrorMessage ?? L("Invalid schedule interval.", "Chu kỳ lịch không hợp lệ."), isError: true);
            return;
        }

        this._scheduleRollbackSnapshot = result.RollbackSnapshot;
        this._scheduleDirty = true;
        this.MarkSectionSyncedAfterApply("schedule");
        this.CommitRollbackSnapshotAfterApply(
            before,
            "Event & Boss Schedule",
            "Lịch Sự kiện & Boss",
            $"Applied schedule / respawn preset ({result.UpdatedEntriesCount} entries updated).",
            $"Đã áp dụng lịch sự kiện / hồi sinh boss ({result.UpdatedEntriesCount} mục được cập nhật).");
        this.SetStatus(
            L($"Applied schedule / respawn preset ({result.UpdatedEntriesCount} entries updated). Click Save Changes to persist.",
              $"Đã áp dụng lịch sự kiện / hồi sinh boss ({result.UpdatedEntriesCount} mục được cập nhật). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ResetScheduleDefaults()
    {
        var result = ConfigHelperPresetService.ResetScheduleToDefaults(this._scheduleState, this._scheduleTarget);
        this._scheduleRollbackSnapshot = result.RollbackSnapshot;
        this._scheduleDirty = true;
        this.MarkSectionSyncedAfterApply("schedule");
        this.SetStatus(
            L($"Reset {result.UpdatedEntriesCount} entries to Season 9 defaults (Dark Elf 412 = 3h). Click Save Changes to persist.",
              $"Đã khôi phục {result.UpdatedEntriesCount} mục về mặc định Season 9 (Dark Elf 412 = 3h). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void RollbackSchedulePreset()
    {
        if (this._scheduleRollbackSnapshot is null)
        {
            return;
        }

        var restored = ConfigHelperPresetService.RollbackScheduleSnapshot(this._scheduleState, this._scheduleRollbackSnapshot);
        this._scheduleRollbackSnapshot = null;
        this._scheduleDirty = true;
        this.SetStatus(
            L($"Rolled back {restored} schedule / boss entries to the previous snapshot.",
              $"Đã hoàn tác {restored} mục lịch sự kiện / boss về trạng thái trước đó."),
            isError: false);
    }

    private void UpdateSingleSkillMana(Skill skill, string? raw)
    {
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            || !ConfigHelperPresetService.TryUpdateSingleSkill(skill, parsed, null, null, out var error, IsVi))
        {
            this.SetStatus(L("Mana cost must be an integer between 0 and 50000.", "Mana phải là số nguyên từ 0 đến 50000."), isError: true);
            return;
        }

        this.SetStatus(L($"Updated Mana for {skill.Name}.", $"Đã cập nhật Mana cho {skill.Name}."), isError: false);
    }

    private void UpdateSingleSkillAbility(Skill skill, string? raw)
    {
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            || !ConfigHelperPresetService.TryUpdateSingleSkill(skill, null, parsed, null, out _, IsVi))
        {
            this.SetStatus(L("Ability (AG) cost must be an integer between 0 and 50000.", "Nội lực (AG) phải là số nguyên từ 0 đến 50000."), isError: true);
            return;
        }

        this.SetStatus(L($"Updated AG for {skill.Name}.", $"Đã cập nhật AG cho {skill.Name}."), isError: false);
    }

    private void UpdateSingleSkillDuration(Skill skill, string? raw)
    {
        string? error = null;
        if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            || !ConfigHelperPresetService.TryUpdateSingleSkill(skill, null, null, parsed, out error, IsVi))
        {
            this.SetStatus(error ?? L("Buff duration must be between 1 and 3600 seconds.", "Thời gian buff phải từ 1 đến 3600 giây."), isError: true);
            return;
        }

        this.SetStatus(L($"Updated buff duration for {skill.Name}.", $"Đã cập nhật thời gian buff cho {skill.Name}."), isError: false);
    }

    private async Task SaveChangesAsync()
    {
        if (this._persistenceContext is null)
        {
            return;
        }

        await this.PolicyGuard.EnsureAuthorizedAsync(AdminPolicies.Administrator).ConfigureAwait(true);

        this._isSaving = true;
        try
        {
            await this._persistenceContext.SaveChangesAsync().ConfigureAwait(true);

            if (this._scheduleDirty
                && this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider persistence
                && this.Services?.GetService(typeof(PluginWriteOperations)) is PluginWriteOperations pluginOps)
            {
                if (this._bloodCastleEdit is not null && this._scheduleState.BloodCastle is not null)
                {
                    await this._bloodCastleEdit.SaveAsync(persistence, pluginOps, this._scheduleState.BloodCastle, this._bloodCastleActive).ConfigureAwait(true);
                }

                if (this._devilSquareEdit is not null && this._scheduleState.DevilSquare is not null)
                {
                    await this._devilSquareEdit.SaveAsync(persistence, pluginOps, this._scheduleState.DevilSquare, this._devilSquareActive).ConfigureAwait(true);
                }

                if (this._chaosCastleEdit is not null && this._scheduleState.ChaosCastle is not null)
                {
                    await this._chaosCastleEdit.SaveAsync(persistence, pluginOps, this._scheduleState.ChaosCastle, this._chaosCastleActive).ConfigureAwait(true);
                }

                if (this._illusionTempleEdit is not null && this._scheduleState.IllusionTemple is not null)
                {
                    await this._illusionTempleEdit.SaveAsync(persistence, pluginOps, this._scheduleState.IllusionTemple, this._illusionTempleActive).ConfigureAwait(true);
                }

                if (this._worldBossesEdit is not null && this._scheduleState.WorldBosses is not null)
                {
                    await this._worldBossesEdit.SaveAsync(persistence, pluginOps, this._scheduleState.WorldBosses, this._worldBossesActive).ConfigureAwait(true);
                }

                this._scheduleDirty = false;
            }

            if ((this._pvpSiegeDirty || this._economyDirty || this._progressionDirty || this._guildPartySocialDirty)
                && this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider rtPersistence
                && this.Services?.GetService(typeof(PluginWriteOperations)) is PluginWriteOperations rtPluginOps
                && this._rateTuningEdit is not null
                && this._pvpSiegeState.RateTuning is not null)
            {
                await this._rateTuningEdit.SaveAsync(rtPersistence, rtPluginOps, this._pvpSiegeState.RateTuning, this._rateTuningActive).ConfigureAwait(true);
            }

            if (this._progressionDirty
                && this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider progPersistence
                && this.Services?.GetService(typeof(PluginWriteOperations)) is PluginWriteOperations progPluginOps)
            {
                if (this._resetOptionsEdit is not null && this._progressionState.ResetOptions is not null)
                {
                    await this._resetOptionsEdit.SaveAsync(progPersistence, progPluginOps, this._progressionState.ResetOptions, this._resetOptionsActive).ConfigureAwait(true);
                }

                this._progressionDirty = false;
            }

            if (this._pvpSiegeDirty
                && this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider pvpPersistence
                && this.Services?.GetService(typeof(PluginWriteOperations)) is PluginWriteOperations pvpPluginOps)
            {
                if (this._combatLimitsEdit is not null && this._pvpSiegeState.CombatLimits is not null)
                {
                    await this._combatLimitsEdit.SaveAsync(pvpPersistence, pvpPluginOps, this._pvpSiegeState.CombatLimits, this._combatLimitsActive).ConfigureAwait(true);
                }

                if (this._pkClearEdit is not null && this._pvpSiegeState.PkClear is not null)
                {
                    await this._pkClearEdit.SaveAsync(pvpPersistence, pvpPluginOps, this._pvpSiegeState.PkClear, this._pkClearActive).ConfigureAwait(true);
                }

                if (!this.IsClassicSeason && this._gensEdit is not null && this._pvpSiegeState.Gens is not null)
                {
                    await this._gensEdit.SaveAsync(pvpPersistence, pvpPluginOps, this._pvpSiegeState.Gens, this._gensActive).ConfigureAwait(true);
                }

                if (this._castleSiegeServerEdit is not null && this._pvpSiegeState.CastleSiegeServer is not null)
                {
                    await this._castleSiegeServerEdit.SaveAsync(pvpPersistence, pvpPluginOps, this._pvpSiegeState.CastleSiegeServer, this._castleSiegeServerActive).ConfigureAwait(true);
                }

                this._pvpSiegeDirty = false;
            }

            if (this._economyDirty
                && this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider ecoPersistence
                && this.Services?.GetService(typeof(PluginWriteOperations)) is PluginWriteOperations ecoPluginOps)
            {
                if (this._playerShopEdit is not null && this._economyState.PlayerShopCurrencies is not null)
                {
                    await this._playerShopEdit.SaveAsync(ecoPersistence, ecoPluginOps, this._economyState.PlayerShopCurrencies, this._playerShopActive).ConfigureAwait(true);
                }

                if (this._goblinPointsEdit is not null && this._economyState.GoblinPoints is not null)
                {
                    await this._goblinPointsEdit.SaveAsync(ecoPersistence, ecoPluginOps, this._economyState.GoblinPoints, this._goblinPointsActive).ConfigureAwait(true);
                }

                if (this._auctionEdit is not null && this._economyState.Auction is not null)
                {
                    await this._auctionEdit.SaveAsync(ecoPersistence, ecoPluginOps, this._economyState.Auction, this._auctionActive).ConfigureAwait(true);
                }

                if (this._marketEdit is not null && this._economyState.Market is not null)
                {
                    await this._marketEdit.SaveAsync(ecoPersistence, ecoPluginOps, this._economyState.Market, this._marketActive).ConfigureAwait(true);
                }

                if (this._escrowEdit is not null && this._economyState.Escrow is not null)
                {
                    await this._escrowEdit.SaveAsync(ecoPersistence, ecoPluginOps, this._economyState.Escrow, this._escrowActive).ConfigureAwait(true);
                }

                if (this._multiVaultEdit is not null && this._economyState.MultiVault is not null)
                {
                    await this._multiVaultEdit.SaveAsync(ecoPersistence, ecoPluginOps, this._economyState.MultiVault, this._multiVaultActive).ConfigureAwait(true);
                }

                if (this._offlineTradeEdit is not null && this._economyState.OfflineTrade is not null)
                {
                    await this._offlineTradeEdit.SaveAsync(ecoPersistence, ecoPluginOps, this._economyState.OfflineTrade, this._offlineTradeActive).ConfigureAwait(true);
                }

                this._economyDirty = false;
            }

            if (this._shopVipDirty
                && this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider shopPersistence
                && this.Services?.GetService(typeof(PluginWriteOperations)) is PluginWriteOperations shopPluginOps)
            {
                if (this._vipEdit is not null && this._shopVipState.VipConfiguration is not null)
                {
                    await this._vipEdit.SaveAsync(shopPersistence, shopPluginOps, this._shopVipState.VipConfiguration, this._vipActive).ConfigureAwait(true);
                }

                this._shopVipDirty = false;
            }

            if (this._guildPartySocialDirty
                && this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider gpsPersistence
                && this.Services?.GetService(typeof(PluginWriteOperations)) is PluginWriteOperations gpsPluginOps)
            {
                if (this._guildLimitsEdit is not null && this._guildPartySocialState.GuildLimits is not null)
                {
                    await this._guildLimitsEdit.SaveAsync(gpsPersistence, gpsPluginOps, this._guildPartySocialState.GuildLimits, this._guildLimitsActive).ConfigureAwait(true);
                }

                if (this._postCommandEdit is not null && this._guildPartySocialState.PostCommand is not null)
                {
                    await this._postCommandEdit.SaveAsync(gpsPersistence, gpsPluginOps, this._guildPartySocialState.PostCommand, this._postCommandActive).ConfigureAwait(true);
                }

                if (this._chatSpamGuardEdit is not null && this._guildPartySocialState.ChatSpamGuard is not null)
                {
                    await this._chatSpamGuardEdit.SaveAsync(gpsPersistence, gpsPluginOps, this._guildPartySocialState.ChatSpamGuard, this._chatSpamGuardActive).ConfigureAwait(true);
                }

                this._guildPartySocialDirty = false;
            }

            if (this._securityGuardDirty)
            {
                if (this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider secPersistence
                    && this.Services?.GetService(typeof(PluginWriteOperations)) is PluginWriteOperations secPluginOps)
                {
                    if (this._antiCheatEdit is not null && this._securityGuardState.AntiCheat is not null)
                    {
                        await this._antiCheatEdit.SaveAsync(secPersistence, secPluginOps, this._securityGuardState.AntiCheat, this._antiCheatActive).ConfigureAwait(true);
                    }

                    if (this._accountSafetyEdit is not null && this._securityGuardState.AccountSafety is not null)
                    {
                        await this._accountSafetyEdit.SaveAsync(secPersistence, secPluginOps, this._securityGuardState.AccountSafety, this._accountSafetyActive).ConfigureAwait(true);
                    }

                    if (this._chatSpamGuardEdit is not null && this._securityGuardState.ChatSpamGuard is not null)
                    {
                        await this._chatSpamGuardEdit.SaveAsync(secPersistence, secPluginOps, this._securityGuardState.ChatSpamGuard, this._chatSpamGuardActive).ConfigureAwait(true);
                    }

                    if (this._escrowEdit is not null && this._securityGuardState.Escrow is not null)
                    {
                        await this._escrowEdit.SaveAsync(secPersistence, secPluginOps, this._securityGuardState.Escrow, this._escrowActive).ConfigureAwait(true);
                    }
                }

                if (this.Services?.GetService(typeof(IHostSettingsService)) is IHostSettingsService hostSettingsService
                    && this._securityGuardState.HostSettings is not null)
                {
                    await hostSettingsService.SaveAsync(this._securityGuardState.HostSettings, null, this._disposeCts?.Token ?? CancellationToken.None).ConfigureAwait(true);
                }

                if (this._securityGuardState.LoginLimits is not null
                    && (LoginLimits.SettingsPathForTests is not null || LoginLimits.HasSavedLimits))
                {
                    var limitsPath = LoginLimits.SettingsPathForTests?.Invoke() ?? LoginLimitsStore.ResolveDefaultPath(AppContext.BaseDirectory);
                    LoginLimitsStore.Save(limitsPath, this._securityGuardState.LoginLimits);
                }

                this._securityGuardDirty = false;
            }

            if (this.IsSeasonNine
                && this._seasonNineDirty
                && this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider s9Persistence
                && this.Services?.GetService(typeof(PluginWriteOperations)) is PluginWriteOperations s9PluginOps
                && this._seasonNineEdit is not null
                && this._seasonNineState.SeasonNineSystems is not null)
            {
                await this._seasonNineEdit.SaveAsync(s9Persistence, s9PluginOps, this._seasonNineState.SeasonNineSystems, this._seasonNineActive).ConfigureAwait(true);
                this._seasonNineDirty = false;
            }

            var msg = L("Configuration changes saved.", "Đã lưu thay đổi cấu hình.");
            this.SetStatus(msg, isError: false);
            this.ToastService.ShowSuccess(msg);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to save config helper changes");
            var msg = L("Failed to save configuration changes.", "Không thể lưu thay đổi cấu hình.");
            this.SetStatus(msg, isError: true);
            this.ToastService.ShowError(msg);
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private async Task DiscardChangesAsync()
    {
        await this.DataSource.DiscardChangesAsync().ConfigureAwait(true);
        await this.LoadDataAsync(this._disposeCts?.Token ?? CancellationToken.None).ConfigureAwait(true);
        this.SetStatus(L("Discarded unsaved changes.", "Đã hủy các thay đổi chưa lưu."), isError: false);
    }

    private void SetStatus(string message, bool isError)
    {
        this._statusMessage = message;
        this._statusIsError = isError;
    }

    private async Task LoadGuildPartySocialStateAsync(GameConfiguration config, CancellationToken cancellationToken)
    {
        if (this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider persistence)
        {
            var (_, glActive, glSaved) = await PlugInSettings.ReadStoredAsync<GuildLimitsConfiguration>(persistence, typeof(GuildLimitsPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, postActive, postSaved) = await PlugInSettings.ReadStoredAsync<PostChatCommandConfiguration>(persistence, typeof(PostChatCommandPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, spamActive, spamSaved) = await PlugInSettings.ReadStoredAsync<ChatSpamGuardConfiguration>(persistence, typeof(ChatSpamGuardPlugIn), cancellationToken).ConfigureAwait(true);

            this._guildLimitsActive = glActive;
            this._postCommandActive = postActive;
            this._chatSpamGuardActive = spamActive;

            this._guildLimitsEdit = PlugInSettingsEdit.Of(typeof(GuildLimitsPlugIn), glSaved, glActive);
            this._postCommandEdit = PlugInSettingsEdit.Of(typeof(PostChatCommandPlugIn), postSaved, postActive);
            this._chatSpamGuardEdit = PlugInSettingsEdit.Of(typeof(ChatSpamGuardPlugIn), spamSaved, spamActive);

            this._guildPartySocialState = new ConfigHelperPresetService.GuildPartySocialState
            {
                GameConfiguration = config,
                GuildLimits = glSaved ?? new GuildLimitsConfiguration(),
                RateTuning = this._pvpSiegeState.RateTuning,
                PostCommand = postSaved ?? new PostChatCommandConfiguration(),
                ChatSpamGuard = spamSaved ?? new ChatSpamGuardConfiguration(),
            };
        }
        else
        {
            this._guildPartySocialState = new ConfigHelperPresetService.GuildPartySocialState
            {
                GameConfiguration = config,
                GuildLimits = new GuildLimitsConfiguration(),
                RateTuning = this._pvpSiegeState.RateTuning,
                PostCommand = new PostChatCommandConfiguration(),
                ChatSpamGuard = new ChatSpamGuardConfiguration(),
            };
        }

        this.SyncGuildPartySocialFieldsFromState();
        this._guildPartySocialRollbackSnapshot = null;
        this._guildPartySocialDirty = false;
    }

    private void SyncGuildPartySocialFieldsFromState()
    {
        if (this._guildPartySocialState.GuildLimits is { } guild)
        {
            this._gpsGuildMinCreateLevel = guild.MinimumCreateLevel;
            this._gpsGuildMaxMembers = guild.MaximumMembers;
            this._gpsAllianceMinGuildMembers = guild.MinimumAllianceGuildMembers;
        }

        this._gpsMaxAlliances = ConfigHelperPresetService.ReadMaxAlliances(this._guildPartySocialState.GameConfiguration);

        var bonuses = this._guildPartySocialState.RateTuning?.PartyExpBonuses is { Count: > 0 } configured
            ? configured
            : RateTuningPlugIn.DefaultPartyExpBonuses;
        var p2 = bonuses.FirstOrDefault(e => e.PartySize == 2) ?? RateTuningPlugIn.DefaultPartyExpBonuses[0];
        var p3 = bonuses.FirstOrDefault(e => e.PartySize == 3) ?? RateTuningPlugIn.DefaultPartyExpBonuses[1];
        var p4 = bonuses.FirstOrDefault(e => e.PartySize == 4) ?? RateTuningPlugIn.DefaultPartyExpBonuses[2];
        var p5 = bonuses.FirstOrDefault(e => e.PartySize == 5) ?? RateTuningPlugIn.DefaultPartyExpBonuses[3];

        this._gpsParty2ExpPercent = p2.ExpPercent;
        this._gpsParty2DiffClassExpPercent = p2.DifferentClassesExpPercent;
        this._gpsParty3ExpPercent = p3.ExpPercent;
        this._gpsParty3DiffClassExpPercent = p3.DifferentClassesExpPercent;
        this._gpsParty4ExpPercent = p4.ExpPercent;
        this._gpsParty4DiffClassExpPercent = p4.DifferentClassesExpPercent;
        this._gpsParty5ExpPercent = p5.ExpPercent;
        this._gpsParty5DiffClassExpPercent = p5.DifferentClassesExpPercent;

        if (this._guildPartySocialState.PostCommand is { } post)
        {
            this._gpsPostMinLevel = post.MinimumLevel;
            this._gpsPostZenCost = post.ZenCost;
            this._gpsPostCooldownSeconds = post.CooldownSeconds;
        }

        if (this._guildPartySocialState.ChatSpamGuard is { } spam)
        {
            this._gpsWhisperMinLevel = spam.WhisperMinimumLevel;
        }
    }

    private void SelectGuildPartySocialPreset(ConfigHelperPresetService.GuildPartySocialPresetDefinition preset)
    {
        this._selectedGuildPartySocialPresetId = preset.Id;
        var o = preset.Options;
        this._gpsGuildMinCreateLevel = o.GuildMinimumCreateLevel;
        this._gpsGuildMaxMembers = o.GuildMaximumMembers;
        this._gpsMaxAlliances = o.MaxAlliances;
        this._gpsAllianceMinGuildMembers = o.MinimumAllianceGuildMembers;
        this._gpsParty2ExpPercent = o.Party2ExpPercent;
        this._gpsParty2DiffClassExpPercent = o.Party2DiffClassExpPercent;
        this._gpsParty3ExpPercent = o.Party3ExpPercent;
        this._gpsParty3DiffClassExpPercent = o.Party3DiffClassExpPercent;
        this._gpsParty4ExpPercent = o.Party4ExpPercent;
        this._gpsParty4DiffClassExpPercent = o.Party4DiffClassExpPercent;
        this._gpsParty5ExpPercent = o.Party5ExpPercent;
        this._gpsParty5DiffClassExpPercent = o.Party5DiffClassExpPercent;
        this._gpsPostMinLevel = o.PostMinimumLevel;
        this._gpsPostZenCost = o.PostZenCost;
        this._gpsPostCooldownSeconds = o.PostCooldownSeconds;
        this._gpsWhisperMinLevel = o.WhisperMinimumLevel;
    }

    private ConfigHelperPresetService.GuildPartySocialTuningOptions CurrentGuildPartySocialOptions() =>
        new(
            this._gpsGuildMinCreateLevel,
            this._gpsGuildMaxMembers,
            this._gpsMaxAlliances,
            this._gpsAllianceMinGuildMembers,
            this._gpsParty2ExpPercent,
            this._gpsParty2DiffClassExpPercent,
            this._gpsParty3ExpPercent,
            this._gpsParty3DiffClassExpPercent,
            this._gpsParty4ExpPercent,
            this._gpsParty4DiffClassExpPercent,
            this._gpsParty5ExpPercent,
            this._gpsParty5DiffClassExpPercent,
            this._gpsPostMinLevel,
            this._gpsPostZenCost,
            this._gpsPostCooldownSeconds,
            this._gpsWhisperMinLevel);

    private ConfigHelperPresetService.GuildPartySocialPresetPreview BuildGuildPartySocialPreview() =>
        ConfigHelperPresetService.PreviewGuildPartySocialTuning(
            this._guildPartySocialState,
            this.CurrentGuildPartySocialOptions(),
            IsVi);

    private void ApplyGuildPartySocialPreset()
    {
        if (!this.EnsureOverwriteConfirmedForSection("guildPartySocial"))
        {
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        var result = ConfigHelperPresetService.ApplyGuildPartySocialTuning(
            this._guildPartySocialState,
            this.CurrentGuildPartySocialOptions(),
            this._persistenceContext,
            IsVi);
        if (!result.Success)
        {
            this.SetStatus(
                result.ErrorMessage ?? L("Invalid Guild, Party-EXP, or Social limits.", "Thông số Bang hội, Tổ đội hoặc Giao tiếp không hợp lệ."),
                isError: true);
            return;
        }

        this._guildPartySocialRollbackSnapshot = result.RollbackSnapshot;
        this._guildPartySocialDirty = true;
        this.MarkSectionSyncedAfterApply("guildPartySocial");
        this.CommitRollbackSnapshotAfterApply(
            before,
            "Guild, Party-EXP & Social",
            "Bang hội, EXP Tổ đội & Giao tiếp",
            $"Applied Guild, Alliance, Party-EXP & Social limits ({result.UpdatedCount} settings updated).",
            $"Đã áp dụng cấu hình Bang hội, Liên minh, EXP Tổ đội & Giao tiếp ({result.UpdatedCount} mục).");
        this.SetStatus(
            L($"Applied Guild, Alliance, Party-EXP & Social limits ({result.UpdatedCount} settings updated). Click Save Changes to persist.",
              $"Đã áp dụng cấu hình Bang hội, Liên minh, EXP Tổ đội & Giao tiếp ({result.UpdatedCount} mục). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ResetGuildPartySocialDefaults()
    {
        var result = ConfigHelperPresetService.ResetGuildPartySocialToDefaults(this._guildPartySocialState, this._persistenceContext);
        this._guildPartySocialRollbackSnapshot = result.RollbackSnapshot;
        this._guildPartySocialDirty = true;
        this.SelectGuildPartySocialPreset(ConfigHelperPresetService.GuildPartySocialPresets[0]);
        this.SetStatus(
            L("Reset Guild, Alliance, Party-EXP & Social limits to Classic Retail defaults. Click Save Changes to persist.",
              "Đã khôi phục Bang hội, Liên minh, EXP Tổ đội & Giao tiếp về mặc định Classic Retail. Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void RollbackGuildPartySocialPreset()
    {
        if (this._guildPartySocialRollbackSnapshot is null)
        {
            return;
        }

        var restored = ConfigHelperPresetService.RollbackGuildPartySocialSnapshot(
            this._guildPartySocialState,
            this._guildPartySocialRollbackSnapshot,
            this._persistenceContext);
        this._guildPartySocialRollbackSnapshot = null;
        this._guildPartySocialDirty = true;
        this.SyncGuildPartySocialFieldsFromState();
        this.SetStatus(
            L($"Rolled back {restored} Guild, Alliance, Party-EXP & Social settings.",
              $"Đã hoàn tác {restored} mục cấu hình Bang hội, Liên minh, EXP Tổ đội & Giao tiếp."),
            isError: false);
    }

    private async Task LoadSecurityGuardStateAsync(CancellationToken cancellationToken)
    {
        var hostSettings = this.Services?.GetService(typeof(IHostSettingsService)) is IHostSettingsService hostSettingsService
            ? hostSettingsService.Load()
            : new HostSettings();

        LoginLimitsSettings? loginLimits = null;
        if (LoginLimits.SettingsPathForTests is not null || LoginLimits.HasSavedLimits)
        {
            var limitsPath = LoginLimits.SettingsPathForTests?.Invoke() ?? LoginLimitsStore.ResolveDefaultPath(AppContext.BaseDirectory);
            loginLimits = LoginLimitsStore.TryLoad(limitsPath);
        }

        loginLimits ??= new LoginLimitsSettings();

        if (this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider persistence)
        {
            var (_, acActive, acSaved) = await PlugInSettings.ReadStoredAsync<AntiCheatConfiguration>(persistence, typeof(AntiCheatPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, safetyActive, safetySaved) = await PlugInSettings.ReadStoredAsync<AccountSafetyConfiguration>(persistence, typeof(AccountSafetyPlugIn), cancellationToken).ConfigureAwait(true);

            this._antiCheatActive = acActive;
            this._accountSafetyActive = safetyActive;

            this._antiCheatEdit = PlugInSettingsEdit.Of(typeof(AntiCheatPlugIn), acSaved, acActive);
            this._accountSafetyEdit = PlugInSettingsEdit.Of(typeof(AccountSafetyPlugIn), safetySaved, safetyActive);

            this._securityGuardState = new ConfigHelperPresetService.SecurityGuardState
            {
                HostSettings = hostSettings,
                AntiCheat = acSaved ?? new AntiCheatConfiguration(),
                LoginLimits = loginLimits,
                AccountSafety = safetySaved ?? new AccountSafetyConfiguration(),
                ChatSpamGuard = this._guildPartySocialState.ChatSpamGuard ?? new ChatSpamGuardConfiguration(),
                Escrow = this._economyState.Escrow ?? new EscrowConfiguration(),
            };
        }
        else
        {
            this._securityGuardState = new ConfigHelperPresetService.SecurityGuardState
            {
                HostSettings = hostSettings,
                AntiCheat = new AntiCheatConfiguration(),
                LoginLimits = loginLimits,
                AccountSafety = new AccountSafetyConfiguration(),
                ChatSpamGuard = this._guildPartySocialState.ChatSpamGuard ?? new ChatSpamGuardConfiguration(),
                Escrow = this._economyState.Escrow ?? new EscrowConfiguration(),
            };
        }

        this.SyncSecurityGuardFieldsFromState();
        this._securityGuardRollbackSnapshot = null;
        this._securityGuardDirty = false;
    }

    private void SyncSecurityGuardFieldsFromState()
    {
        if (this._securityGuardState.HostSettings is { } host)
        {
            this._secPreAuthMaxConcurrentPerIp = host.PreAuthMaxConcurrentPerIp;
            this._secExemptLoopback = host.PreAuthExemptLoopback;
            this._secPreAuthMalformedIpStrikeThreshold = host.PreAuthMalformedIpStrikeThreshold;
            this._secPreAuthBanSeconds = (int)Math.Round(host.PreAuthBanSeconds, MidpointRounding.AwayFromZero);
        }

        if (this._securityGuardState.AntiCheat is { } ac)
        {
            this._secAntiCheatMaxConnectionsPerIp = ac.MaxConnectionsPerIp;
            this._secDetectPacketFlood = ac.DetectPacketFlood;
            this._secPacketFloodWindowSeconds = ac.PacketFloodWindowSeconds;
            this._secPacketFloodMaxPacketsPerWindow = ac.PacketFloodMaxPacketsPerWindow;
            this._secPacketFloodSustainedWindows = ac.PacketFloodSustainedWindows;
            this._secExemptLoopback &= ac.ExemptLoopbackFromIpLimit;
        }

        if (this._securityGuardState.LoginLimits is { } limits)
        {
            this._secLoginLimitsMaxWindowsPerIp = limits.MaxWindowsPerIp;
            this._secExemptLoopback &= limits.ExemptHostPc;
        }

        if (this._securityGuardState.AccountSafety is { } safety)
        {
            this._secAccountSafetyMaxWrongTries = safety.MaxWrongTries;
            this._secAccountSafetyLockoutMinutes = safety.LockoutMinutes;
            this._secRequirePinForTrade = safety.RequireForTrade;
        }

        if (this._securityGuardState.ChatSpamGuard is { } spam)
        {
            this._secChatMaximumRepeats = spam.MaximumRepeats;
            this._secChatRepeatSeconds = spam.RepeatSeconds;
            this._secChatMaximumLines = spam.MaximumLines;
            this._secChatLineSeconds = spam.LineSeconds;
        }

        if (this._securityGuardState.Escrow is { } escrow)
        {
            this._secPostEscrowTradeCooldownHours = escrow.PostEscrowTradeCooldownHours;
        }
    }

    private void SelectSecurityGuardPreset(ConfigHelperPresetService.SecurityGuardPresetDefinition preset)
    {
        this._selectedSecurityPresetId = preset.Id;
        var o = preset.Options;
        this._secPreAuthMaxConcurrentPerIp = o.PreAuthMaxConcurrentPerIp;
        this._secAntiCheatMaxConnectionsPerIp = o.AntiCheatMaxConnectionsPerIp;
        this._secLoginLimitsMaxWindowsPerIp = o.LoginLimitsMaxWindowsPerIp;
        this._secExemptLoopback = o.ExemptLoopback;
        this._secAccountSafetyMaxWrongTries = o.AccountSafetyMaxWrongTries;
        this._secAccountSafetyLockoutMinutes = o.AccountSafetyLockoutMinutes;
        this._secPreAuthMalformedIpStrikeThreshold = o.PreAuthMalformedIpStrikeThreshold;
        this._secPreAuthBanSeconds = o.PreAuthBanSeconds;
        this._secDetectPacketFlood = o.DetectPacketFlood;
        this._secPacketFloodWindowSeconds = o.PacketFloodWindowSeconds;
        this._secPacketFloodMaxPacketsPerWindow = o.PacketFloodMaxPacketsPerWindow;
        this._secPacketFloodSustainedWindows = o.PacketFloodSustainedWindows;
        this._secChatMaximumRepeats = o.ChatMaximumRepeats;
        this._secChatRepeatSeconds = o.ChatRepeatSeconds;
        this._secChatMaximumLines = o.ChatMaximumLines;
        this._secChatLineSeconds = o.ChatLineSeconds;
        this._secPostEscrowTradeCooldownHours = o.PostEscrowTradeCooldownHours;
        this._secRequirePinForTrade = o.RequirePinForTrade;
    }

    private ConfigHelperPresetService.SecurityGuardTuningOptions CurrentSecurityGuardOptions() =>
        new(
            this._secPreAuthMaxConcurrentPerIp,
            this._secAntiCheatMaxConnectionsPerIp,
            this._secLoginLimitsMaxWindowsPerIp,
            this._secExemptLoopback,
            this._secAccountSafetyMaxWrongTries,
            this._secAccountSafetyLockoutMinutes,
            this._secPreAuthMalformedIpStrikeThreshold,
            this._secPreAuthBanSeconds,
            this._secDetectPacketFlood,
            this._secPacketFloodWindowSeconds,
            this._secPacketFloodMaxPacketsPerWindow,
            this._secPacketFloodSustainedWindows,
            this._secChatMaximumRepeats,
            this._secChatRepeatSeconds,
            this._secChatMaximumLines,
            this._secChatLineSeconds,
            this._secPostEscrowTradeCooldownHours,
            this._secRequirePinForTrade);

    private ConfigHelperPresetService.SecurityGuardPresetPreview BuildSecurityGuardPreview() =>
        ConfigHelperPresetService.PreviewSecurityGuardTuning(
            this._securityGuardState,
            this.CurrentSecurityGuardOptions(),
            IsVi);

    private void ApplySecurityGuardPreset()
    {
        if (!this.EnsureOverwriteConfirmedForSection("securityGuard"))
        {
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        var result = ConfigHelperPresetService.ApplySecurityGuardTuning(
            this._securityGuardState,
            this.CurrentSecurityGuardOptions(),
            IsVi);
        if (!result.Success)
        {
            this.SetStatus(
                result.ErrorMessage ?? L("Invalid Security Guard settings.", "Thông số Bảo vệ Bảo mật không hợp lệ."),
                isError: true);
            return;
        }

        this._securityGuardRollbackSnapshot = result.RollbackSnapshot;
        this._securityGuardDirty = true;
        this.MarkSectionSyncedAfterApply("securityGuard");
        this.CommitRollbackSnapshotAfterApply(
            before,
            "Security Guard",
            "Bảo vệ Bảo mật",
            $"Applied Security Guard settings ({result.UpdatedCount} settings updated; loopback 127.0.0.1 remains exempt).",
            $"Đã áp dụng cấu hình Bảo vệ Bảo mật ({result.UpdatedCount} mục; luôn miễn trừ loopback 127.0.0.1).");
        this.SetStatus(
            L($"Applied Security Guard settings ({result.UpdatedCount} settings updated; loopback 127.0.0.1 remains exempt). Click Save Changes to persist.",
              $"Đã áp dụng cấu hình Bảo vệ Bảo mật ({result.UpdatedCount} mục; luôn miễn trừ loopback 127.0.0.1). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ResetSecurityGuardDefaults()
    {
        var result = ConfigHelperPresetService.ResetSecurityGuardToDefaults(this._securityGuardState);
        this._securityGuardRollbackSnapshot = result.RollbackSnapshot;
        this._securityGuardDirty = true;
        this.SelectSecurityGuardPreset(ConfigHelperPresetService.SecurityGuardPresets[1]);
        this.SetStatus(
            L("Reset Security Guard settings to Public Balanced defaults. Click Save Changes to persist.",
              "Đã khôi phục Bảo vệ Bảo mật về mặc định Công Khai Cân Bằng. Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void RollbackSecurityGuardPreset()
    {
        if (this._securityGuardRollbackSnapshot is null)
        {
            return;
        }

        var restored = ConfigHelperPresetService.RollbackSecurityGuardSnapshot(
            this._securityGuardState,
            this._securityGuardRollbackSnapshot);
        this._securityGuardRollbackSnapshot = null;
        this._securityGuardDirty = true;
        this.SyncSecurityGuardFieldsFromState();
        this.SetStatus(
            L($"Rolled back {restored} Security Guard settings.",
              $"Đã hoàn tác {restored} mục cấu hình Bảo vệ Bảo mật."),
            isError: false);
    }

    private async Task LoadSeasonNineStateAsync(CancellationToken cancellationToken)
    {
        if (!this.IsSeasonNine)
        {
            this._seasonNineEdit = null;
            this._seasonNineState = new ConfigHelperPresetService.SeasonNineState();
            this._seasonNineRollbackSnapshot = null;
            this._seasonNineDirty = false;
            return;
        }

        if (this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider persistence)
        {
            var (_, s9Active, s9Saved) = await PlugInSettings.ReadStoredAsync<SeasonNineSystemsConfiguration>(
                persistence,
                typeof(SeasonNineSystemsPlugIn),
                cancellationToken).ConfigureAwait(true);

            this._seasonNineActive = s9Active;
            this._seasonNineEdit = PlugInSettingsEdit.Of(typeof(SeasonNineSystemsPlugIn), s9Saved, s9Active);
            this._seasonNineState = new ConfigHelperPresetService.SeasonNineState
            {
                SeasonNineSystems = s9Saved ?? new SeasonNineSystemsConfiguration(),
            };
        }
        else
        {
            this._seasonNineState = new ConfigHelperPresetService.SeasonNineState
            {
                SeasonNineSystems = new SeasonNineSystemsConfiguration(),
            };
        }

        this.SyncSeasonNineFieldsFromState();
        this._seasonNineRollbackSnapshot = null;
        this._seasonNineDirty = false;
    }

    private void SyncSeasonNineFieldsFromState()
    {
        if (this._seasonNineState.SeasonNineSystems is { } cfg)
        {
            this._s9MasterLevelMaxCap = cfg.MasterLevelMaxCap;
            this._s9MuunEvoPointMultiplier = cfg.MuunEvoPointMultiplier;
            this._s9PentagramMaterialsEnabled = cfg.PentagramMaterialsEnabled;
            this._s9PentagramMonstersHaveElements = cfg.PentagramMonstersHaveElements;
            this._s9PentagramCriticalBonusPct = cfg.PentagramCriticalBonusPct;
        }
    }

    private void SelectSeasonNinePreset(ConfigHelperPresetService.SeasonNinePresetDefinition preset)
    {
        this._selectedSeasonNinePresetId = preset.Id;
        var o = preset.Options;
        this._s9MasterLevelMaxCap = o.MasterLevelMaxCap;
        this._s9MuunEvoPointMultiplier = o.MuunEvoPointMultiplier;
        this._s9PentagramMaterialsEnabled = o.PentagramMaterialsEnabled;
        this._s9PentagramMonstersHaveElements = o.PentagramMonstersHaveElements;
        this._s9PentagramCriticalBonusPct = o.PentagramCriticalBonusPct;
    }

    private ConfigHelperPresetService.SeasonNineTuningOptions CurrentSeasonNineOptions() =>
        new(
            this._s9MasterLevelMaxCap,
            this._s9MuunEvoPointMultiplier,
            this._s9PentagramMaterialsEnabled,
            this._s9PentagramMonstersHaveElements,
            this._s9PentagramCriticalBonusPct);

    private ConfigHelperPresetService.SeasonNinePresetPreview BuildSeasonNinePreview() =>
        ConfigHelperPresetService.PreviewSeasonNineTuning(
            this._seasonNineState,
            this.CurrentSeasonNineOptions(),
            this.IsSeasonNine,
            IsVi);

    private void ApplySeasonNinePreset()
    {
        if (!this.EnsureOverwriteConfirmedForSection("seasonNine"))
        {
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        var result = ConfigHelperPresetService.ApplySeasonNineTuning(
            this._seasonNineState,
            this.CurrentSeasonNineOptions(),
            this.IsSeasonNine,
            IsVi);
        if (!result.Success)
        {
            this.SetStatus(
                result.ErrorMessage ?? L("Invalid Season 9 Master Skill, Muun & Pentagram settings.", "Thông số Master Skill, Muun & Pentagram Season 9 không hợp lệ."),
                isError: true);
            return;
        }

        this._seasonNineRollbackSnapshot = result.RollbackSnapshot;
        this._seasonNineDirty = true;
        this.MarkSectionSyncedAfterApply("seasonNine");
        this.CommitRollbackSnapshotAfterApply(
            before,
            "Season 9 Systems",
            "Hệ thống Season 9",
            $"Applied Season 9 Master Skill, Muun & Pentagram tuning ({result.UpdatedCount} settings updated).",
            $"Đã áp dụng cấu hình Master Skill, Muun & Pentagram Season 9 ({result.UpdatedCount} mục).");
        this.SetStatus(
            L($"Applied Season 9 Master Skill, Muun & Pentagram tuning ({result.UpdatedCount} settings updated). Click Save Changes to persist.",
              $"Đã áp dụng cấu hình Master Skill, Muun & Pentagram Season 9 ({result.UpdatedCount} mục). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ResetSeasonNineDefaults()
    {
        var result = ConfigHelperPresetService.ResetSeasonNineToDefaults(this._seasonNineState, this.IsSeasonNine, IsVi);
        if (!result.Success)
        {
            this.SetStatus(
                result.ErrorMessage ?? L("Season 9 tuning is only available on Season 9.", "Cấu hình Season 9 chỉ khả dụng trên server Season 9."),
                isError: true);
            return;
        }

        this._seasonNineRollbackSnapshot = result.RollbackSnapshot;
        this._seasonNineDirty = true;
        this.SelectSeasonNinePreset(ConfigHelperPresetService.SeasonNinePresets[0]);
        this.SetStatus(
            L("Reset Season 9 Master Skill, Muun & Pentagram settings to S9 Retail defaults. Click Save Changes to persist.",
              "Đã khôi phục Master Skill, Muun & Pentagram Season 9 về mặc định S9 Nguyên Bản. Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void RollbackSeasonNinePreset()
    {
        if (this._seasonNineRollbackSnapshot is null)
        {
            return;
        }

        var restored = ConfigHelperPresetService.RollbackSeasonNineSnapshot(
            this._seasonNineState,
            this._seasonNineRollbackSnapshot,
            this.IsSeasonNine);
        this._seasonNineRollbackSnapshot = null;
        this._seasonNineDirty = true;
        this.SyncSeasonNineFieldsFromState();
        this.SetStatus(
            L($"Rolled back {restored} Season 9 Master Skill, Muun & Pentagram settings.",
              $"Đã hoàn tác {restored} mục cấu hình Master Skill, Muun & Pentagram Season 9."),
            isError: false);
    }

    private string ActiveCatalogSeasonKey =>
        this.IsClassicSeason
            ? HnmoSeasonInstance.Classic
            : this.IsSeasonNine
                ? HnmoSeasonInstance.SeasonNine
                : (this.Services is not null ? AdminPanelSeason.Of(this.Services) : HnmoSeasonInstance.Current);

    private string ActiveSeasonForMatrix =>
        ConfigHelperSeasonApplicabilityMatrix.NormalizeSeason(
            this._seasonGuardOverride ?? this.ActiveCatalogSeasonKey);

    private bool IsGensApplicable =>
        ConfigHelperSeasonApplicabilityMatrix.IsApplicable(
            ConfigHelperSeasonApplicabilityMatrix.ControlGens,
            this.ActiveSeasonForMatrix);

    private bool IsMasterSkillApplicable =>
        ConfigHelperSeasonApplicabilityMatrix.IsApplicable(
            ConfigHelperSeasonApplicabilityMatrix.ControlMasterSkill,
            this.ActiveSeasonForMatrix);

    private bool IsSectionVisibleBySeasonFilter(int sectionNumber) =>
        !this._hideNonApplicableSections
        || ConfigHelperSeasonApplicabilityMatrix.IsSectionApplicable(sectionNumber, this.ActiveSeasonForMatrix);

    private bool IsRuleApplicable(string ruleId) =>
        ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ruleId, this.ActiveSeasonForMatrix);

    private string SeasonBadgeText(string ruleId) =>
        ConfigHelperSeasonApplicabilityMatrix.GetBadgeText(ruleId, IsVi);

    private string SeasonBadgeClass(string ruleId) =>
        ConfigHelperSeasonApplicabilityMatrix.GetBadgeCssClass(ruleId, this.ActiveSeasonForMatrix);

    private string SeasonTooltip(string ruleId) =>
        ConfigHelperSeasonApplicabilityMatrix.GetTooltipOrExplanation(ruleId, this.ActiveSeasonForMatrix, IsVi);

    private int ApplicableSectionCountFor(string seasonKey) =>
        Enumerable.Range(1, 12).Count(n => ConfigHelperSeasonApplicabilityMatrix.IsSectionApplicable(n, seasonKey));

    private void OnSeasonGuardChanged(ChangeEventArgs e)
    {
        var value = e.Value?.ToString();
        this._seasonGuardOverride = string.IsNullOrWhiteSpace(value)
            ? null
            : ConfigHelperSeasonApplicabilityMatrix.NormalizeSeason(value);
    }

    private void ResetSeasonGuard()
    {
        this._seasonGuardOverride = null;
        this._hideNonApplicableSections = false;
    }

    private IReadOnlyList<ConfigHelperPresetService.CatalogSectionInfo> VisibleMasterHubSections =>
        ConfigHelperPresetService.GetVisibleMasterHubSections(this._catalogSeasonFilter, this.ActiveCatalogSeasonKey);

    private IReadOnlyList<ConfigHelperPresetService.PresetCatalogEntry> FilteredCatalogEntries =>
        ConfigHelperPresetService.SearchPresetCatalog(
            this._catalogSearchQuery,
            this._catalogSeasonFilter,
            this.ActiveCatalogSeasonKey);

    private ConfigHelperPresetService.CatalogPresetPreview? ActiveCatalogPreview =>
        ConfigHelperPresetService.PreviewCatalogPreset(this._previewedCatalogEntryId);

    private void SelectCatalogPreview(string entryId)
    {
        this._previewedCatalogEntryId = string.Equals(this._previewedCatalogEntryId, entryId, StringComparison.Ordinal)
            ? null
            : entryId;
    }

    private void ClearCatalogFilters()
    {
        this._catalogSearchQuery = string.Empty;
        this._catalogSeasonFilter = ConfigHelperPresetService.CatalogSeasonCurrent;
        this._previewedCatalogEntryId = null;
    }

    private string DownloadJsonDataUri =>
        string.IsNullOrWhiteSpace(this._presetJsonText)
            ? "#"
            : "data:application/json;charset=utf-8," + Uri.EscapeDataString(this._presetJsonText);

    private ConfigHelperPresetService.ConfigHelperPresetDocument BuildCurrentPresetDocument()
    {
        var pvp = this.CurrentPvpSiegeOptions(out _);
        return new ConfigHelperPresetService.ConfigHelperPresetDocument(
            SchemaVersion: ConfigHelperPresetService.PresetJsonSchemaVersion,
            Season: this.ActiveCatalogSeasonKey,
            Skill: this.CurrentSkillOptions(),
            Drop: this.CurrentDropOptions(),
            ChaosMix: this.CurrentChaosOptions(),
            Monster: this.CurrentMonsterOptions(),
            Schedule: this.CurrentScheduleOptions(),
            PvpSiege: pvp,
            Economy: this.CurrentEconomyOptions(),
            Progression: this.CurrentProgressionOptions(),
            ShopVip: this.CurrentShopVipOptions(),
            GuildPartySocial: this.CurrentGuildPartySocialOptions(),
            SecurityGuard: this.CurrentSecurityGuardOptions(),
            SeasonNine: this.IsSeasonNine ? this.CurrentSeasonNineOptions() : null);
    }

    private void ExportPresetJson()
    {
        this._presetIoError = null;
        this._pendingImportDocument = null;
        this._pendingImportDiffRows = [];
        this._hasPreviewedImport = false;
        this._presetJsonText = ConfigHelperPresetService.ExportPresetJson(this.BuildCurrentPresetDocument());
        this._presetIoSuccess = L(
            "Exported current configuration to secret-free JSON.",
            "Đã xuất cấu hình hiện tại ra JSON an toàn (không chứa khóa bí mật).");
    }

    private async Task CopyExportedJsonAsync()
    {
        if (string.IsNullOrWhiteSpace(this._presetJsonText))
        {
            this.ExportPresetJson();
        }

        if (this.JsRuntime is not null)
        {
            try
            {
                await this.JsRuntime.InvokeVoidAsync("navigator.clipboard.writeText", this._presetJsonText).ConfigureAwait(true);
            }
            catch
            {
                // Clipboard API may be unavailable in headless or restricted contexts.
            }
        }

        this._presetIoError = null;
        this._presetIoSuccess = L(
            "JSON preset copied to clipboard.",
            "Đã sao chép JSON gói cấu hình vào bộ nhớ tạm.");
    }

    private async Task OnPresetFileSelectedAsync(InputFileChangeEventArgs e)
    {
        this._presetIoError = null;
        this._presetIoSuccess = null;

        try
        {
            const long maxBytes = 1_048_576;
            await using var stream = e.File.OpenReadStream(maxBytes);
            using var reader = new StreamReader(stream);
            this._presetJsonText = await reader.ReadToEndAsync().ConfigureAwait(true);
            this.PreviewImportJson();
        }
        catch (Exception)
        {
            this._pendingImportDocument = null;
            this._pendingImportDiffRows = [];
            this._hasPreviewedImport = false;
            this._presetIoError = L(
                "Failed to read the uploaded JSON file. Please check that the file is valid UTF-8 text and under 1 MB.",
                "Không thể đọc tệp JSON đã tải lên. Vui lòng kiểm tra tệp là văn bản UTF-8 hợp lệ và nhỏ hơn 1 MB.");
        }
    }

    private void PreviewImportJson()
    {
        this._presetIoError = null;
        this._presetIoSuccess = null;

        var result = ConfigHelperPresetService.ImportPresetJson(
            this._presetJsonText,
            this._gameConfiguration,
            this.IsClassicSeason,
            IsVi);

        if (!result.IsValid || result.Document is null)
        {
            this._pendingImportDocument = null;
            this._pendingImportDiffRows = [];
            this._hasPreviewedImport = false;
            this._presetIoError = result.ErrorMessage;
            return;
        }

        this._pendingImportDocument = result.Document;
        this._pendingImportDiffRows = ConfigHelperPresetService.ComputePresetDiff(
            this.BuildCurrentPresetDocument(),
            result.Document);
        this._hasPreviewedImport = true;
    }

    private void CancelImportPreview()
    {
        this._pendingImportDocument = null;
        this._pendingImportDiffRows = [];
        this._hasPreviewedImport = false;
        this._presetIoError = null;
        this._presetIoSuccess = null;
    }

    private void ApplyImportedPreset()
    {
        if (this._pendingImportDocument is not { } doc)
        {
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        this.ApplyDocumentSections(doc, applyRelativeEntityTuning: true);

        var appliedCount = this._pendingImportDiffRows.Count;
        this._pendingImportDocument = null;
        this._pendingImportDiffRows = [];
        this._hasPreviewedImport = false;
        this._presetIoError = null;
        this._presetIoSuccess = L(
            $"Applied imported JSON preset ({appliedCount} changed settings). Click Save Changes to persist.",
            $"Đã áp dụng gói JSON đã nhập ({appliedCount} thông số thay đổi). Nhấn Lưu thay đổi để ghi lại.");
        this._sectionsWithLiveManualOverrides.Clear();
        this._confirmOverwriteManualOverrides = false;
        this._rawItemDropDurationSeconds = this._itemDropDurationSeconds;
        this._rawMoneyDropDurationSeconds = this._moneyDropDurationSeconds;
        this._rawMaxItemOptionLevel = this._maxItemOptionLevel;
        this._rawExcellentDropLevelDelta = this._excellentDropLevelDelta;
        this._liveManualBaseline = this.BuildCurrentPresetDocument();
        this.CommitRollbackSnapshotAfterApply(
            before,
            "Imported JSON Preset",
            "Gói JSON Đã Nhập",
            $"Applied imported JSON preset ({appliedCount} changed settings).",
            $"Đã áp dụng gói JSON đã nhập ({appliedCount} thông số thay đổi).");
        this.SetStatus(this._presetIoSuccess, isError: false);
    }

    private void ApplyDocumentSections(
        ConfigHelperPresetService.ConfigHelperPresetDocument doc,
        bool applyRelativeEntityTuning)
    {
        // 1. Skill
        this._manaMultiplier = doc.Skill.ManaMultiplier;
        this._abilityMultiplier = doc.Skill.AbilityMultiplier;
        this._buffDurationMultiplier = doc.Skill.BuffDurationMultiplier;
        if (applyRelativeEntityTuning && this._skills.Count > 0)
        {
            ConfigHelperPresetService.ApplySkillTuning(this._skills, doc.Skill, IsVi);
        }

        // 2. Drop
        this._dropChanceMultiplier = doc.Drop.DropChanceMultiplier;
        this._dropScope = doc.Drop.Scope;
        this._applyGeneralDropSettings = doc.Drop.ApplyGeneralDropSettings;
        this._itemDropDurationSeconds = doc.Drop.ItemDropDurationSeconds;
        this._moneyDropDurationSeconds = doc.Drop.MoneyDropDurationSeconds;
        this._maxItemOptionLevel = doc.Drop.MaxItemOptionLevel;
        this._excellentDropLevelDelta = doc.Drop.ExcellentDropLevelDelta;
        if (applyRelativeEntityTuning && this._gameConfiguration is not null)
        {
            ConfigHelperPresetService.ApplyDropTuning(this._gameConfiguration, doc.Drop, IsVi);
        }

        // 3. Chaos Mix
        this._chaosSuccessMultiplier = doc.ChaosMix.SuccessRateMultiplier;
        this._chaosZenMultiplier = doc.ChaosMix.ZenCostMultiplier;
        this._chaosMaxSuccessCap = doc.ChaosMix.MaxSuccessPercentCap;
        this._chaosScope = doc.ChaosMix.Scope;
        if (applyRelativeEntityTuning && this._gameConfiguration is not null)
        {
            ConfigHelperPresetService.ApplyChaosMixTuning(this._gameConfiguration, doc.ChaosMix, IsVi);
        }

        // 4. Monster
        this._monsterMapScope = doc.Monster.Scope;
        this._selectedMonsterMapNumber = doc.Monster.TargetMapNumber;
        this._monsterHealthMultiplier = doc.Monster.HealthMultiplier;
        this._monsterDamageMultiplier = doc.Monster.DamageMultiplier;
        this._monsterDefenseMultiplier = doc.Monster.DefenseMultiplier;
        if (applyRelativeEntityTuning && this._gameConfiguration is not null)
        {
            ConfigHelperPresetService.ApplyMonsterTuning(this._gameConfiguration, doc.Monster, IsVi);
        }

        // 5. Schedule
        this._scheduleTarget = doc.Schedule.Target;
        this._scheduleIntervalMinutes = doc.Schedule.IntervalMinutes;
        this._scheduleStartTimeText = doc.Schedule.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture);
        var schedResult = ConfigHelperPresetService.ApplyScheduleTuning(this._scheduleState, doc.Schedule, IsVi);
        if (schedResult.Success)
        {
            this._scheduleRollbackSnapshot = schedResult.RollbackSnapshot;
            this._scheduleDirty = true;
        }

        // 6. PvP & Siege
        var pvp = doc.PvpSiege;
        this._pvpCombatLimitsEnabled = pvp.CombatLimitsEnabled;
        this._pvpDamageReductionPercent = pvp.PvpDamageReductionPercent;
        this._pvpSiegeDamageReductionPercent = pvp.CastleSiegeDamageReductionPercent;
        this._pvpMaxDamagePerHit = pvp.MaxDamagePerHit;
        this._pvpClassDamagePercent = pvp.PvpClassDamagePercent;
        this._pkClearZenCostPerKill = pvp.PkClearZenCostPerKill;
        this._pkClearAllowRegularPlayers = pvp.PkClearAllowRegularPlayers;
        this._duelMaxScore = pvp.DuelMaxScore;
        this._duelEntranceFee = pvp.DuelEntranceFee;
        this._duelMinLevel = pvp.DuelMinLevel;
        this._duelMaxSpectators = pvp.DuelMaxSpectators;
        this._gensMinLevel = pvp.GensMinLevel;
        this._gensStartingContribution = pvp.GensStartingContribution;
        this._gensRejoinWaitHours = pvp.GensRejoinWaitHours;
        this._gensRewardStartDay = pvp.GensRewardStartDay;
        this._gensRewardEndDay = pvp.GensRewardEndDay;
        this._gensRankingIntervalHours = pvp.GensRankingIntervalHours;
        this._gensRankContributionMultiplier = pvp.GensRankContributionMultiplier;
        this._gensRewardCountMultiplier = pvp.GensRewardCountMultiplier;
        this._gensAllowPartyWithOtherGens = pvp.GensAllowPartyWithOtherGens;
        this._siegeEnabled = pvp.SiegeEnabled;
        this._siegeCrownHoldSeconds = pvp.SiegeCrownHoldSeconds;
        this._siegeRegisterMinLevel = pvp.SiegeRegisterMinLevel;
        this._siegeRegisterMinMembers = pvp.SiegeRegisterMinMembers;
        this._siegeMaxAttackingGuilds = pvp.SiegeMaxAttackingGuilds;
        this._siegeLordsMixEnabled = pvp.SiegeLordsMixEnabled;
        this._siegeLordsMixLimit = pvp.SiegeLordsMixLimit;
        this._siegeOpposingDamageReductionPercent = pvp.SiegeOpposingDamageReductionPercent;
        this._siegeBattleDay = pvp.SiegeBattleDay;
        this._siegeBattleTimeText = $"{pvp.SiegeBattleHour:00}:{pvp.SiegeBattleMinute:00}";
        var pvpResult = ConfigHelperPresetService.ApplyPvpSiegeTuning(this._pvpSiegeState, pvp, this.IsClassicSeason, IsVi);
        if (pvpResult.Success)
        {
            this._pvpSiegeRollbackSnapshot = pvpResult.RollbackSnapshot;
            this._pvpSiegeDirty = true;
        }

        // 7. Economy
        var eco = doc.Economy;
        this._ecoMaxInventoryMoney = eco.MaxInventoryMoney;
        this._ecoMaxVaultMoney = eco.MaxVaultMoney;
        this._ecoClampMoneyOnPickup = eco.ClampMoneyOnPickup;
        this._ecoZenDropMultiplierPercent = eco.ZenDropMultiplierPercent;
        this._ecoShopMaxCoinAmount = eco.ShopMaxCoinAmount;
        this._ecoShopMaxItemAmount = eco.ShopMaxItemAmount;
        this._ecoGoblinPointsPerInterval = eco.GoblinPointsPerInterval;
        this._ecoAuctionFeePercent = eco.AuctionFeePercent;
        this._ecoAuctionListingZenFee = eco.AuctionListingZenFee;
        this._ecoMaxAuctionsPerAccount = eco.MaxAuctionsPerAccount;
        this._ecoMarketFeePercent = eco.MarketFeePercent;
        this._ecoMarketListingZenFee = eco.MarketListingZenFee;
        this._ecoMaxMarketListingsPerAccount = eco.MaxMarketListingsPerAccount;
        this._ecoEscrowFeePercent = eco.EscrowFeePercent;
        this._ecoDefaultVaultCount = eco.DefaultVaultCount;
        this._ecoMaxVaultsPerAccount = eco.MaxVaultsPerAccount;
        this._ecoVipExtraVaults = eco.VipExtraVaults;
        this._ecoPurchaseExtraVaultCost = eco.PurchaseExtraVaultCost;
        this._ecoOfflineTradeMaxDurationHours = eco.OfflineTradeMaxDurationHours;
        this._ecoOfflineTradeOpenFeeZen = eco.OfflineTradeOpenFeeZen;
        this._ecoOfflineTradeMinimumLevel = eco.OfflineTradeMinimumLevel;
        this._ecoOfflineTradeAllowCoinCurrencies = eco.OfflineTradeAllowCoinCurrencies;
        this._ecoBlessDropMultiplier = eco.BlessDropMultiplier;
        this._ecoSoulDropMultiplier = eco.SoulDropMultiplier;
        this._ecoChaosDropMultiplier = eco.ChaosDropMultiplier;
        this._ecoLifeDropMultiplier = eco.LifeDropMultiplier;
        this._ecoCreationDropMultiplier = eco.CreationDropMultiplier;
        var ecoResult = ConfigHelperPresetService.ApplyEconomyTuning(this._economyState, eco, IsVi);
        if (ecoResult.Success)
        {
            this._economyRollbackSnapshot = ecoResult.RollbackSnapshot;
            this._economyDirty = true;
        }

        // 8. Progression
        var prog = doc.Progression;
        this._progExperienceRate = prog.ExperienceRate;
        this._progMasterExperienceRate = prog.MasterExperienceRate;
        this._progMaximumLevel = prog.MaximumLevel;
        this._progMaximumMasterLevel = prog.MaximumMasterLevel;
        this._progMinMonsterLevelForMasterExp = prog.MinimumMonsterLevelForMasterExperience;
        this._progPreventExpOverflow = prog.PreventExperienceOverflow;
        this._progMaximumResets = prog.MaximumResets;
        this._progTier1RequiredLevel = prog.Tier1RequiredLevel;
        this._progTier1LevelAfterReset = prog.Tier1LevelAfterReset;
        this._progTier1Zen = prog.Tier1Zen;
        this._progTier1ZenTimesReset = prog.Tier1ZenTimesResetNumber;
        this._progTier1Points = prog.Tier1Points;
        this._progTier1DailyLimit = prog.Tier1DailyLimit;
        this._progTier2RequiredLevel = prog.Tier2RequiredLevel;
        this._progTier2LevelAfterReset = prog.Tier2LevelAfterReset;
        this._progTier2Zen = prog.Tier2Zen;
        this._progTier2ZenTimesReset = prog.Tier2ZenTimesResetNumber;
        this._progTier2Points = prog.Tier2Points;
        this._progTier2DailyLimit = prog.Tier2DailyLimit;
        this._progTier3RequiredLevel = prog.Tier3RequiredLevel;
        this._progTier3LevelAfterReset = prog.Tier3LevelAfterReset;
        this._progTier3Zen = prog.Tier3Zen;
        this._progTier3ZenTimesReset = prog.Tier3ZenTimesResetNumber;
        this._progTier3Points = prog.Tier3Points;
        this._progTier3DailyLimit = prog.Tier3DailyLimit;
        this._progRelifeEnabled = prog.RelifeEnabled;
        this._progRelifeResetsNeeded = prog.RelifeResetsNeeded;
        this._progRelifeRequiredLevel = prog.RelifeRequiredLevel;
        this._progRelifeLevelAfterRelife = prog.RelifeLevelAfterRelife;
        this._progRelifeZen = prog.RelifeZen;
        this._progRelifePointsPerRelife = prog.RelifePointsPerRelife;
        this._progRelifeMaximumRelifes = prog.RelifeMaximumRelifes;
        this._progRelifeDailyLimit = prog.RelifeDailyLimit;
        this._progClassRows = prog.ClassRows.ToList();
        var progResult = ConfigHelperPresetService.ApplyProgressionTuning(this._progressionState, prog, this.IsClassicSeason, IsVi);
        if (progResult.Success)
        {
            this._progressionRollbackSnapshot = progResult.RollbackSnapshot;
            this._progressionDirty = true;
        }

        // 9. Shop & VIP
        var shop = doc.ShopVip;
        this._shopVipGlobalDiscountPercent = shop.GlobalDiscountPercent;
        this._shopVipEnabled = shop.VipEnabled;
        this._shopVipShowChatBadge = shop.VipShowChatBadge;
        this._shopVipBronzeWeeklyPrice = shop.VipBronzeWeeklyPrice;
        this._shopVipSilverWeeklyPrice = shop.VipSilverWeeklyPrice;
        this._shopVipGoldWeeklyPrice = shop.VipGoldWeeklyPrice;
        this._shopCashShopMultiplier = shop.CashShopPriceMultiplier;
        this._shopVipItemRows = shop.Items.ToList();
        var shopResult = ConfigHelperPresetService.ApplyShopVipTuning(this._shopVipState, shop, IsVi);
        if (shopResult.Success)
        {
            this._shopVipRollbackSnapshot = shopResult.RollbackSnapshot;
            this._shopVipDirty = true;
        }

        // 10. Guild, Party-EXP & Social
        var gps = doc.GuildPartySocial;
        this._gpsGuildMinCreateLevel = gps.GuildMinimumCreateLevel;
        this._gpsGuildMaxMembers = gps.GuildMaximumMembers;
        this._gpsMaxAlliances = gps.MaxAlliances;
        this._gpsAllianceMinGuildMembers = gps.MinimumAllianceGuildMembers;
        this._gpsParty2ExpPercent = gps.Party2ExpPercent;
        this._gpsParty2DiffClassExpPercent = gps.Party2DiffClassExpPercent;
        this._gpsParty3ExpPercent = gps.Party3ExpPercent;
        this._gpsParty3DiffClassExpPercent = gps.Party3DiffClassExpPercent;
        this._gpsParty4ExpPercent = gps.Party4ExpPercent;
        this._gpsParty4DiffClassExpPercent = gps.Party4DiffClassExpPercent;
        this._gpsParty5ExpPercent = gps.Party5ExpPercent;
        this._gpsParty5DiffClassExpPercent = gps.Party5DiffClassExpPercent;
        this._gpsPostMinLevel = gps.PostMinimumLevel;
        this._gpsPostZenCost = gps.PostZenCost;
        this._gpsPostCooldownSeconds = gps.PostCooldownSeconds;
        this._gpsWhisperMinLevel = gps.WhisperMinimumLevel;
        var gpsResult = ConfigHelperPresetService.ApplyGuildPartySocialTuning(this._guildPartySocialState, gps, this._persistenceContext, IsVi);
        if (gpsResult.Success)
        {
            this._guildPartySocialRollbackSnapshot = gpsResult.RollbackSnapshot;
            this._guildPartySocialDirty = true;
        }

        // 11. Security Guard
        var sec = doc.SecurityGuard;
        this._secPreAuthMaxConcurrentPerIp = sec.PreAuthMaxConcurrentPerIp;
        this._secAntiCheatMaxConnectionsPerIp = sec.AntiCheatMaxConnectionsPerIp;
        this._secLoginLimitsMaxWindowsPerIp = sec.LoginLimitsMaxWindowsPerIp;
        this._secExemptLoopback = sec.ExemptLoopback;
        this._secAccountSafetyMaxWrongTries = sec.AccountSafetyMaxWrongTries;
        this._secAccountSafetyLockoutMinutes = sec.AccountSafetyLockoutMinutes;
        this._secPreAuthMalformedIpStrikeThreshold = sec.PreAuthMalformedIpStrikeThreshold;
        this._secPreAuthBanSeconds = sec.PreAuthBanSeconds;
        this._secDetectPacketFlood = sec.DetectPacketFlood;
        this._secPacketFloodWindowSeconds = sec.PacketFloodWindowSeconds;
        this._secPacketFloodMaxPacketsPerWindow = sec.PacketFloodMaxPacketsPerWindow;
        this._secPacketFloodSustainedWindows = sec.PacketFloodSustainedWindows;
        this._secChatMaximumRepeats = sec.ChatMaximumRepeats;
        this._secChatRepeatSeconds = sec.ChatRepeatSeconds;
        this._secChatMaximumLines = sec.ChatMaximumLines;
        this._secChatLineSeconds = sec.ChatLineSeconds;
        this._secPostEscrowTradeCooldownHours = sec.PostEscrowTradeCooldownHours;
        this._secRequirePinForTrade = sec.RequirePinForTrade;
        var secResult = ConfigHelperPresetService.ApplySecurityGuardTuning(this._securityGuardState, sec, IsVi);
        if (secResult.Success)
        {
            this._securityGuardRollbackSnapshot = secResult.RollbackSnapshot;
            this._securityGuardDirty = true;
        }

        // 12. Season 9
        if (this.IsSeasonNine && doc.SeasonNine is { } s9)
        {
            this._s9MasterLevelMaxCap = s9.MasterLevelMaxCap;
            this._s9MuunEvoPointMultiplier = s9.MuunEvoPointMultiplier;
            this._s9PentagramMaterialsEnabled = s9.PentagramMaterialsEnabled;
            this._s9PentagramMonstersHaveElements = s9.PentagramMonstersHaveElements;
            this._s9PentagramCriticalBonusPct = s9.PentagramCriticalBonusPct;
            var s9Result = ConfigHelperPresetService.ApplySeasonNineTuning(this._seasonNineState, s9, true, IsVi);
            if (s9Result.Success)
            {
                this._seasonNineRollbackSnapshot = s9Result.RollbackSnapshot;
                this._seasonNineDirty = true;
            }
        }
    }

    private ConfigHelperConflictEvaluator.ConflictReport CurrentConflictReport
    {
        get
        {
            if (this._liveManualBaseline is null)
            {
                return ConfigHelperConflictEvaluator.ConflictReport.Empty;
            }

            return ConfigHelperConflictEvaluator.Evaluate(
                this.BuildLiveManualDocument(),
                this.BuildSelectedPresetDocument());
        }
    }

    private void InitializeConflictBaseline()
    {
        this._sectionsWithLiveManualOverrides.Clear();
        this._confirmOverwriteManualOverrides = false;
        this._liveManualBaseline = this.BuildLiveManualDocumentCore();

        var report = ConfigHelperConflictEvaluator.Evaluate(
            this._liveManualBaseline,
            this.BuildSelectedPresetDocument());

        foreach (var conflict in report.Conflicts)
        {
            if (conflict.IsOutOfRange ||
                conflict.SectionKey is "skill" or "drop" or "chaosMix" or "monster" or "schedule")
            {
                this._sectionsWithLiveManualOverrides.Add(conflict.SectionKey);
            }
        }
    }

    private bool EnsureOverwriteConfirmedForSection(string sectionKey)
    {
        if (!this._sectionsWithLiveManualOverrides.Contains(sectionKey) || this._confirmOverwriteManualOverrides)
        {
            return true;
        }

        this.SetStatus(
            L("Manual or out-of-range overrides detected. Check 'Confirm Overwrite' in the Conflict Banner before applying this preset.",
              "Phát hiện giá trị ghi đè thủ công hoặc ngoài giới hạn. Hãy tick 'Xác nhận ghi đè' tại bảng cảnh báo xung đột trước khi áp dụng."),
            isError: true);
        return false;
    }

    private void MarkSectionSyncedAfterApply(string sectionKey)
    {
        this._sectionsWithLiveManualOverrides.Remove(sectionKey);
        this._confirmOverwriteManualOverrides = false;
        this._liveManualBaseline = this.BuildLiveManualDocumentCore();
    }

    private void KeepManualValues()
    {
        if (this._liveManualBaseline is { } baseline)
        {
            this._manaMultiplier = baseline.Skill.ManaMultiplier;
            this._abilityMultiplier = baseline.Skill.AbilityMultiplier;
            this._buffDurationMultiplier = baseline.Skill.BuffDurationMultiplier;

            this._dropChanceMultiplier = baseline.Drop.DropChanceMultiplier;
            this._dropScope = baseline.Drop.Scope;
            this._applyGeneralDropSettings = baseline.Drop.ApplyGeneralDropSettings;
            this._itemDropDurationSeconds = Math.Clamp(
                baseline.Drop.ItemDropDurationSeconds,
                ConfigHelperPresetService.MinDropDurationSeconds,
                ConfigHelperPresetService.MaxDropDurationSeconds);
            this._moneyDropDurationSeconds = Math.Clamp(
                baseline.Drop.MoneyDropDurationSeconds,
                ConfigHelperPresetService.MinDropDurationSeconds,
                ConfigHelperPresetService.MaxDropDurationSeconds);
            this._maxItemOptionLevel = (byte)Math.Clamp(
                baseline.Drop.MaxItemOptionLevel,
                ConfigHelperPresetService.MinMaxItemOptionLevel,
                ConfigHelperPresetService.MaxMaxItemOptionLevel);
            this._excellentDropLevelDelta = baseline.Drop.ExcellentDropLevelDelta;
        }

        this._confirmOverwriteManualOverrides = false;
        this.SetStatus(
            L("Kept current manual values; preset overwrite was not applied.",
              "Đã giữ nguyên các giá trị thủ công hiện tại; chưa ghi đè gói cấu hình."),
            isError: false);
    }

    private void ConfirmOverwriteAndApplySelectedPresets()
    {
        if (!this._confirmOverwriteManualOverrides)
        {
            this.SetStatus(
                L("Please check 'Confirm Overwrite' before applying presets over manual values.",
                  "Vui lòng tick 'Xác nhận ghi đè' trước khi áp dụng gói lên giá trị thủ công."),
                isError: true);
            return;
        }

        var before = this.CaptureRollbackSnapshotBeforeApply();
        var selected = this.BuildSelectedPresetDocument();
        var conflictSections = this.CurrentConflictReport.Conflicts
            .Select(c => c.SectionKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (conflictSections.Contains("skill") && this._skills.Count > 0)
        {
            this._manaMultiplier = selected.Skill.ManaMultiplier;
            this._abilityMultiplier = selected.Skill.AbilityMultiplier;
            this._buffDurationMultiplier = selected.Skill.BuffDurationMultiplier;
            ConfigHelperPresetService.ApplySkillTuning(this._skills, selected.Skill, IsVi);
        }

        if (conflictSections.Contains("drop") && this._gameConfiguration is not null)
        {
            this._dropChanceMultiplier = selected.Drop.DropChanceMultiplier;
            this._dropScope = selected.Drop.Scope;
            this._applyGeneralDropSettings = selected.Drop.ApplyGeneralDropSettings;
            this._itemDropDurationSeconds = selected.Drop.ItemDropDurationSeconds;
            this._moneyDropDurationSeconds = selected.Drop.MoneyDropDurationSeconds;
            this._maxItemOptionLevel = selected.Drop.MaxItemOptionLevel;
            this._excellentDropLevelDelta = selected.Drop.ExcellentDropLevelDelta;
            this._rawItemDropDurationSeconds = selected.Drop.ItemDropDurationSeconds;
            this._rawMoneyDropDurationSeconds = selected.Drop.MoneyDropDurationSeconds;
            this._rawMaxItemOptionLevel = selected.Drop.MaxItemOptionLevel;
            this._rawExcellentDropLevelDelta = selected.Drop.ExcellentDropLevelDelta;
            ConfigHelperPresetService.ApplyDropTuning(this._gameConfiguration, selected.Drop, IsVi);
        }

        if (conflictSections.Contains("chaosMix") && this._gameConfiguration is not null)
        {
            this._chaosSuccessMultiplier = selected.ChaosMix.SuccessRateMultiplier;
            this._chaosZenMultiplier = selected.ChaosMix.ZenCostMultiplier;
            this._chaosMaxSuccessCap = selected.ChaosMix.MaxSuccessPercentCap;
            this._chaosScope = selected.ChaosMix.Scope;
            ConfigHelperPresetService.ApplyChaosMixTuning(this._gameConfiguration, selected.ChaosMix, IsVi);
        }

        if (conflictSections.Contains("monster") && this._gameConfiguration is not null)
        {
            this._monsterHealthMultiplier = selected.Monster.HealthMultiplier;
            this._monsterDamageMultiplier = selected.Monster.DamageMultiplier;
            this._monsterDefenseMultiplier = selected.Monster.DefenseMultiplier;
            ConfigHelperPresetService.ApplyMonsterTuning(this._gameConfiguration, selected.Monster, IsVi);
        }

        if (conflictSections.Contains("schedule"))
        {
            this._scheduleIntervalMinutes = selected.Schedule.IntervalMinutes;
            var res = ConfigHelperPresetService.ApplyScheduleTuning(this._scheduleState, selected.Schedule, IsVi);
            if (res.Success)
            {
                this._scheduleRollbackSnapshot = res.RollbackSnapshot;
                this._scheduleDirty = true;
            }
        }

        if (conflictSections.Contains("pvpSiege"))
        {
            var res = ConfigHelperPresetService.ApplyPvpSiegeTuning(this._pvpSiegeState, selected.PvpSiege, this.IsClassicSeason, IsVi);
            if (res.Success)
            {
                this._pvpSiegeRollbackSnapshot = res.RollbackSnapshot;
                this._pvpSiegeDirty = true;
                this.SyncPvpSiegeFieldsFromState();
            }
        }

        if (conflictSections.Contains("economy"))
        {
            var res = ConfigHelperPresetService.ApplyEconomyTuning(this._economyState, selected.Economy, IsVi);
            if (res.Success)
            {
                this._economyRollbackSnapshot = res.RollbackSnapshot;
                this._economyDirty = true;
                this.SyncEconomyFieldsFromState();
            }
        }

        if (conflictSections.Contains("progression"))
        {
            var res = ConfigHelperPresetService.ApplyProgressionTuning(this._progressionState, selected.Progression, this.IsClassicSeason, IsVi);
            if (res.Success)
            {
                this._progressionRollbackSnapshot = res.RollbackSnapshot;
                this._progressionDirty = true;
                this.SyncProgressionFieldsFromState();
            }
        }

        if (conflictSections.Contains("shopVip"))
        {
            var res = ConfigHelperPresetService.ApplyShopVipTuning(this._shopVipState, selected.ShopVip, IsVi);
            if (res.Success)
            {
                this._shopVipRollbackSnapshot = res.RollbackSnapshot;
                this._shopVipDirty = true;
                this.SyncShopVipFieldsFromState();
            }
        }

        if (conflictSections.Contains("guildPartySocial"))
        {
            var res = ConfigHelperPresetService.ApplyGuildPartySocialTuning(this._guildPartySocialState, selected.GuildPartySocial, this._persistenceContext, IsVi);
            if (res.Success)
            {
                this._guildPartySocialRollbackSnapshot = res.RollbackSnapshot;
                this._guildPartySocialDirty = true;
                this.SyncGuildPartySocialFieldsFromState();
            }
        }

        if (conflictSections.Contains("securityGuard"))
        {
            var res = ConfigHelperPresetService.ApplySecurityGuardTuning(this._securityGuardState, selected.SecurityGuard, IsVi);
            if (res.Success)
            {
                this._securityGuardRollbackSnapshot = res.RollbackSnapshot;
                this._securityGuardDirty = true;
                this.SyncSecurityGuardFieldsFromState();
            }
        }

        if (this.IsSeasonNine && conflictSections.Contains("seasonNine") && selected.SeasonNine is { } s9)
        {
            var res = ConfigHelperPresetService.ApplySeasonNineTuning(this._seasonNineState, s9, true, IsVi);
            if (res.Success)
            {
                this._seasonNineRollbackSnapshot = res.RollbackSnapshot;
                this._seasonNineDirty = true;
                this.SyncSeasonNineFieldsFromState();
            }
        }

        this._sectionsWithLiveManualOverrides.Clear();
        this._confirmOverwriteManualOverrides = false;
        this._liveManualBaseline = this.BuildLiveManualDocumentCore();
        this.CommitRollbackSnapshotAfterApply(
            before,
            "Overwrite & Apply Selected Presets",
            "Ghi đè & Áp dụng Gói đã chọn",
            $"Confirmed overwrite and applied selected presets across {conflictSections.Count} section(s).",
            $"Đã xác nhận ghi đè và áp dụng gói đã chọn cho {conflictSections.Count} mục.");
        this.SetStatus(
            L($"Confirmed overwrite and applied selected presets across {conflictSections.Count} section(s). Click Save Changes to persist.",
              $"Đã xác nhận ghi đè và áp dụng gói đã chọn cho {conflictSections.Count} mục. Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private ConfigHelperPresetService.ConfigHelperPresetDocument BuildLiveManualDocument()
    {
        var current = this.BuildLiveManualDocumentCore();
        if (this._liveManualBaseline is null)
        {
            return current;
        }

        return current;
    }

    private ConfigHelperPresetService.ConfigHelperPresetDocument BuildLiveManualDocumentCore()
    {
        var doc = this.BuildCurrentPresetDocument();
        var clampedItem = Math.Clamp(
            this._rawItemDropDurationSeconds,
            ConfigHelperPresetService.MinDropDurationSeconds,
            ConfigHelperPresetService.MaxDropDurationSeconds);
        var clampedMoney = Math.Clamp(
            this._rawMoneyDropDurationSeconds,
            ConfigHelperPresetService.MinDropDurationSeconds,
            ConfigHelperPresetService.MaxDropDurationSeconds);
        var clampedOpt = (byte)Math.Clamp(
            this._rawMaxItemOptionLevel,
            ConfigHelperPresetService.MinMaxItemOptionLevel,
            ConfigHelperPresetService.MaxMaxItemOptionLevel);

        var drop = doc.Drop with
        {
            ItemDropDurationSeconds = this._itemDropDurationSeconds == clampedItem ? this._rawItemDropDurationSeconds : this._itemDropDurationSeconds,
            MoneyDropDurationSeconds = this._moneyDropDurationSeconds == clampedMoney ? this._rawMoneyDropDurationSeconds : this._moneyDropDurationSeconds,
            MaxItemOptionLevel = this._maxItemOptionLevel == clampedOpt ? this._rawMaxItemOptionLevel : this._maxItemOptionLevel,
            ExcellentDropLevelDelta = this._excellentDropLevelDelta == this._rawExcellentDropLevelDelta ? this._rawExcellentDropLevelDelta : this._excellentDropLevelDelta,
        };

        return doc with { Drop = drop };
    }

    private ConfigHelperPresetService.ConfigHelperPresetDocument BuildSelectedPresetDocument()
    {
        var skill = ConfigHelperPresetService.SkillPresets.FirstOrDefault(p => p.Id == this._selectedSkillPresetId)?.Options
                    ?? ConfigHelperPresetService.SkillPresets[0].Options;
        var drop = ConfigHelperPresetService.DropPresets.FirstOrDefault(p => p.Id == this._selectedDropPresetId)?.Options
                   ?? ConfigHelperPresetService.DropPresets[1].Options;
        var chaos = ConfigHelperPresetService.ChaosMixPresets.FirstOrDefault(p => p.Id == this._selectedChaosPresetId)?.Options
                    ?? ConfigHelperPresetService.ChaosMixPresets[1].Options;
        var monPreset = ConfigHelperPresetService.MonsterPresets.FirstOrDefault(p => p.Id == this._selectedMonsterPresetId)
                        ?? ConfigHelperPresetService.MonsterPresets[1];
        var monster = new ConfigHelperPresetService.MonsterTuningOptions(
            this._monsterMapScope,
            this._selectedMonsterMapNumber,
            monPreset.HealthMultiplier,
            monPreset.DamageMultiplier,
            monPreset.DefenseMultiplier);
        var schedPreset = ConfigHelperPresetService.ScheduleIntervalPresets.FirstOrDefault(p => p.Id == this._selectedSchedulePresetId)
                          ?? ConfigHelperPresetService.ScheduleIntervalPresets[3];
        var schedule = this.CurrentScheduleOptions() with { IntervalMinutes = schedPreset.IntervalMinutes };
        var pvp = ConfigHelperPresetService.PvpSiegePresets.FirstOrDefault(p => p.Id == this._selectedPvpSiegePresetId)?.Options
                  ?? ConfigHelperPresetService.PvpSiegePresets[0].Options;
        var eco = ConfigHelperPresetService.EconomyPresets.FirstOrDefault(p => p.Id == this._selectedEconomyPresetId)?.Options
                  ?? ConfigHelperPresetService.EconomyPresets[0].Options;
        var prog = ConfigHelperPresetService.ProgressionPresets.FirstOrDefault(p => p.Id == this._selectedProgressionPresetId)?.Options
                   ?? ConfigHelperPresetService.ProgressionPresets[0].Options;
        var shop = ConfigHelperPresetService.ShopVipPresets.FirstOrDefault(p => p.Id == this._selectedShopVipPresetId)?.Options
                   ?? ConfigHelperPresetService.ShopVipPresets[0].Options;
        var gps = ConfigHelperPresetService.GuildPartySocialPresets.FirstOrDefault(p => p.Id == this._selectedGuildPartySocialPresetId)?.Options
                  ?? ConfigHelperPresetService.GuildPartySocialPresets[0].Options;
        var sec = ConfigHelperPresetService.SecurityGuardPresets.FirstOrDefault(p => p.Id == this._selectedSecurityPresetId)?.Options
                  ?? ConfigHelperPresetService.SecurityGuardPresets[1].Options;
        var s9 = ConfigHelperPresetService.SeasonNinePresets.FirstOrDefault(p => p.Id == this._selectedSeasonNinePresetId)?.Options
                 ?? ConfigHelperPresetService.SeasonNinePresets[0].Options;

        return new ConfigHelperPresetService.ConfigHelperPresetDocument(
            SchemaVersion: ConfigHelperPresetService.PresetJsonSchemaVersion,
            Season: this.ActiveCatalogSeasonKey,
            Skill: skill,
            Drop: drop,
            ChaosMix: chaos,
            Monster: monster,
            Schedule: schedule,
            PvpSiege: pvp,
            Economy: eco,
            Progression: prog,
            ShopVip: shop,
            GuildPartySocial: gps,
            SecurityGuard: sec,
            SeasonNine: this.IsSeasonNine ? s9 : null);
    }

    private void ToggleRollbackHistory()
    {
        this._showRollbackHistory = !this._showRollbackHistory;
    }

    private void RestorePreviousHelperApply()
    {
        var entry = this.Journal.RestoreLatest();
        if (entry is null)
        {
            this.SetStatus(
                L("No previous helper apply snapshot is available to restore.",
                  "Chưa có bản sao lưu trước khi áp dụng nào để khôi phục."),
                isError: true);
            return;
        }

        this.RestoreJournalEntryCore(entry);
    }

    private void RestoreJournalEntry(string entryId)
    {
        var entry = this.Journal.RestoreEntry(entryId);
        if (entry is null)
        {
            this.SetStatus(
                L("Selected rollback snapshot was not found.",
                  "Không tìm thấy bản sao lưu đã chọn."),
                isError: true);
            return;
        }

        this.RestoreJournalEntryCore(entry);
    }

    private void RestoreJournalEntryCore(ConfigHelperRollbackJournal.JournalEntry entry)
    {
        var hasPayload = this._rollbackEntityPayloads.Remove(entry.Id, out var payload);
        this.ApplyDocumentSections(entry.PreviousDocument, applyRelativeEntityTuning: !hasPayload);
        if (hasPayload && payload is not null)
        {
            this.RestoreEntityPayload(payload);
        }

        this._sectionsWithLiveManualOverrides.Clear();
        this._confirmOverwriteManualOverrides = false;
        this._rawItemDropDurationSeconds = entry.PreviousDocument.Drop.ItemDropDurationSeconds;
        this._rawMoneyDropDurationSeconds = entry.PreviousDocument.Drop.MoneyDropDurationSeconds;
        this._rawMaxItemOptionLevel = entry.PreviousDocument.Drop.MaxItemOptionLevel;
        this._rawExcellentDropLevelDelta = entry.PreviousDocument.Drop.ExcellentDropLevelDelta;
        this._liveManualBaseline = this.BuildLiveManualDocumentCore();

        this.SetStatus(
            L($"Restored previous helper apply ({entry.PresetLabelEn}, {entry.ChangedFieldCount} changed fields). Click Save Changes to persist.",
              $"Đã khôi phục trạng thái trước khi áp dụng ({entry.PresetLabelVi}, {entry.ChangedFieldCount} thông số). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private RollbackSnapshotBefore CaptureRollbackSnapshotBeforeApply()
    {
        var doc = this._liveManualBaseline ?? this.BuildLiveManualDocumentCore();
        var skills = this._skills
            .Select(s => new SkillEntitySnapshot(
                s,
                ConfigHelperPresetService.FindConsumeRequirement(s, HNMO.GameLogic.Attributes.Stats.CurrentMana)?.MinimumValue,
                ConfigHelperPresetService.FindConsumeRequirement(s, HNMO.GameLogic.Attributes.Stats.CurrentAbility)?.MinimumValue,
                s.MagicEffectDef?.Duration?.ConstantValue?.Value))
            .ToList();

        var dropGroups = this._gameConfiguration?.DropItemGroups
            .Select(g => new DropGroupSnapshot(g, g.Chance))
            .ToList() ?? [];

        var chaosCraftings = new List<ChaosCraftingSnapshot>();
        if (this._gameConfiguration is not null)
        {
            foreach (var monster in this._gameConfiguration.Monsters)
            {
                foreach (var crafting in monster.ItemCraftings)
                {
                    if (crafting.SimpleCraftingSettings is { } settings)
                    {
                        chaosCraftings.Add(new ChaosCraftingSnapshot(settings, settings.SuccessPercent, settings.MaximumSuccessPercent, settings.Money));
                    }
                }
            }
        }

        var monsterStats = new List<MonsterStatSnapshot>();
        if (this._gameConfiguration is not null)
        {
            foreach (var monster in this._gameConfiguration.Monsters)
            {
                foreach (var attr in monster.Attributes)
                {
                    if (attr.AttributeDefinition is { } def &&
                        (def.Id == HNMO.GameLogic.Attributes.Stats.MaximumHealth.Id ||
                         def.Id == HNMO.GameLogic.Attributes.Stats.MinimumPhysBaseDmg.Id ||
                         def.Id == HNMO.GameLogic.Attributes.Stats.MaximumPhysBaseDmg.Id ||
                         def.Id == HNMO.GameLogic.Attributes.Stats.DefenseBase.Id))
                    {
                        monsterStats.Add(new MonsterStatSnapshot(attr, attr.Value));
                    }
                }
            }
        }

        var payload = new RollbackEntityPayload(
            skills,
            dropGroups,
            this._gameConfiguration?.ItemDropDuration ?? TimeSpan.FromSeconds(this._itemDropDurationSeconds),
            this._gameConfiguration?.MoneyDropDuration ?? TimeSpan.FromSeconds(this._moneyDropDurationSeconds),
            this._gameConfiguration?.MaximumItemOptionLevelDrop ?? this._maxItemOptionLevel,
            this._gameConfiguration?.ExcellentItemDropLevelDelta ?? this._excellentDropLevelDelta,
            chaosCraftings,
            monsterStats);

        return new RollbackSnapshotBefore(doc, payload);
    }

    private void CommitRollbackSnapshotAfterApply(
        RollbackSnapshotBefore before,
        string presetLabelEn,
        string presetLabelVi,
        string summaryEn,
        string summaryVi)
    {
        var after = this.BuildLiveManualDocumentCore();
        var changedCount = ConfigHelperPresetService.ComputePresetDiff(before.Document, after).Count;
        var entry = this.Journal.RecordApply(
            before.Document,
            presetLabelEn,
            presetLabelVi,
            summaryEn,
            summaryVi,
            changedCount);

        this._rollbackEntityPayloads[entry.Id] = before.Payload;
        if (this._rollbackEntityPayloads.Count > ConfigHelperRollbackJournal.DefaultMaxEntries)
        {
            var activeIds = this.Journal.Entries.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var staleId in this._rollbackEntityPayloads.Keys.Where(k => !activeIds.Contains(k)).ToList())
            {
                this._rollbackEntityPayloads.Remove(staleId);
            }
        }
    }

    private void RestoreEntityPayload(RollbackEntityPayload payload)
    {
        foreach (var sk in payload.Skills)
        {
            if (sk.ManaCost.HasValue &&
                ConfigHelperPresetService.FindConsumeRequirement(sk.Skill, HNMO.GameLogic.Attributes.Stats.CurrentMana) is { } manaReq)
            {
                manaReq.MinimumValue = sk.ManaCost.Value;
            }

            if (sk.AbilityCost.HasValue &&
                ConfigHelperPresetService.FindConsumeRequirement(sk.Skill, HNMO.GameLogic.Attributes.Stats.CurrentAbility) is { } agReq)
            {
                agReq.MinimumValue = sk.AbilityCost.Value;
            }

            if (sk.BuffDurationSeconds.HasValue &&
                sk.Skill.MagicEffectDef?.Duration?.ConstantValue is { } durVal)
            {
                durVal.Value = sk.BuffDurationSeconds.Value;
            }
        }

        foreach (var dg in payload.DropGroups)
        {
            dg.Group.Chance = dg.Chance;
        }

        if (this._gameConfiguration is not null)
        {
            this._gameConfiguration.ItemDropDuration = payload.ItemDropDuration;
            this._gameConfiguration.MoneyDropDuration = payload.MoneyDropDuration;
            this._gameConfiguration.MaximumItemOptionLevelDrop = payload.MaxItemOptionLevelDrop;
            this._gameConfiguration.ExcellentItemDropLevelDelta = payload.ExcellentDropLevelDelta;
        }

        foreach (var cc in payload.ChaosCraftings)
        {
            cc.Settings.SuccessPercent = cc.SuccessPercent;
            cc.Settings.MaximumSuccessPercent = cc.MaximumSuccessPercent;
            cc.Settings.Money = cc.Money;
        }

        foreach (var ms in payload.MonsterStats)
        {
            ms.Attribute.Value = ms.Value;
        }
    }

    private sealed record RollbackSnapshotBefore(
        ConfigHelperPresetService.ConfigHelperPresetDocument Document,
        RollbackEntityPayload Payload);

    private sealed record RollbackEntityPayload(
        IReadOnlyList<SkillEntitySnapshot> Skills,
        IReadOnlyList<DropGroupSnapshot> DropGroups,
        TimeSpan ItemDropDuration,
        TimeSpan MoneyDropDuration,
        byte MaxItemOptionLevelDrop,
        byte ExcellentDropLevelDelta,
        IReadOnlyList<ChaosCraftingSnapshot> ChaosCraftings,
        IReadOnlyList<MonsterStatSnapshot> MonsterStats);

    private sealed record SkillEntitySnapshot(Skill Skill, int? ManaCost, int? AbilityCost, float? BuffDurationSeconds);

    private sealed record DropGroupSnapshot(DropItemGroup Group, double Chance);

    private sealed record ChaosCraftingSnapshot(
        HNMO.DataModel.Configuration.ItemCrafting.SimpleCraftingSettings Settings,
        byte SuccessPercent,
        byte MaximumSuccessPercent,
        int Money);

    private sealed record MonsterStatSnapshot(MonsterAttribute Attribute, float Value);
}
