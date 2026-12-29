// <copyright file="MuunService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Muun;

using System.Runtime.CompilerServices;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;

/// <summary>Implements Season 9 Muun companion gameplay, continuous stat bonuses, attack skill refresh, and persistent state.</summary>
public sealed class MuunService
{
    private readonly Func<IHnmoStateStore> _stateStoreProvider;
    private readonly Func<string?> _stateFileNameProvider;
    private readonly Func<SeasonNineSystemsConfiguration> _configProvider;
    private readonly Func<Player, bool> _isRealmActive;
    private readonly ConditionalWeakTable<Player, AppliedMuunState> _appliedStates = [];

    /// <summary>Initializes a new instance of the <see cref="MuunService"/> class.</summary>
    /// <param name="stateStoreProvider">Supplies the backing state store.</param>
    /// <param name="stateFileNameProvider">Supplies the backing state file name (or <c>null</c>/empty for in-memory).</param>
    /// <param name="configProvider">Supplies the current <see cref="SeasonNineSystemsConfiguration"/>.</param>
    /// <param name="isRealmActive">Determines whether Season 9 systems are active for a player.</param>
    public MuunService(
        Func<IHnmoStateStore> stateStoreProvider,
        Func<string?> stateFileNameProvider,
        Func<SeasonNineSystemsConfiguration> configProvider,
        Func<Player, bool> isRealmActive)
    {
        ArgumentNullException.ThrowIfNull(stateStoreProvider);
        ArgumentNullException.ThrowIfNull(stateFileNameProvider);
        ArgumentNullException.ThrowIfNull(configProvider);
        ArgumentNullException.ThrowIfNull(isRealmActive);

        this._stateStoreProvider = stateStoreProvider;
        this._stateFileNameProvider = stateFileNameProvider;
        this._configProvider = configProvider;
        this._isRealmActive = isRealmActive;
    }

    /// <summary>Returns whether <paramref name="item"/> is recognized as a Muun companion item.</summary>
    /// <param name="item">The item to inspect.</param>
    /// <param name="settings">Optional configuration supplying custom <c>MuunPets</c> entries.</param>
    /// <returns><c>true</c> if the item is a Muun companion.</returns>
    public static bool IsMuunItem(Item? item, SeasonNineSystemsConfiguration? settings = null)
        => item?.Definition is { } def && IsMuunDefinition(def, settings);

    /// <summary>Returns whether <paramref name="definition"/> is recognized as a Muun companion definition.</summary>
    /// <param name="definition">The item definition.</param>
    /// <param name="settings">Optional configuration supplying custom <c>MuunPets</c> entries.</param>
    /// <returns><c>true</c> if the definition is a Muun companion.</returns>
    public static bool IsMuunDefinition(ItemDefinition definition, SeasonNineSystemsConfiguration? settings = null)
    {
        if (definition.Group == MuunConstants.EvolutionStoneGroup && definition.Number == MuunConstants.EvolutionStoneNumber)
        {
            return false;
        }

        if (definition.Group == MuunConstants.DefaultMuunItemGroup)
        {
            return true;
        }

        return IsConfiguredMuunPet(settings?.MuunPets, definition.Group, definition.Number);
    }

    /// <summary>Determines whether <paramref name="slot"/> is within the bag range allowed for Muun items.</summary>
    /// <param name="slot">The inventory slot.</param>
    /// <returns><c>true</c> if within <c>12..203</c>.</returns>
    public static bool IsBagSlot(byte slot)
        => slot is >= MuunConstants.BagFirstSlot and <= MuunConstants.BagLastSlot;

    /// <summary>Computes the energy cost required to level up a Muun from <paramref name="currentLevel"/>.</summary>
    /// <param name="settings">The Season 9 configuration.</param>
    /// <param name="currentLevel">The current level (<c>0..MaxLevel-1</c>).</param>
    /// <returns>A positive energy cost.</returns>
    public static int GetLevelUpEnergyCost(SeasonNineSystemsConfiguration settings, int currentLevel)
    {
        if (settings.MuunLevelUpEnergyCosts is { Count: > 0 } tiers)
        {
            var idx = Math.Clamp(currentLevel, 0, tiers.Count - 1);
            if (tiers[idx] > 0)
            {
                return tiers[idx];
            }
        }

        return Math.Max(1, settings.MuunLevelUpEnergyCost);
    }

    /// <summary>Returns whether Muun gameplay is enabled and active for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if active and <see cref="SeasonNineSystemsConfiguration.MuunEnabled"/> is <c>true</c>.</returns>
    public bool IsEnabledFor(Player player)
        => this._isRealmActive(player) && this._configProvider().MuunEnabled;

    /// <summary>Reads a defensive snapshot of the persisted Muun state for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns>A copy of the character's Muun state.</returns>
    public MuunCharacterState GetCharacterState(Player player)
    {
        var key = GetCharacterKey(player);
        var doc = this._stateStoreProvider().Read<MuunStoreDocument>(this._stateFileNameProvider(), MuunConstants.SectionKey);
        if (doc is null || !doc.Characters.TryGetValue(key, out var stored))
        {
            return new MuunCharacterState();
        }

        return CloneState(stored);
    }

    /// <summary>Returns the currently active continuous stat bonus snapshot for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The bonus snapshot (or <see cref="MuunBonusSnapshot.None"/> when inactive).</returns>
    public MuunBonusSnapshot GetActiveBonusSnapshot(Player player)
    {
        if (!this.IsEnabledFor(player) || player.SelectedCharacter is null || player.Inventory is null)
        {
            return MuunBonusSnapshot.None;
        }

        var settings = this._configProvider();
        var state = this.GetCharacterState(player);
        var activeEntries = this.GetValidEquippedEntries(player, state, settings);
        return ComputeBonuses(state, activeEntries, settings);
    }

    /// <summary>Returns the attack skill number granted by the primary active Muun, or <c>null</c> if none.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The skill number, or <c>null</c>.</returns>
    public short? GetActiveAttackSkillNumber(Player player)
        => this.GetActiveBonusSnapshot(player).PrimaryAttackSkillNumber;

    /// <summary>Sends the current Muun state payload to <see cref="IHnmoMuunViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether explicitly requested by the client.</param>
    /// <param name="message">Optional status message.</param>
    /// <param name="ok">Whether the preceding action succeeded.</param>
    /// <returns>The task.</returns>
    public ValueTask SendStateAsync(Player player, bool requested = true, string? message = null, bool ok = true)
    {
        var json = this.BuildStatePayload(player, ok, message ?? string.Empty);
        return player.InvokeViewPlugInAsync<IHnmoMuunViewPlugIn>(x => x.ShowMuunAsync(json, requested));
    }

    /// <summary>Builds the serialized <c>F5:2C</c> state payload for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="ok">Whether the operation succeeded.</param>
    /// <param name="message">Optional message.</param>
    /// <returns>Serialized JSON string with guaranteed non-null arrays.</returns>
    public string BuildStatePayload(Player player, bool ok = true, string? message = null)
    {
        var settings = this._configProvider();
        if (!this.IsEnabledFor(player))
        {
            return SeasonNineSystemsPlugIn.CreateDisabledMuunPayload(message);
        }

        var state = this.GetCharacterState(player);
        var inventory = player.Inventory;
        var utcNow = player.GameContext.Clock.UtcNow;
        var validEquipped = this.GetValidEquippedEntries(player, state, settings);
        var activeEquippedSerials = validEquipped.Select(x => x.ItemSerial).ToHashSet();

        var equippedList = validEquipped
            .OrderBy(x => x.Slot)
            .Select(x => new
            {
                slot = x.Slot,
                inventorySlot = x.InventorySlot,
                serial = x.ItemSerial,
                group = x.Group,
                number = x.Number,
                level = x.Level,
                evolutionStage = x.EvolutionStage,
                energy = state.Energy,
                evoPoints = state.EvoPoints,
                name = x.Name,
                attackSkillNumber = x.AttackSkillNumber,
                expiresAtUtc = x.ExpiresAtUtc,
            })
            .ToArray();

        var inventoryList = inventory is null
            ? []
            : inventory.Items
                .Where(item => IsBagSlot(item.ItemSlot) && IsMuunItem(item, settings))
                .OrderBy(item => item.ItemSlot)
                .Select(item =>
                {
                    var serial = item.Serial ?? Guid.Empty;
                    var progress = serial != Guid.Empty && state.ItemProgress.TryGetValue(serial.ToString("N"), out var p)
                        ? p
                        : null;
                    var expired = settings.MuunEnforceDatePeriod && ItemExpiration.IsExpired(item, utcNow);
                    return new
                    {
                        slot = item.ItemSlot,
                        serial,
                        group = item.Definition!.Group,
                        number = item.Definition.Number,
                        level = progress?.Level ?? item.Level,
                        evolutionStage = progress?.EvolutionStage ?? 0,
                        evoPoints = progress?.EvoPoints ?? 0,
                        equipped = serial != Guid.Empty && activeEquippedSerials.Contains(serial),
                        expired,
                        name = item.Definition.Name.Value ?? string.Empty,
                        attackSkillNumber = item.Definition.Skill?.Number,
                        expiresAtUtc = item.ExpiresAtUtc,
                    };
                })
                .ToArray();

        var bagStoneCount = inventory is null ? 0 : CountEvolutionStones(inventory);
        var totalStones = SaturatingAdd(state.EvolutionStones, bagStoneCount);
        var bonuses = ComputeBonuses(state, validEquipped, settings);

        return JsonSerializer.Serialize(new
        {
            enabled = true,
            ok,
            equipped = equippedList,
            inventory = inventoryList,
            items = inventoryList,
            pets = equippedList,
            energy = Math.Clamp(state.Energy, 0, MuunConstants.MaxEnergy),
            maxEnergy = MuunConstants.MaxEnergy,
            evoPoints = Math.Max(0, state.EvoPoints),
            evolutionStones = totalStones,
            bonusActive = bonuses.IsActive,
            attackSkillNumber = bonuses.PrimaryAttackSkillNumber,
            evoPointMultiplier = settings.MuunEvoPointMultiplier,
            strictConditions = settings.MuunStrictConditions,
            enforceDatePeriod = settings.MuunEnforceDatePeriod,
            levelUpEnergyCost = GetLevelUpEnergyCost(settings, 0),
            exchangeEnabled = settings.MuunExchangeEnabled,
            exchangeNpcNumber = settings.MuunExchangeNpcNumber,
            exchangeEvolutionStones = Math.Max(1, settings.MuunExchangeEvolutionStones),
            message = message ?? string.Empty,
        });
    }

    /// <summary>Equips a Muun item from bag <paramref name="slot"/> into an active Muun slot.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The bag slot (<c>12..203</c>).</param>
    /// <returns>The command result.</returns>
    public async ValueTask<MuunCommandResult> EquipAsync(Player player, byte slot)
    {
        if (!this.TryValidateCommon(player, requireNotBusy: true, out var settings, out var refused))
        {
            return await this.SendResultAsync(player, refused!).ConfigureAwait(false);
        }

        if (!IsBagSlot(slot))
        {
            return await this.SendResultAsync(player, false, player.GetText("Invalid Muun bag slot.", "Ô túi đồ Muun không hợp lệ.")).ConfigureAwait(false);
        }

        var item = player.Inventory!.GetItem(slot);
        if (!IsMuunItem(item, settings) || item is null)
        {
            return await this.SendResultAsync(player, false, player.GetText("No Muun item found in that slot.", "Không tìm thấy Muun ở ô này.")).ConfigureAwait(false);
        }

        if (settings.MuunEnforceDatePeriod && ItemExpiration.IsExpired(item, player.GameContext.Clock.UtcNow))
        {
            return await this.SendResultAsync(player, false, player.GetText("This Muun has expired.", "Muun này đã hết hạn.")).ConfigureAwait(false);
        }

        var serial = item.EnsureSerial();
        var serialKey = serial.ToString("N");
        string? error = null;

        this.UpdateCharacterState(player, state =>
        {
            this.PruneMissingOrExpiredLocked(player, state, settings);

            if (state.Equipped.Any(x => x.ItemSerial == serial))
            {
                error = player.GetText("This Muun is already equipped.", "Muun này đang được trang bị.");
                return state;
            }

            if (settings.MuunStrictConditions && state.Equipped.Any(x => x.Group == item.Definition!.Group && x.Number == item.Definition.Number))
            {
                error = player.GetText("An identical Muun is already equipped.", "Đã trang bị một Muun cùng loại.");
                return state;
            }

            var freeSlot = Enumerable.Range(0, MuunConstants.MaxEquippedCount)
                .FirstOrDefault(s => state.Equipped.All(x => x.Slot != s), -1);
            if (freeSlot < 0)
            {
                error = player.GetText("All Muun slots are full.", "Tất cả ô Muun đã đầy.");
                return state;
            }

            var progress = state.ItemProgress.GetValueOrDefault(serialKey);
            var level = Math.Clamp(progress?.Level ?? item.Level, 0, MuunConstants.MaxLevel);
            var evoStage = Math.Clamp(progress?.EvolutionStage ?? 0, 0, MuunConstants.MaxEvolutionStage);
            state.ItemProgress[serialKey] = new MuunItemProgress
            {
                Level = level,
                EvolutionStage = evoStage,
                EvoPoints = progress?.EvoPoints ?? 0,
            };

            state.Equipped.Add(new MuunEquippedEntry
            {
                Slot = freeSlot,
                InventorySlot = slot,
                ItemSerial = serial,
                Group = item.Definition!.Group,
                Number = item.Definition.Number,
                Level = level,
                EvolutionStage = evoStage,
                Name = item.Definition.Name.Value ?? string.Empty,
                AttackSkillNumber = item.Definition.Skill?.Number,
                ExpiresAtUtc = item.ExpiresAtUtc,
            });
            return state;
        });

        if (error is not null)
        {
            return await this.SendResultAsync(player, false, error).ConfigureAwait(false);
        }

        await this.RefreshPlayerEffectsAsync(player, notifyClient: true).ConfigureAwait(false);
        var okMsg = player.GetText("Muun equipped.", "Đã trang bị Muun.");
        return await this.SendResultAsync(player, true, okMsg).ConfigureAwait(false);
    }

    /// <summary>Unequips a Muun by active Muun slot (<c>0..1</c>) or bag slot (<c>12..203</c>).</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The Muun slot index or bag inventory slot.</param>
    /// <returns>The command result.</returns>
    public async ValueTask<MuunCommandResult> UnequipAsync(Player player, byte slot)
    {
        if (!this.TryValidateCommon(player, requireNotBusy: false, out var settings, out var refused))
        {
            return await this.SendResultAsync(player, refused!).ConfigureAwait(false);
        }

        var removed = false;
        this.UpdateCharacterState(player, state =>
        {
            this.PruneMissingOrExpiredLocked(player, state, settings);
            var match = state.Equipped.FirstOrDefault(x =>
                (slot < MuunConstants.MaxEquippedCount && x.Slot == slot)
                || (IsBagSlot(slot) && x.InventorySlot == slot));
            if (match is not null)
            {
                state.Equipped.Remove(match);
                removed = true;
            }

            return state;
        });

        if (!removed)
        {
            return await this.SendResultAsync(player, false, player.GetText("No Muun is equipped in that slot.", "Không có Muun nào đang trang bị ở ô này.")).ConfigureAwait(false);
        }

        await this.RefreshPlayerEffectsAsync(player, notifyClient: true).ConfigureAwait(false);
        return await this.SendResultAsync(player, true, player.GetText("Muun unequipped.", "Đã tháo Muun.")).ConfigureAwait(false);
    }

    /// <summary>Levels up the Muun at bag slot (<c>12..203</c>) or active slot (<c>0..1</c>) using stored Muun energy.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The Muun slot or bag slot.</param>
    /// <returns>The command result.</returns>
    public async ValueTask<MuunCommandResult> LevelUpAsync(Player player, byte slot)
    {
        if (!this.TryValidateCommon(player, requireNotBusy: true, out var settings, out var refused))
        {
            return await this.SendResultAsync(player, refused!).ConfigureAwait(false);
        }

        var item = this.ResolveTargetMuunItem(player, slot, settings);
        if (item is null)
        {
            return await this.SendResultAsync(player, false, player.GetText("No Muun found in that slot.", "Không tìm thấy Muun ở ô này.")).ConfigureAwait(false);
        }

        if (settings.MuunEnforceDatePeriod && ItemExpiration.IsExpired(item, player.GameContext.Clock.UtcNow))
        {
            return await this.SendResultAsync(player, false, player.GetText("This Muun has expired.", "Muun này đã hết hạn.")).ConfigureAwait(false);
        }

        var serial = item.EnsureSerial();
        var serialKey = serial.ToString("N");
        string? error = null;
        var newLevel = 0;

        this.UpdateCharacterState(player, state =>
        {
            this.PruneMissingOrExpiredLocked(player, state, settings);
            var progress = state.ItemProgress.TryGetValue(serialKey, out var existing)
                ? existing
                : new MuunItemProgress { Level = item.Level };

            if (progress.Level >= MuunConstants.MaxLevel)
            {
                error = player.GetText("This Muun is already at maximum level.", "Muun này đã đạt cấp tối đa.");
                return state;
            }

            var cost = GetLevelUpEnergyCost(settings, progress.Level);
            if (state.Energy < cost)
            {
                error = player.GetText($"Not enough Muun energy ({state.Energy}/{cost}).", $"Không đủ năng lượng Muun ({state.Energy}/{cost}).");
                return state;
            }

            state.Energy = Math.Max(0, state.Energy - cost);
            progress.Level++;
            newLevel = progress.Level;
            state.ItemProgress[serialKey] = progress;

            if (state.Equipped.FirstOrDefault(x => x.ItemSerial == serial) is { } eq)
            {
                eq.Level = newLevel;
            }

            return state;
        });

        if (error is not null)
        {
            return await this.SendResultAsync(player, false, error).ConfigureAwait(false);
        }

        if (item.Definition is { MaximumItemLevel: var maxDefLevel } && newLevel <= maxDefLevel)
        {
            item.Level = (byte)newLevel;
        }

        await this.RefreshPlayerEffectsAsync(player, notifyClient: true).ConfigureAwait(false);
        return await this.SendResultAsync(player, true, player.GetText($"Muun leveled up to {newLevel}.", $"Muun đã lên cấp {newLevel}.")).ConfigureAwait(false);
    }

    /// <summary>Evolves the Muun at bag slot (<c>12..203</c>) or active slot (<c>0..1</c>) using evolution points or an evolution stone.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The Muun slot or bag slot.</param>
    /// <returns>The command result.</returns>
    public async ValueTask<MuunCommandResult> EvolveAsync(Player player, byte slot)
    {
        if (!this.TryValidateCommon(player, requireNotBusy: true, out var settings, out var refused))
        {
            return await this.SendResultAsync(player, refused!).ConfigureAwait(false);
        }

        var item = this.ResolveTargetMuunItem(player, slot, settings);
        if (item is null)
        {
            return await this.SendResultAsync(player, false, player.GetText("No Muun found in that slot.", "Không tìm thấy Muun ở ô này.")).ConfigureAwait(false);
        }

        if (settings.MuunEnforceDatePeriod && ItemExpiration.IsExpired(item, player.GameContext.Clock.UtcNow))
        {
            return await this.SendResultAsync(player, false, player.GetText("This Muun has expired.", "Muun này đã hết hạn.")).ConfigureAwait(false);
        }

        var inventory = player.Inventory!;
        var serial = item.EnsureSerial();
        var serialKey = serial.ToString("N");
        var currentState = this.GetCharacterState(player);
        var currentProgress = currentState.ItemProgress.GetValueOrDefault(serialKey);
        var currentStage = currentProgress?.EvolutionStage ?? 0;

        if (currentStage >= MuunConstants.MaxEvolutionStage)
        {
            return await this.SendResultAsync(player, false, player.GetText("This Muun is already fully evolved.", "Muun này đã tiến hóa tối đa.")).ConfigureAwait(false);
        }

        var hasItemPoints = (currentProgress?.EvoPoints ?? 0) >= MuunConstants.EvolutionRequiredPoints;
        var hasSharedPoints = currentState.EvoPoints >= MuunConstants.EvolutionRequiredPoints;
        var hasStoredStone = currentState.EvolutionStones > 0;
        var bagStone = FindEvolutionStoneItem(inventory);

        if (!hasItemPoints && !hasSharedPoints && !hasStoredStone && bagStone is null)
        {
            return await this.SendResultAsync(player, false, player.GetText("Need an Evolution Stone or enough evolution points to evolve.", "Cần Đá Tiến Hóa hoặc đủ điểm tiến hóa để tiến hóa.")).ConfigureAwait(false);
        }

        var consumedBagStone = false;
        byte stoneSlot = 0;
        if (!hasItemPoints && !hasSharedPoints && !hasStoredStone && bagStone is not null)
        {
            stoneSlot = bagStone.ItemSlot;
            if (!await inventory.RemoveItemAsync(bagStone).ConfigureAwait(false))
            {
                return await this.SendResultAsync(player, false, player.GetText("Could not consume Evolution Stone.", "Không thể sử dụng Đá Tiến Hóa.")).ConfigureAwait(false);
            }

            consumedBagStone = true;
            player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(stoneSlot));
        }

        var newStage = 0;
        string? error = null;
        this.UpdateCharacterState(player, state =>
        {
            this.PruneMissingOrExpiredLocked(player, state, settings);
            var progress = state.ItemProgress.TryGetValue(serialKey, out var existing)
                ? existing
                : new MuunItemProgress { Level = item.Level };

            if (progress.EvolutionStage >= MuunConstants.MaxEvolutionStage)
            {
                error = player.GetText("This Muun is already fully evolved.", "Muun này đã tiến hóa tối đa.");
                return state;
            }

            if (consumedBagStone)
            {
                // Already removed from inventory above.
            }
            else if (progress.EvoPoints >= MuunConstants.EvolutionRequiredPoints)
            {
                progress.EvoPoints -= MuunConstants.EvolutionRequiredPoints;
            }
            else if (state.EvoPoints >= MuunConstants.EvolutionRequiredPoints)
            {
                state.EvoPoints -= MuunConstants.EvolutionRequiredPoints;
            }
            else if (state.EvolutionStones > 0)
            {
                state.EvolutionStones--;
            }
            else
            {
                error = player.GetText("Not enough evolution materials.", "Không đủ nguyên liệu tiến hóa.");
                return state;
            }

            progress.EvolutionStage++;
            newStage = progress.EvolutionStage;
            state.ItemProgress[serialKey] = progress;

            if (state.Equipped.FirstOrDefault(x => x.ItemSerial == serial) is { } eq)
            {
                eq.EvolutionStage = newStage;
            }

            return state;
        });

        if (error is not null)
        {
            if (consumedBagStone && bagStone is not null)
            {
                await inventory.AddItemAsync(stoneSlot, player.CreateStoredItem(bagStone)).ConfigureAwait(false);
            }

            return await this.SendResultAsync(player, false, error).ConfigureAwait(false);
        }

        await this.RefreshPlayerEffectsAsync(player, notifyClient: true).ConfigureAwait(false);
        return await this.SendResultAsync(player, true, player.GetText($"Muun evolved to stage {newStage}.", $"Muun đã tiến hóa lên bậc {newStage}.")).ConfigureAwait(false);
    }

    /// <summary>Converts an unequipped Muun item in bag <paramref name="slot"/> into energy and evolution points.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The bag slot (<c>12..203</c>).</param>
    /// <returns>The command result.</returns>
    public async ValueTask<MuunCommandResult> ConvertAsync(Player player, byte slot)
    {
        if (!this.TryValidateCommon(player, requireNotBusy: true, out var settings, out var refused))
        {
            return await this.SendResultAsync(player, refused!).ConfigureAwait(false);
        }

        if (!IsBagSlot(slot))
        {
            return await this.SendResultAsync(player, false, player.GetText("Invalid Muun bag slot.", "Ô túi đồ Muun không hợp lệ.")).ConfigureAwait(false);
        }

        var inventory = player.Inventory!;
        var item = inventory.GetItem(slot);
        if (!IsMuunItem(item, settings) || item is null)
        {
            return await this.SendResultAsync(player, false, player.GetText("No Muun item found in that slot.", "Không tìm thấy Muun ở ô này.")).ConfigureAwait(false);
        }

        var serial = item.Serial ?? Guid.Empty;
        var state = this.GetCharacterState(player);
        if (serial != Guid.Empty && state.Equipped.Any(x => x.ItemSerial == serial))
        {
            return await this.SendResultAsync(player, false, player.GetText("Unequip this Muun before converting it.", "Hãy tháo Muun trước khi chuyển đổi.")).ConfigureAwait(false);
        }

        if (!await inventory.RemoveItemAsync(item).ConfigureAwait(false))
        {
            return await this.SendResultAsync(player, false, player.GetText("Could not remove Muun item.", "Không thể xóa Muun khỏi túi đồ.")).ConfigureAwait(false);
        }

        player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));

        var energyGain = MuunConstants.BaseConvertEnergy;
        var evoGain = ScaleEvoPoints(MuunConstants.BaseConvertEvoPoints, settings.MuunEvoPointMultiplier);

        this.UpdateCharacterState(player, current =>
        {
            current.Energy = ClampEnergy(SaturatingAdd(current.Energy, energyGain));
            current.EvoPoints = SaturatingAdd(current.EvoPoints, evoGain);
            if (serial != Guid.Empty)
            {
                current.ItemProgress.Remove(serial.ToString("N"));
            }

            return current;
        });

        await this.RefreshPlayerEffectsAsync(player, notifyClient: true).ConfigureAwait(false);
        return await this.SendResultAsync(player, true, player.GetText($"Converted Muun (+{energyGain} energy, +{evoGain} evo points).", $"Đã chuyển đổi Muun (+{energyGain} năng lượng, +{evoGain} điểm tiến hóa).")).ConfigureAwait(false);
    }

    /// <summary>Feeds a duplicate Muun from bag <paramref name="slot"/> into a matching equipped Muun.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The bag slot holding the duplicate Muun (<c>12..203</c>).</param>
    /// <returns>The command result.</returns>
    public async ValueTask<MuunCommandResult> FeedDuplicateAsync(Player player, byte slot)
    {
        if (!this.TryValidateCommon(player, requireNotBusy: true, out var settings, out var refused))
        {
            return await this.SendResultAsync(player, refused!).ConfigureAwait(false);
        }

        if (!IsBagSlot(slot))
        {
            return await this.SendResultAsync(player, false, player.GetText("Invalid Muun bag slot.", "Ô túi đồ Muun không hợp lệ.")).ConfigureAwait(false);
        }

        var inventory = player.Inventory!;
        var duplicate = inventory.GetItem(slot);
        if (!IsMuunItem(duplicate, settings) || duplicate is null)
        {
            return await this.SendResultAsync(player, false, player.GetText("No Muun item found in that slot.", "Không tìm thấy Muun ở ô này.")).ConfigureAwait(false);
        }

        var dupSerial = duplicate.Serial ?? Guid.Empty;
        var state = this.GetCharacterState(player);
        var target = state.Equipped.FirstOrDefault(x =>
            x.Group == duplicate.Definition!.Group
            && x.Number == duplicate.Definition.Number
            && x.InventorySlot != slot
            && (dupSerial == Guid.Empty || x.ItemSerial != dupSerial));

        if (target is null)
        {
            return await this.SendResultAsync(player, false, player.GetText("Equip a matching Muun first before feeding a duplicate.", "Hãy trang bị Muun cùng loại trước khi cho ăn bản sao.")).ConfigureAwait(false);
        }

        if (dupSerial != Guid.Empty && state.Equipped.Any(x => x.ItemSerial == dupSerial))
        {
            return await this.SendResultAsync(player, false, player.GetText("Cannot feed an equipped Muun.", "Không thể dùng Muun đang trang bị làm thức ăn.")).ConfigureAwait(false);
        }

        if (!await inventory.RemoveItemAsync(duplicate).ConfigureAwait(false))
        {
            return await this.SendResultAsync(player, false, player.GetText("Could not consume duplicate Muun.", "Không thể tiêu thụ Muun bản sao.")).ConfigureAwait(false);
        }

        player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));

        var energyGain = MuunConstants.BaseFeedEnergy;
        var evoGain = ScaleEvoPoints(MuunConstants.BaseFeedEvoPoints, settings.MuunEvoPointMultiplier);
        var targetSerialKey = target.ItemSerial.ToString("N");

        this.UpdateCharacterState(player, current =>
        {
            current.Energy = ClampEnergy(SaturatingAdd(current.Energy, energyGain));
            current.EvoPoints = SaturatingAdd(current.EvoPoints, evoGain);
            if (current.ItemProgress.TryGetValue(targetSerialKey, out var progress))
            {
                progress.EvoPoints = SaturatingAdd(progress.EvoPoints, evoGain);
            }

            if (dupSerial != Guid.Empty)
            {
                current.ItemProgress.Remove(dupSerial.ToString("N"));
            }

            return current;
        });

        await this.RefreshPlayerEffectsAsync(player, notifyClient: true).ConfigureAwait(false);
        return await this.SendResultAsync(player, true, player.GetText($"Fed duplicate Muun (+{energyGain} energy, +{evoGain} evo points).", $"Đã cho ăn Muun bản sao (+{energyGain} năng lượng, +{evoGain} điểm tiến hóa).")).ConfigureAwait(false);
    }

    /// <summary>Exchanges an unequipped Muun in bag <paramref name="slot"/> for evolution stones.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The bag slot (<c>12..203</c>).</param>
    /// <param name="intentId">Optional idempotency intent identifier (Action 8).</param>
    /// <returns>The command result.</returns>
    public async ValueTask<MuunCommandResult> ExchangeAsync(Player player, byte slot, Guid? intentId = null)
    {
        if (!this.TryValidateCommon(player, requireNotBusy: true, out var settings, out var refused))
        {
            return await this.SendResultAsync(player, refused!).ConfigureAwait(false);
        }

        if (!settings.MuunExchangeEnabled)
        {
            return await this.SendResultAsync(player, false, player.GetText("Muun exchange is currently off.", "Đổi Đá Tiến Hóa Muun hiện đang tắt.")).ConfigureAwait(false);
        }

        var normalizedIntent = intentId is { } id && id != Guid.Empty ? id : (Guid?)null;
        var currentState = this.GetCharacterState(player);
        if (normalizedIntent is { } checkId && currentState.ProcessedIntents.Contains(checkId))
        {
            return await this.SendResultAsync(player, true, player.GetText("Exchange already processed.", "Giao dịch đổi đã được xử lý.")).ConfigureAwait(false);
        }

        if (!IsBagSlot(slot))
        {
            return await this.SendResultAsync(player, false, player.GetText("Invalid Muun bag slot.", "Ô túi đồ Muun không hợp lệ.")).ConfigureAwait(false);
        }

        var inventory = player.Inventory!;
        var item = inventory.GetItem(slot);
        if (!IsMuunItem(item, settings) || item is null)
        {
            return await this.SendResultAsync(player, false, player.GetText("No Muun item found in that slot.", "Không tìm thấy Muun ở ô này.")).ConfigureAwait(false);
        }

        var serial = item.Serial ?? Guid.Empty;
        if (serial != Guid.Empty && currentState.Equipped.Any(x => x.ItemSerial == serial))
        {
            return await this.SendResultAsync(player, false, player.GetText("Unequip this Muun before exchanging it.", "Hãy tháo Muun trước khi đổi đá.")).ConfigureAwait(false);
        }

        var stonesToGrant = Math.Max(1, settings.MuunExchangeEvolutionStones);
        var stoneDef = FindEvolutionStoneDefinition(player.GameContext.Configuration);
        var addedStones = new List<Item>();

        if (stoneDef is not null)
        {
            for (var i = 0; i < stonesToGrant; i++)
            {
                var stone = player.PersistenceContext.CreateNew<Item>();
                stone.Definition = stoneDef;
                stone.Durability = 1;
                stone.EnsureSerial();
                if (!await inventory.AddItemAsync(stone).ConfigureAwait(false))
                {
                    foreach (var added in addedStones)
                    {
                        await inventory.RemoveItemAsync(added).ConfigureAwait(false);
                    }

                    return await this.SendResultAsync(player, false, player.GetText("Not enough inventory space for Evolution Stones.", "Không đủ chỗ trống trong túi đồ cho Đá Tiến Hóa.")).ConfigureAwait(false);
                }

                addedStones.Add(stone);
            }
        }

        if (!await inventory.RemoveItemAsync(item).ConfigureAwait(false))
        {
            foreach (var added in addedStones)
            {
                await inventory.RemoveItemAsync(added).ConfigureAwait(false);
            }

            return await this.SendResultAsync(player, false, player.GetText("Could not remove Muun item.", "Không thể xóa Muun khỏi túi đồ.")).ConfigureAwait(false);
        }

        player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
        foreach (var added in addedStones)
        {
            var addedItem = added;
            player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(addedItem));
        }

        this.UpdateCharacterState(player, state =>
        {
            if (stoneDef is null)
            {
                state.EvolutionStones = SaturatingAdd(state.EvolutionStones, stonesToGrant);
            }

            if (serial != Guid.Empty)
            {
                state.ItemProgress.Remove(serial.ToString("N"));
            }

            if (normalizedIntent is { } recordId && !state.ProcessedIntents.Contains(recordId))
            {
                state.ProcessedIntents.Add(recordId);
                while (state.ProcessedIntents.Count > MuunConstants.MaxProcessedIntents)
                {
                    state.ProcessedIntents.RemoveAt(0);
                }
            }

            return state;
        });

        return await this.SendResultAsync(player, true, player.GetText($"Exchanged Muun for {stonesToGrant} Evolution Stone(s).", $"Đã đổi Muun lấy {stonesToGrant} Đá Tiến Hóa.")).ConfigureAwait(false);
    }

    /// <summary>Adds Muun energy (clamped to <see cref="MuunConstants.MaxEnergy"/>) and refreshes active bonuses.</summary>
    /// <param name="player">The player.</param>
    /// <param name="amount">Non-negative energy amount to add.</param>
    /// <returns><c>true</c> if applied; <c>false</c> if invalid or disabled.</returns>
    public async ValueTask<bool> AddEnergyAsync(Player player, int amount)
    {
        if (amount < 0 || !this.IsEnabledFor(player) || player.SelectedCharacter is null)
        {
            return false;
        }

        this.UpdateCharacterState(player, state =>
        {
            state.Energy = ClampEnergy(SaturatingAdd(state.Energy, amount));
            return state;
        });

        await this.RefreshPlayerEffectsAsync(player, notifyClient: true).ConfigureAwait(false);
        return true;
    }

    /// <summary>Drains Muun energy (clamped to <c>0</c>) and removes active bonuses when energy reaches zero.</summary>
    /// <param name="player">The player.</param>
    /// <param name="amount">Non-negative energy amount to drain.</param>
    /// <returns><c>true</c> if applied; <c>false</c> if invalid or disabled.</returns>
    public async ValueTask<bool> DrainEnergyAsync(Player player, int amount)
    {
        if (amount < 0 || !this.IsEnabledFor(player) || player.SelectedCharacter is null)
        {
            return false;
        }

        this.UpdateCharacterState(player, state =>
        {
            state.Energy = Math.Max(0, state.Energy - amount);
            return state;
        });

        await this.RefreshPlayerEffectsAsync(player, notifyClient: true).ConfigureAwait(false);
        return true;
    }

    /// <summary>Recomputes and applies continuous Muun stat bonuses and attack skill notifications for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="notifyClient">Whether to notify stat and skill views.</param>
    /// <returns>The task.</returns>
    public async ValueTask RefreshPlayerEffectsAsync(Player player, bool notifyClient = true)
    {
        if (!this.IsEnabledFor(player) || player.Attributes is not { } attributes || player.SelectedCharacter is null)
        {
            this.ClearPlayerEffects(player);
            return;
        }

        var settings = this._configProvider();
        var state = this.GetCharacterState(player);
        var validEquipped = this.GetValidEquippedEntries(player, state, settings);
        var bonuses = ComputeBonuses(state, validEquipped, settings);

        Skill? nextSkill = null;
        if (bonuses.IsActive && bonuses.PrimaryAttackSkillNumber is { } skillNumber)
        {
            nextSkill = player.GameContext.Configuration.Skills.FirstOrDefault(x => x.Number == skillNumber);
        }

        var applied = this._appliedStates.GetValue(player, static _ => new());
        Skill? removedSkill = null;
        Skill? addedSkill = null;
        bool changedStats;

        lock (applied.Sync)
        {
            var hadElements = applied.Elements.Count > 0;
            RemoveElementsLocked(attributes, applied);

            if (bonuses.IsActive)
            {
                AddRawLocked(attributes, applied, bonuses.BaseDamageBonus, Stats.BaseDamageBonus);
                AddRawLocked(attributes, applied, bonuses.DefenseBonus, Stats.DefenseBase);
                AddRawLocked(attributes, applied, bonuses.MaxHealthBonus, Stats.MaximumHealth);
                AddRawLocked(attributes, applied, bonuses.ExperienceRateBonus, Stats.BonusExperienceRate);
                AddRawLocked(attributes, applied, bonuses.ZenRateBonus, Stats.MoneyAmountRate);
                AddRawLocked(attributes, applied, bonuses.AttackSpeedBonus, Stats.AttackSpeedAny);
                AddRawLocked(attributes, applied, bonuses.CriticalChanceBonus, Stats.CriticalDamageChance);
            }

            changedStats = hadElements || applied.Elements.Count > 0;

            if (applied.GrantedSkill?.Number != nextSkill?.Number)
            {
                removedSkill = applied.GrantedSkill;
                addedSkill = nextSkill;
                applied.GrantedSkill = nextSkill;
            }
        }

        if (!notifyClient)
        {
            return;
        }

        if (removedSkill is not null && player.SkillList?.ContainsSkill((ushort)removedSkill.Number) != true)
        {
            await player.InvokeViewPlugInAsync<ISkillListViewPlugIn>(x => x.RemoveSkillAsync(removedSkill)).ConfigureAwait(false);
        }

        if (addedSkill is not null)
        {
            await player.InvokeViewPlugInAsync<ISkillListViewPlugIn>(x => x.AddSkillAsync(addedSkill)).ConfigureAwait(false);
        }

        if (removedSkill is not null || addedSkill is not null)
        {
            await player.InvokeViewPlugInAsync<ISkillListViewPlugIn>(x => x.UpdateSkillListAsync()).ConfigureAwait(false);
        }

        if (changedStats)
        {
            await player.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        }
    }

    /// <summary>Removes all active Muun dynamic attribute modifiers and forgets the granted skill reference for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    public void ClearPlayerEffects(Player player)
    {
        if (!this._appliedStates.TryGetValue(player, out var applied))
        {
            return;
        }

        Skill? removedSkill;
        lock (applied.Sync)
        {
            if (player.Attributes is { } attributes)
            {
                RemoveElementsLocked(attributes, applied);
            }
            else
            {
                applied.Elements.Clear();
            }

            removedSkill = applied.GrantedSkill;
            applied.GrantedSkill = null;
        }

        if (removedSkill is not null && player.SkillList?.ContainsSkill((ushort)removedSkill.Number) != true)
        {
            player.Show<ISkillListViewPlugIn>(x => x.RemoveSkillAsync(removedSkill));
        }
    }

    private static string GetCharacterKey(Player player)
    {
        var character = player.SelectedCharacter;
        if (character is null)
        {
            return string.Empty;
        }

        var id = character.GetId();
        return id != Guid.Empty ? id.ToString("N") : $"name:{character.Name}";
    }

    private static int ClampEnergy(int value) => Math.Clamp(value, 0, MuunConstants.MaxEnergy);

    private static int SaturatingAdd(int a, int b)
    {
        var sum = (long)a + b;
        return sum >= int.MaxValue ? int.MaxValue : sum <= 0 ? 0 : (int)sum;
    }

    private static int ScaleEvoPoints(int basePoints, double multiplier)
    {
        if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier <= 0)
        {
            return basePoints;
        }

        var scaled = basePoints * multiplier;
        return scaled >= int.MaxValue ? int.MaxValue : Math.Max(0, (int)Math.Round(scaled));
    }

    private static int CountEvolutionStones(IStorage inventory)
        => inventory.Items
            .Where(x => x.Definition is { Group: MuunConstants.EvolutionStoneGroup, Number: MuunConstants.EvolutionStoneNumber })
            .Sum(x => Math.Max(1, (int)Math.Round(x.Durability)));

    private static Item? FindEvolutionStoneItem(IStorage inventory)
        => inventory.Items.FirstOrDefault(x => x.Definition is { Group: MuunConstants.EvolutionStoneGroup, Number: MuunConstants.EvolutionStoneNumber });

    private static ItemDefinition? FindEvolutionStoneDefinition(GameConfiguration configuration)
        => configuration.Items.FirstOrDefault(x => x.Group == MuunConstants.EvolutionStoneGroup && x.Number == MuunConstants.EvolutionStoneNumber);

    private static bool IsConfiguredMuunPet(object? muunPets, byte group, short number)
    {
        if (muunPets is null)
        {
            return false;
        }

        if (muunPets is not JsonElement element)
        {
            return false;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in element.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.Object
                    && entry.TryGetProperty("group", out var g) && g.TryGetInt32(out var gv) && gv == group
                    && entry.TryGetProperty("number", out var n) && n.TryGetInt32(out var nv) && nv == number)
                {
                    return true;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            return element.TryGetProperty($"{group}:{number}", out _)
                || element.TryGetProperty($"{group}/{number}", out _);
        }

        return false;
    }

    private static MuunBonusSnapshot ComputeBonuses(
        MuunCharacterState state,
        IReadOnlyList<MuunEquippedEntry> activeEntries,
        SeasonNineSystemsConfiguration settings)
    {
        if (activeEntries.Count == 0 || state.Energy <= 0)
        {
            return MuunBonusSnapshot.None;
        }

        var baseDamage = 0;
        var defense = 0;
        var maxHealth = 0;
        var expRate = 0f;
        var zenRate = 0f;
        var attackSpeed = 0;
        var critChance = 0f;
        short? primarySkill = null;

        var custom = ReadCustomBonusDefaults(settings.MuunOptions);

        foreach (var entry in activeEntries.OrderBy(x => x.Slot))
        {
            var slotFactor = entry.Slot == 0 ? 1.0f : 0.5f;
            var levelFactor = entry.Level + 1;
            var evoFactor = 1.0f + (entry.EvolutionStage * 0.5f);
            var scale = slotFactor * levelFactor * evoFactor;

            baseDamage += (int)Math.Round(custom.BaseDamage * scale);
            defense += (int)Math.Round(custom.Defense * scale);
            maxHealth += (int)Math.Round(custom.MaxHealth * scale);
            expRate += custom.ExpRate * scale;
            zenRate += custom.ZenRate * scale;
            attackSpeed += (int)Math.Round(custom.AttackSpeed * scale);
            critChance += custom.CritChance * scale;

            if (entry.Slot == 0 && entry.AttackSkillNumber is { } skillNo)
            {
                primarySkill = skillNo;
            }
        }

        return new MuunBonusSnapshot(
            IsActive: true,
            BaseDamageBonus: baseDamage,
            DefenseBonus: defense,
            MaxHealthBonus: maxHealth,
            ExperienceRateBonus: expRate,
            ZenRateBonus: zenRate,
            AttackSpeedBonus: attackSpeed,
            CriticalChanceBonus: critChance,
            PrimaryAttackSkillNumber: primarySkill);
    }

    private static (float BaseDamage, float Defense, float MaxHealth, float ExpRate, float ZenRate, float AttackSpeed, float CritChance) ReadCustomBonusDefaults(object? muunOptions)
    {
        const float defaultBaseDamage = 10f;
        const float defaultDefense = 8f;
        const float defaultMaxHealth = 50f;
        const float defaultExpRate = 0.05f;
        const float defaultZenRate = 0.05f;
        const float defaultAttackSpeed = 2f;
        const float defaultCritChance = 0.01f;

        if (muunOptions is not JsonElement elem || elem.ValueKind != JsonValueKind.Object)
        {
            return (defaultBaseDamage, defaultDefense, defaultMaxHealth, defaultExpRate, defaultZenRate, defaultAttackSpeed, defaultCritChance);
        }

        return (
            GetFloat(elem, "baseDamage", defaultBaseDamage),
            GetFloat(elem, "defense", defaultDefense),
            GetFloat(elem, "maxHealth", defaultMaxHealth),
            GetFloat(elem, "expPercent", defaultExpRate * 100f) / 100f,
            GetFloat(elem, "zenPercent", defaultZenRate * 100f) / 100f,
            GetFloat(elem, "attackSpeed", defaultAttackSpeed),
            GetFloat(elem, "criticalChancePercent", defaultCritChance * 100f) / 100f);
    }

    private static float GetFloat(JsonElement obj, string propName, float fallback)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propName, StringComparison.OrdinalIgnoreCase)
                && prop.Value.TryGetSingle(out var val)
                && !float.IsNaN(val)
                && !float.IsInfinity(val)
                && val >= 0f)
            {
                return val;
            }
        }

        return fallback;
    }

    private static MuunCharacterState CloneState(MuunCharacterState source) => new()
    {
        Energy = Math.Clamp(source.Energy, 0, MuunConstants.MaxEnergy),
        EvoPoints = Math.Max(0, source.EvoPoints),
        EvolutionStones = Math.Max(0, source.EvolutionStones),
        Equipped = source.Equipped.Select(x => new MuunEquippedEntry
        {
            Slot = x.Slot,
            InventorySlot = x.InventorySlot,
            ItemSerial = x.ItemSerial,
            Group = x.Group,
            Number = x.Number,
            Level = x.Level,
            EvolutionStage = x.EvolutionStage,
            Name = x.Name,
            AttackSkillNumber = x.AttackSkillNumber,
            ExpiresAtUtc = x.ExpiresAtUtc,
        }).ToList(),
        ItemProgress = source.ItemProgress.ToDictionary(
            kv => kv.Key,
            kv => new MuunItemProgress
            {
                Level = kv.Value.Level,
                EvolutionStage = kv.Value.EvolutionStage,
                EvoPoints = kv.Value.EvoPoints,
            },
            StringComparer.OrdinalIgnoreCase),
        ProcessedIntents = [.. source.ProcessedIntents],
    };

    private static void RemoveElementsLocked(ItemAwareAttributeSystem attributes, AppliedMuunState applied)
    {
        foreach (var (element, target) in applied.Elements)
        {
            attributes.RemoveElement(element, target);
        }

        applied.Elements.Clear();
    }

    private static void AddRawLocked(ItemAwareAttributeSystem attributes, AppliedMuunState applied, float value, AttributeDefinition target)
    {
        if (value == 0f)
        {
            return;
        }

        var element = new SimpleElement(value, AggregateType.AddRaw);
        attributes.AddElement(element, target);
        applied.Elements.Add((element, target));
    }

    private bool TryValidateCommon(Player player, bool requireNotBusy, out SeasonNineSystemsConfiguration settings, out string? error)
    {
        settings = this._configProvider();
        if (!this._isRealmActive(player) || !settings.MuunEnabled)
        {
            error = player.GetText("Muun system is not active on this server.", "Hệ thống Muun không hoạt động trên máy chủ này.");
            return false;
        }

        if (player.SelectedCharacter is null || player.Inventory is null)
        {
            error = player.GetText("Character is not in world.", "Nhân vật chưa vào thế giới.");
            return false;
        }

        if (requireNotBusy && player.HasOfferedItems)
        {
            error = player.GetText("Close trade or crafting before managing Muun items.", "Hãy đóng giao dịch hoặc ghép đồ trước khi thao tác Muun.");
            return false;
        }

        error = null;
        return true;
    }

    private List<MuunEquippedEntry> GetValidEquippedEntries(Player player, MuunCharacterState state, SeasonNineSystemsConfiguration settings)
    {
        var inventory = player.Inventory;
        if (inventory is null)
        {
            return [];
        }

        var utcNow = player.GameContext.Clock.UtcNow;
        var result = new List<MuunEquippedEntry>();
        foreach (var entry in state.Equipped)
        {
            var item = inventory.Items.FirstOrDefault(x =>
                IsBagSlot(x.ItemSlot)
                && IsMuunItem(x, settings)
                && ((entry.ItemSerial != Guid.Empty && x.Serial == entry.ItemSerial)
                    || (entry.ItemSerial == Guid.Empty && x.ItemSlot == entry.InventorySlot)));
            if (item is null)
            {
                continue;
            }

            if (settings.MuunEnforceDatePeriod && ItemExpiration.IsExpired(item, utcNow))
            {
                continue;
            }

            var progress = entry.ItemSerial != Guid.Empty && state.ItemProgress.TryGetValue(entry.ItemSerial.ToString("N"), out var p)
                ? p
                : null;
            result.Add(new MuunEquippedEntry
            {
                Slot = entry.Slot,
                InventorySlot = item.ItemSlot,
                ItemSerial = entry.ItemSerial,
                Group = item.Definition!.Group,
                Number = item.Definition.Number,
                Level = progress?.Level ?? entry.Level,
                EvolutionStage = progress?.EvolutionStage ?? entry.EvolutionStage,
                Name = item.Definition.Name.Value ?? entry.Name,
                AttackSkillNumber = item.Definition.Skill?.Number ?? entry.AttackSkillNumber,
                ExpiresAtUtc = item.ExpiresAtUtc,
            });
        }

        return result;
    }

    private void PruneMissingOrExpiredLocked(Player player, MuunCharacterState state, SeasonNineSystemsConfiguration settings)
    {
        var valid = this.GetValidEquippedEntries(player, state, settings);
        state.Equipped = valid;
    }

    private Item? ResolveTargetMuunItem(Player player, byte slot, SeasonNineSystemsConfiguration settings)
    {
        var inventory = player.Inventory;
        if (inventory is null)
        {
            return null;
        }

        if (IsBagSlot(slot))
        {
            var direct = inventory.GetItem(slot);
            return IsMuunItem(direct, settings) ? direct : null;
        }

        if (slot < MuunConstants.MaxEquippedCount)
        {
            var state = this.GetCharacterState(player);
            var eq = state.Equipped.FirstOrDefault(x => x.Slot == slot);
            if (eq is null)
            {
                return null;
            }

            var found = inventory.Items.FirstOrDefault(x =>
                IsBagSlot(x.ItemSlot)
                && IsMuunItem(x, settings)
                && x.Serial == eq.ItemSerial);
            return found;
        }

        return null;
    }

    private void UpdateCharacterState(Player player, Func<MuunCharacterState, MuunCharacterState> mutate)
    {
        var key = GetCharacterKey(player);
        if (string.IsNullOrEmpty(key))
        {
            return;
        }

        this._stateStoreProvider().Update<MuunStoreDocument>(
            this._stateFileNameProvider(),
            MuunConstants.SectionKey,
            existing =>
            {
                var doc = existing ?? new MuunStoreDocument();
                var current = doc.Characters.TryGetValue(key, out var stored)
                    ? CloneState(stored)
                    : new MuunCharacterState();
                doc.Characters[key] = mutate(current);
                return doc;
            });
    }

    private async ValueTask<MuunCommandResult> SendResultAsync(Player player, string message)
        => await this.SendResultAsync(player, ok: false, message).ConfigureAwait(false);

    private async ValueTask<MuunCommandResult> SendResultAsync(Player player, bool ok, string message)
    {
        var json = this.BuildStatePayload(player, ok, message);
        await player.InvokeViewPlugInAsync<IHnmoMuunViewPlugIn>(x => x.ShowMuunAsync(json, true)).ConfigureAwait(false);
        return new MuunCommandResult(ok, message, json);
    }

    private sealed class AppliedMuunState
    {
        public object Sync { get; } = new();

        public List<(IElement Element, AttributeDefinition Target)> Elements { get; } = [];

        public Skill? GrantedSkill { get; set; }
    }
}
