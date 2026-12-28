// <copyright file="OnboardingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.Interfaces;

/// <summary>Delivers starter kits and tracks interactive onboarding steps for new characters.</summary>
[Guid("a3d58e21-7c46-4b9f-8e13-5f20c6b47d98")]
[PlugIn]
[Display(Name = nameof(PlugInResources.OnboardingPlugIn_Name), Description = nameof(PlugInResources.OnboardingPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class OnboardingPlugIn :
    IFeaturePlugIn,
    IPlayerStateChangedPlugIn,
    INpcTalkStartedPlugIn,
    IAttackableGotKilledPlugIn,
    IItemConsumedPlugIn,
    ICharacterLevelUpPlugIn,
    IAttackableGotHitPlugIn,
    IPeriodicTaskPlugIn,
    ISupportCustomConfiguration<OnboardingConfiguration>,
    ISupportDefaultCustomConfiguration
{
    private const string SectionKey = "onboarding";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConditionalWeakTable<Player, StrongBox<int>> _lastTotalBaseStats = [];
    private readonly ConditionalWeakTable<GameContext, StrongBox<DateTime>> _nextTick = [];

    /// <inheritdoc />
    public OnboardingConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the persistent state store.</summary>
    internal IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new OnboardingConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState != PlayerState.CharacterSelection || currentState != PlayerState.EnteredWorld)
        {
            return;
        }

        if (player.Attributes is { } attributes)
        {
            this._lastTotalBaseStats.GetOrCreateValue(player).Value = GetBaseStatsSum(attributes);
        }

        await this.EnsureStarterKitAsync(player).ConfigureAwait(false);
        this.EvaluateReachLevelAndParty(player);
        await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask NpcTalkStartedAsync(Player player, NonPlayerCharacter npc)
    {
        if (npc.Definition is not { } def)
        {
            return;
        }

        var changed = this.AdvanceSteps(
            player,
            step => string.Equals(step.Kind, "TalkToNpc", StringComparison.OrdinalIgnoreCase)
                && ((step.NpcNumber == 0 && def.NpcWindow == NpcWindow.Merchant)
                    || (step.NpcNumber > 0 && def.Number == step.NpcNumber)),
            1);

        if (changed)
        {
            await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        if (killed is not Monster monster || killer is not Player player)
        {
            return;
        }

        var changed = this.AdvanceSteps(
            player,
            step => string.Equals(step.Kind, "KillMonsters", StringComparison.OrdinalIgnoreCase)
                && (step.MonsterNumber == 0 || step.MonsterNumber == monster.Definition.Number)
                && (step.MapNumber < 0 || step.MapNumber == player.CurrentMap?.Definition.Number),
            1);

        if (changed)
        {
            await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void ItemConsumed(Player player, Item item, Item? targetItem)
    {
        if (item.Definition is not { } def)
        {
            return;
        }

        var changed = this.AdvanceSteps(
            player,
            step => string.Equals(step.Kind, "UseItem", StringComparison.OrdinalIgnoreCase)
                && (step.ItemGroup < 0 || step.ItemGroup == def.Group)
                && (step.ItemNumber < 0 || step.ItemNumber == def.Number),
            1);

        if (changed)
        {
            _ = this.SendStateAsync(player, requested: false);
        }
    }

    /// <inheritdoc />
    public async ValueTask CharacterLeveledUpAsync(Player player)
    {
        if (this.EvaluateReachLevelAndParty(player))
        {
            await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask AttackableGotHitAsync(IAttackable attackable, ICombatant attacker, HitInfo hitInfo)
    {
        if (attackable is not Monster || attacker is not Player player)
        {
            return;
        }

        if (player.SelectedCharacter is not { LearnedSkills.Count: > 0 })
        {
            return;
        }

        var changed = this.AdvanceSteps(
            player,
            step => string.Equals(step.Kind, "UseSkill", StringComparison.OrdinalIgnoreCase),
            1);

        if (changed)
        {
            await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var settings = this.Configuration ??= new();
        if (!settings.GuideEnabled)
        {
            return;
        }

        var now = gameContext.Clock.UtcNow;
        var next = this._nextTick.GetValue(gameContext, _ => new(now));
        if (now < next.Value)
        {
            return;
        }

        next.Value = now.AddSeconds(2);
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.SelectedCharacter is null || player.PlayerState.CurrentState != PlayerState.EnteredWorld || player is Offline.OfflinePlayer)
            {
                continue;
            }

            var updated = false;
            if (player.Attributes is { } attrs)
            {
                var box = this._lastTotalBaseStats.GetOrCreateValue(player);
                var currentStats = GetBaseStatsSum(attrs);
                if (box.Value > 0 && currentStats > box.Value)
                {
                    var delta = currentStats - box.Value;
                    updated |= this.AdvanceSteps(player, s => string.Equals(s.Kind, "AddStatPoints", StringComparison.OrdinalIgnoreCase), delta);
                }

                box.Value = currentStats;
            }

            updated |= this.EvaluateReachLevelAndParty(player);
            if (player.CurrentMap?.Definition is { Number: var mapNumber })
            {
                var pos = player.Position;
                updated |= this.AdvanceSteps(
                    player,
                    s => string.Equals(s.Kind, "EnterMap", StringComparison.OrdinalIgnoreCase)
                        && (s.MapNumber < 0 || s.MapNumber == mapNumber),
                    1);
                updated |= this.AdvanceSteps(
                    player,
                    s => string.Equals(s.Kind, "WalkTo", StringComparison.OrdinalIgnoreCase)
                        && (s.MapNumber < 0 || s.MapNumber == mapNumber)
                        && Math.Abs(pos.X - s.X) <= s.Radius
                        && Math.Abs(pos.Y - s.Y) <= s.Radius,
                    1);
            }

            if (updated)
            {
                await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
    }

    /// <summary>Records an explicit client UI event such as opening Missions or Cash Shop.</summary>
    /// <param name="player">The player.</param>
    /// <param name="eventKind">Event kind name (<c>OpenMissions</c>, <c>OpenCashShop</c>, <c>UseSkill</c>).</param>
    /// <returns>The task.</returns>
    public async ValueTask RecordClientEventAsync(Player player, string eventKind)
    {
        if (string.IsNullOrWhiteSpace(eventKind))
        {
            return;
        }

        if (this.AdvanceSteps(player, s => string.Equals(s.Kind, eventKind.Trim(), StringComparison.OrdinalIgnoreCase), 1))
        {
            await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
        }
    }

    /// <summary>Claims the reward for a completed onboarding step.</summary>
    /// <param name="player">The player.</param>
    /// <param name="stepId">The step id.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> ClaimStepRewardAsync(Player player, string stepId)
    {
        var settings = this.Configuration ??= new();
        if (!settings.GuideEnabled)
        {
            var off = player.GetText("Onboarding guide is disabled.", "Hướng dẫn tân thủ đang tắt.");
            await this.SendStateAsync(player, requested: true, success: false, off).ConfigureAwait(false);
            return (false, off);
        }

        if (player.SelectedCharacter is null || player.Account is null)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        var step = settings.Steps.FirstOrDefault(s => s.Enabled && string.Equals(s.Id, stepId, StringComparison.OrdinalIgnoreCase));
        if (step is null)
        {
            var unknown = player.GetText($"Unknown onboarding step '{stepId}'.", $"Không tìm thấy bước hướng dẫn '{stepId}'.");
            await this.SendStateAsync(player, requested: true, success: false, unknown).ConfigureAwait(false);
            return (false, unknown);
        }

        await this._gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await player.RunPersistenceExclusiveAsync(async () =>
            {
                var scopeKey = GetGiftScopeKey(player, settings);
                var state = this.StateStore.Read<OnboardingState>(settings.FileName, SectionKey) ?? new();
                var record = GetOrCreateProgressView(state, scopeKey);

                record.StepProgress.TryGetValue(step.Id, out var progress);
                if (progress < step.Target)
                {
                    var incomplete = player.GetText("This step is not completed yet.", "Bước này chưa hoàn thành.");
                    await this.SendStateAsync(player, requested: true, success: false, incomplete).ConfigureAwait(false);
                    return (false, incomplete);
                }

                if (record.ClaimedSteps.Contains(step.Id, StringComparer.OrdinalIgnoreCase))
                {
                    var claimed = player.GetText("You already claimed this step reward.", "Bạn đã nhận thưởng bước này rồi.");
                    await this.SendStateAsync(player, requested: true, success: false, claimed).ConfigureAwait(false);
                    return (false, claimed);
                }

                if (!await HnmoRewardHelper.TryGrantRewardsAsync(
                        player,
                        step.Reward.Zen,
                        step.Reward.Coins,
                        step.Reward.CoinType,
                        step.Reward.Items,
                        coinReference: $"onboarding:step:{scopeKey}:{step.Id}",
                        coinReason: $"Onboarding step {step.Id}").ConfigureAwait(false))
                {
                    var full = player.GetText("Free space in your inventory before claiming.", "Hãy dọn trống hành trang trước khi nhận.");
                    await this.SendStateAsync(player, requested: true, success: false, full).ConfigureAwait(false);
                    return (false, full);
                }

                this.StateStore.Update<OnboardingState>(settings.FileName, SectionKey, current =>
                {
                    var next = current ?? new();
                    var entry = GetOrCreateEntry(next, scopeKey);
                    if (!entry.ClaimedSteps.Contains(step.Id, StringComparer.OrdinalIgnoreCase))
                    {
                        entry.ClaimedSteps.Add(step.Id);
                    }

                    return next;
                });

                var ok = player.GetText($"Claimed reward for '{step.TitleEn}'.", $"Đã nhận thưởng cho '{step.TitleVi}'.");
                await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
                return (true, ok);
            }).ConfigureAwait(false);
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <summary>Claims the final onboarding graduation reward after all non-optional enabled steps complete.</summary>
    /// <param name="player">The player.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> ClaimFinalRewardAsync(Player player)
    {
        var settings = this.Configuration ??= new();
        if (!settings.GuideEnabled)
        {
            var off = player.GetText("Onboarding guide is disabled.", "Hướng dẫn tân thủ đang tắt.");
            await this.SendStateAsync(player, requested: true, success: false, off).ConfigureAwait(false);
            return (false, off);
        }

        if (player.SelectedCharacter is null || player.Account is null)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        await this._gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await player.RunPersistenceExclusiveAsync(async () =>
            {
                var scopeKey = GetGiftScopeKey(player, settings);
                var state = this.StateStore.Read<OnboardingState>(settings.FileName, SectionKey) ?? new();
                var entry = GetOrCreateProgressView(state, scopeKey);

                if (entry.FinalRewardClaimed)
                {
                    var claimed = player.GetText("Final onboarding reward already claimed.", "Phần thưởng hoàn tất tân thủ đã được nhận rồi.");
                    await this.SendStateAsync(player, requested: true, success: false, claimed).ConfigureAwait(false);
                    return (false, claimed);
                }

                var requiredSteps = settings.Steps.Where(s => s.Enabled && !s.Optional);
                if (requiredSteps.Any(s => !entry.StepProgress.TryGetValue(s.Id, out var p) || p < s.Target))
                {
                    var missing = player.GetText("Complete all required onboarding steps first.", "Hãy hoàn thành tất cả các bước bắt buộc trước.");
                    await this.SendStateAsync(player, requested: true, success: false, missing).ConfigureAwait(false);
                    return (false, missing);
                }

                var finalReward = settings.FinalReward;
                if (!await HnmoRewardHelper.TryGrantRewardsAsync(
                        player,
                        finalReward.Zen,
                        finalReward.Coins,
                        finalReward.CoinType,
                        finalReward.Items,
                        coinReference: $"onboarding:final:{scopeKey}",
                        coinReason: "Onboarding final reward").ConfigureAwait(false))
                {
                    var full = player.GetText("Free space in your inventory before claiming.", "Hãy dọn trống hành trang trước khi nhận.");
                    await this.SendStateAsync(player, requested: true, success: false, full).ConfigureAwait(false);
                    return (false, full);
                }

                this.StateStore.Update<OnboardingState>(settings.FileName, SectionKey, current =>
                {
                    var next = current ?? new();
                    GetOrCreateEntry(next, scopeKey).FinalRewardClaimed = true;
                    return next;
                });

                var ok = player.GetText("Claimed final onboarding reward!", "Đã nhận phần thưởng hoàn tất tân thủ!");
                await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
                return (true, ok);
            }).ConfigureAwait(false);
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <summary>Sends onboarding guide steps and starter status to <see cref="IHnmoOnboardingViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether explicitly requested.</param>
    /// <param name="success">Outcome flag.</param>
    /// <param name="message">Optional status message.</param>
    /// <returns>The task.</returns>
    public ValueTask SendStateAsync(Player player, bool requested = true, bool success = true, string? message = null)
    {
        var settings = this.Configuration ??= new();
        var scopeKey = GetGiftScopeKey(player, settings);
        var state = this.StateStore.Read<OnboardingState>(settings.FileName, SectionKey) ?? new();
        var progress = GetOrCreateProgressView(state, scopeKey);

        var enabledSteps = settings.Steps.Where(s => s.Enabled).ToList();
        var steps = enabledSteps.Select(s =>
        {
            progress.StepProgress.TryGetValue(s.Id, out var current);
            return new
            {
                id = s.Id,
                kind = s.Kind,
                titleEn = s.TitleEn,
                titleVi = s.TitleVi,
                hintEn = s.HintEn,
                hintVi = s.HintVi,
                target = s.Target,
                optional = s.Optional,
                done = current >= s.Target,
                skipped = false,
                reward = new
                {
                    zen = s.Reward.Zen,
                    coins = s.Reward.Coins,
                    coinType = HnmoRewardHelper.ToCoinTypeName(s.Reward.CoinType),
                    items = s.Reward.Items.Select(i => new { group = i.Group, number = i.Number, level = i.Level, count = i.Count }),
                },
            };
        }).ToList();

        var doneCount = steps.Count(s => s.done);
        var currentStep = enabledSteps.FirstOrDefault(s => !progress.StepProgress.TryGetValue(s.Id, out var p) || p < s.Target);
        var currentValue = currentStep is not null && progress.StepProgress.TryGetValue(currentStep.Id, out var cv) ? cv : 0;

        var status = !settings.GuideEnabled
            ? "off"
            : (progress.FinalRewardClaimed ? "done" : "active");

        var json = JsonSerializer.Serialize(new
        {
            v = 1,
            status,
            steps,
            current = currentStep is null ? null : new
            {
                id = currentStep.Id,
                value = Math.Min(currentValue, currentStep.Target),
                target = currentStep.Target,
            },
            done = doneCount,
            total = steps.Count,
            final = new
            {
                zen = settings.FinalReward.Zen,
                coins = settings.FinalReward.Coins,
                coinType = HnmoRewardHelper.ToCoinTypeName(settings.FinalReward.CoinType),
                items = settings.FinalReward.Items.Select(i => new { group = i.Group, number = i.Number, level = i.Level, count = i.Count }),
            },
            owed = Array.Empty<object>(),
            @event = string.IsNullOrEmpty(message) ? null : new
            {
                type = "step",
                result = success ? "ok" : "error",
                count = 1,
            },
        });

        return player.InvokeViewPlugInAsync<IHnmoOnboardingViewPlugIn>(x => x.ShowOnboardingAsync(json, requested));
    }

    internal static OnboardingPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<OnboardingPlugIn>();

    private static int GetBaseStatsSum(ItemAwareAttributeSystem attrs)
        => (int)(attrs[Stats.BaseStrength] + attrs[Stats.BaseAgility] + attrs[Stats.BaseVitality] + attrs[Stats.BaseEnergy] + attrs[Stats.BaseLeadership]);

    private static string GetGiftScopeKey(Player player, OnboardingConfiguration settings)
        => settings.GiftsPerAccount
            ? $"acc:{player.Account?.LoginName ?? player.Name}"
            : $"char:{player.SelectedCharacter?.Name ?? player.Name}";

    private static OnboardingProgress GetOrCreateEntry(OnboardingState state, string scopeKey)
    {
        if (!state.ProgressByScope.TryGetValue(scopeKey, out var entry))
        {
            entry = new();
            state.ProgressByScope[scopeKey] = entry;
        }

        return entry;
    }

    private static OnboardingProgress GetOrCreateProgressView(OnboardingState state, string scopeKey)
        => state.ProgressByScope.TryGetValue(scopeKey, out var entry) ? entry : new();

    private async ValueTask EnsureStarterKitAsync(Player player)
    {
        var settings = this.Configuration ??= new();
        var starter = settings.StarterKit;
        if (!starter.Enabled || player.SelectedCharacter is not { } character || player.Account is not { } account)
        {
            return;
        }

        var level = (int)(player.Attributes?[Stats.Level] ?? 1);
        if (settings.NewCharacterMaxLevel > 0 && level > settings.NewCharacterMaxLevel)
        {
            return;
        }

        await this._gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await player.RunPersistenceExclusiveAsync(async () =>
            {
                var itemScopeKey = starter.PerAccount ? $"acc:{account.LoginName}" : $"char:{character.Name}";
                var moneyScopeKey = starter.MoneyPerAccount ? $"acc:{account.LoginName}" : $"char:{character.Name}";

                var state = this.StateStore.Read<OnboardingState>(settings.FileName, SectionKey) ?? new();
                var needItems = starter.ItemsEnabled && !state.StarterItemsClaimed.Contains(itemScopeKey);
                var needMoney = (starter.ZenEnabled || starter.CoinsEnabled || starter.PointsEnabled) && !state.StarterMoneyClaimed.Contains(moneyScopeKey);
                if (!needItems && !needMoney)
                {
                    return;
                }

                var classNumber = character.CharacterClass?.Number ?? -1;
                var matching = needItems ? starter.Items.Where(i => i.ClassNumber < 0 || i.ClassNumber == classNumber).ToList() : [];
                var starterZen = needMoney && starter.ZenEnabled && starter.Zen > 0 ? starter.Zen : 0;
                var starterCoins = needMoney && starter.CoinsEnabled && starter.Coins > 0 ? starter.Coins : 0;
                var starterPoints = needMoney && starter.PointsEnabled && starter.LevelUpPoints > 0 ? starter.LevelUpPoints : 0;
                var coinRef = $"onboarding:kit:{moneyScopeKey}";

                if (player.SavesDisabled)
                {
                    return;
                }

                // Validate starter item space, Zen capacity, and coin eligibility BEFORE granting LevelUpPoints, Zen, or Coins.
                if (!await HnmoRewardHelper.CanGrantRewardsAsync(player, starterZen, starterCoins, starter.CoinType, matching, coinRef).ConfigureAwait(false))
                {
                    return;
                }

                var prevPoints = character.LevelUpPoints;
                if (starterPoints > 0)
                {
                    character.LevelUpPoints = (int)Math.Min((long)character.LevelUpPoints + starterPoints, int.MaxValue);
                }

                bool granted;
                if (starterZen == 0 && starterCoins == 0 && matching.Count == 0)
                {
                    var saved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
                    granted = saved is true;
                }
                else
                {
                    granted = await HnmoRewardHelper.TryGrantRewardsAsync(
                        player,
                        starterZen,
                        starterCoins,
                        starter.CoinType,
                        matching,
                        coinReference: coinRef,
                        coinReason: "Starter kit reward").ConfigureAwait(false);
                }

                if (!granted)
                {
                    if (!player.SavesDisabled)
                    {
                        character.LevelUpPoints = prevPoints;
                    }

                    return;
                }

                if (starterPoints > 0)
                {
                    await player.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()).ConfigureAwait(false);
                }

                this.StateStore.Update<OnboardingState>(settings.FileName, SectionKey, current =>
                {
                    var next = current ?? new();
                    if (needMoney)
                    {
                        next.StarterMoneyClaimed.Add(moneyScopeKey);
                    }

                    if (needItems)
                    {
                        next.StarterItemsClaimed.Add(itemScopeKey);
                    }

                    return next;
                });

                if (starter.ExperienceBuff.Enabled && starter.ExperienceBuff.Minutes > 0 && player.MagicEffectList is { } effects)
                {
                    var itemDef = player.GameContext.Configuration.Items.FirstOrDefault(i =>
                        i.Group == starter.ExperienceBuff.ItemGroup && i.Number == starter.ExperienceBuff.ItemNumber);
                    if (itemDef?.ConsumeEffect is { } buffDef && player.CreateOwnEffect(buffDef, TimeSpan.FromMinutes(starter.ExperienceBuff.Minutes)) is { } effect)
                    {
                        await effects.AddEffectAsync(effect).ConfigureAwait(false);
                    }
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            this._gate.Release();
        }
    }

    private bool EvaluateReachLevelAndParty(Player player)
    {
        var level = (int)(player.Attributes?[Stats.Level] ?? 1);
        var updated = this.AdvanceSteps(
            player,
            s => string.Equals(s.Kind, "ReachLevel", StringComparison.OrdinalIgnoreCase) && level >= s.Target,
            absoluteValue: level);

        if (player.Party is not null)
        {
            updated |= this.AdvanceSteps(player, s => string.Equals(s.Kind, "JoinParty", StringComparison.OrdinalIgnoreCase), 1);
        }

        return updated;
    }

    private bool AdvanceSteps(Player player, Func<OnboardingStepConfig, bool> predicate, int increment = 0, int? absoluteValue = null)
    {
        var settings = this.Configuration ??= new();
        if (!settings.GuideEnabled || player.SelectedCharacter is null)
        {
            return false;
        }

        var matching = settings.Steps.Where(s => s.Enabled && predicate(s)).ToList();
        if (matching.Count == 0)
        {
            return false;
        }

        var scopeKey = GetGiftScopeKey(player, settings);
        var anyChanged = false;
        this.StateStore.Update<OnboardingState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            var progress = GetOrCreateEntry(next, scopeKey);
            foreach (var step in matching)
            {
                progress.StepProgress.TryGetValue(step.Id, out var prev);
                if (prev >= step.Target)
                {
                    continue;
                }

                var updated = absoluteValue.HasValue
                    ? Math.Min(step.Target, Math.Max(prev, absoluteValue.Value))
                    : Math.Min(step.Target, prev + increment);
                if (updated > prev)
                {
                    progress.StepProgress[step.Id] = updated;
                    anyChanged = true;
                }
            }

            return next;
        });

        return anyChanged;
    }

    private sealed class OnboardingState
    {
        public Dictionary<string, OnboardingProgress> ProgressByScope { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> StarterItemsClaimed { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> StarterMoneyClaimed { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class OnboardingProgress
    {
        public Dictionary<string, int> StepProgress { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> ClaimedSteps { get; set; } = [];

        public bool FinalRewardClaimed { get; set; }
    }
}
