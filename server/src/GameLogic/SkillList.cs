// <copyright file="SkillList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.ComponentModel;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Character;
using Microsoft.Extensions.Logging;

/// <summary>
/// The implementation of the skill list, which automatically adds the passive skill power ups to the player.
/// </summary>
public sealed class SkillList : ISkillList, IDisposable
{
    private readonly IDictionary<ushort, SkillEntry> _availableSkills;

    private readonly ICollection<SkillEntry> _learnedSkills;

    private readonly ICollection<SkillEntry> _itemSkills;

    private readonly Player _player;

    private readonly IInventoryStorage _inventory;

    private List<IDisposable>? _passivePowerUps;

    /// <summary>
    /// Initializes a new instance of the <see cref="SkillList"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public SkillList(Player player)
    {
        if (player.SelectedCharacter is null)
        {
            throw new ArgumentException("SelectedCharacter must be set.");
        }

        if (player.Inventory is null)
        {
            throw new ArgumentException("Inventory must be set.");
        }

        this._player = player;
        this._learnedSkills = this._player.SelectedCharacter.LearnedSkills ?? new List<SkillEntry>();
        if (this._learnedSkills.Count(entry => entry.Skill is null) is > 0 and var unknownSkills)
        {
            // The skill was deleted, or a running server doesn't know it yet after a data update. The entry stays saved,
            // and the character can play without it.
            player.Logger.LogWarning("{Count} learned skill(s) of character '{Character}' are not defined; they're ignored.", unknownSkills, player.SelectedCharacter.Name);
        }


        this._availableSkills = this.CreateAvailableSkills();
        this._itemSkills = new List<SkillEntry>();
        this._player.Inventory.EquippedItems
            .Where(item => item.HasSkill)
            .Where(item => (item.Definition ?? throw Error.NotInitializedProperty(item, nameof(item.Definition))).Skill != null)
            .ForEach(item => this.TryAddItemSkill(item.Definition!.Skill!));
        this._inventory = this._player.Inventory;
        this._inventory.EquippedItemsChanged += this.Inventory_WearingItemsChangedAsync;
        foreach (var skill in this._learnedSkills.Where(IsAllowed))
        {
            this.CreatePassivePowerUps(skill);
        }
    }

    /// <inheritdoc/>
    public IEnumerable<SkillEntry> Skills => this._availableSkills.Values;

    /// <inheritdoc/>
    public byte SkillCount => (byte)this._availableSkills.Count;

    private List<IDisposable> PassivePowerUps => this._passivePowerUps ??= new();

    /// <inheritdoc />
    /// <remarks>
    /// Also releases the attributes and cached power-ups of the skills, because they follow the attribute
    /// system of the character, which is replaced when the character enters the game again.
    /// </remarks>
    public void Dispose()
    {
        this._inventory.EquippedItemsChanged -= this.Inventory_WearingItemsChangedAsync;
        this._passivePowerUps?.ForEach(p => p.Dispose());
        this._passivePowerUps = null;
        foreach (var skillEntry in this._learnedSkills.Concat(this._itemSkills).Concat(this._availableSkills.Values).Distinct())
        {
            ReleaseCharacterDependentState(skillEntry);
        }
    }

    /// <inheritdoc/>
    public SkillEntry? GetSkill(ushort skillId)
    {
        this._availableSkills.TryGetValue(skillId, out var result);
        return result;
    }

    /// <inheritdoc/>
    /// <remarks>A skill which this realm doesn't have (<see cref="ClassicRules.IsSkillAllowed"/>) is not added.</remarks>
    public async ValueTask AddLearnedSkillAsync(Skill skill)
    {
        if (!ClassicRules.IsSkillAllowed(skill.Number))
        {
            this._player.Logger.LogWarning("Skill {Skill} is not available in this realm and was not learned.", skill.Number);
            return;
        }

        var skillEntry = this._player.PersistenceContext.CreateNew<SkillEntry>();
        skillEntry.Skill = skill;
        skillEntry.Level = 0;
        await this.AddLearnedSkillAsync(skillEntry).ConfigureAwait(false);

        if (skill.MasterDefinition?.ReplacedSkill is { } replacedSkill)
        {
            await this._player.InvokeViewPlugInAsync<ISkillListViewPlugIn>(p => p.RemoveSkillAsync(replacedSkill)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RemoveItemSkillAsync(ushort skillId)
    {
        // The entry is looked up in the item skills, not in the available skills: when the same skill
        // is also learned by the character, the available skills hold the learned entry - removing that
        // one would take a learned skill away just because an item was taken off.
        // This should actually never happen with default configs, but the admin panel allows to configure stuff like that.
        var skillEntry = this._itemSkills.FirstOrDefault(s => s.Skill!.Number.ToUnsigned() == skillId);
        if (skillEntry is null)
        {
            return false;
        }

        this._itemSkills.Remove(skillEntry);
        if (!this._availableSkills.Values.Contains(skillEntry))
        {
            // Every equip creates a new entry, so its attributes have to be released with it. The cached
            // power-ups stay: a skill which is being used right now may still read them.
            ReleaseSkillAttributes(skillEntry);
        }

        // We need to take into account that there might be multiple items equipped with the same skill
        if (this._itemSkills.All(s => s.Skill!.Number.ToUnsigned() != skillId)
            && this._availableSkills.TryGetValue(skillId, out var availableSkill)
            && !this._learnedSkills.Contains(availableSkill))
        {
            await this._player.InvokeViewPlugInAsync<ISkillListViewPlugIn>(p => p.RemoveSkillAsync(availableSkill.Skill!)).ConfigureAwait(false);
            this._availableSkills.Remove(skillId);
        }

        return true;
    }

    /// <inheritdoc/>
    public async ValueTask<bool> RemoveLearnedSkillAsync(ushort skillId)
    {
        var learnedEntries = this._learnedSkills.Where(s => s.Skill?.Number.ToUnsigned() == skillId).ToList();
        if (learnedEntries.Count == 0)
        {
            return false;
        }

        foreach (var entry in learnedEntries)
        {
            this._learnedSkills.Remove(entry);
            ReleaseCharacterDependentState(entry);

            // Removing it from the collection would only detach the stored entry from the character.
            await this._player.PersistenceContext.DeleteAsync(entry).ConfigureAwait(false);
        }

        if (this._itemSkills.FirstOrDefault(s => s.Skill!.Number.ToUnsigned() == skillId) is { } itemSkill)
        {
            // An equipped item still grants the skill, so it stays available as the item's skill.
            this._availableSkills[skillId] = itemSkill;
            return true;
        }

        if (this._availableSkills.Remove(skillId, out var removed))
        {
            await this._player.InvokeViewPlugInAsync<ISkillListViewPlugIn>(p => p.RemoveSkillAsync(removed.Skill!)).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Clears all learned master skills, disposes their passive power-ups, restores any replaced base skills,
    /// and refunds the total spent master skill points back to <see cref="Character.MasterLevelUpPoints"/>.
    /// </summary>
    /// <returns>The number of refunded master skill points.</returns>
    public async ValueTask<int> ClearMasterSkillsAsync()
    {
        var masterEntries = this._learnedSkills.Where(s => s.Skill?.MasterDefinition is not null).ToList();
        if (masterEntries.Count == 0)
        {
            return 0;
        }

        var refunded = masterEntries.Sum(s => Math.Max(0, (int)s.Level));
        var replacedSkills = masterEntries
            .Select(s => s.Skill?.MasterDefinition?.ReplacedSkill)
            .OfType<Skill>()
            .Distinct()
            .ToList();

        this._passivePowerUps?.ForEach(p => p.Dispose());
        this._passivePowerUps = null;

        foreach (var entry in masterEntries)
        {
            await this.RemoveLearnedSkillAsync((ushort)entry.Skill!.Number).ConfigureAwait(false);
        }

        foreach (var remaining in this._learnedSkills.Where(IsAllowed))
        {
            this.CreatePassivePowerUps(remaining);
        }

        foreach (var baseSkill in replacedSkills)
        {
            if (this._availableSkills.ContainsKey(baseSkill.Number.ToUnsigned())
                && baseSkill.SkillType != SkillType.PassiveBoost)
            {
                await this._player.InvokeViewPlugInAsync<ISkillListViewPlugIn>(p => p.AddSkillAsync(baseSkill)).ConfigureAwait(false);
            }
        }

        if (this._player.SelectedCharacter is { } character)
        {
            character.MasterLevelUpPoints = (int)Math.Min((long)character.MasterLevelUpPoints + refunded, int.MaxValue);
        }

        await this._player.InvokeViewPlugInAsync<ISkillListViewPlugIn>(p => p.UpdateSkillListAsync()).ConfigureAwait(false);
        await this._player.InvokeViewPlugInAsync<IUpdateMasterSkillsPlugIn>(p => p.UpdateMasterSkillsAsync()).ConfigureAwait(false);
        await this._player.InvokeViewPlugInAsync<IUpdateMasterStatsPlugIn>(p => p.SendMasterStatsAsync()).ConfigureAwait(false);
        return refunded;
    }

    /// <summary>
    /// Takes the master skills and master points as they are now, so <see cref="RestoreMasterSkillsAsync"/>
    /// can bring them back when a clear could not be saved.
    /// </summary>
    /// <returns>The learned master skills with their levels and the master points.</returns>
    public (IReadOnlyList<(Skill Skill, int Level)> Skills, int MasterPoints) SnapshotMasterSkills()
        => (
            this._learnedSkills.Where(s => s.Skill?.MasterDefinition is not null).Select(s => (s.Skill!, s.Level)).ToList(),
            this._player.SelectedCharacter?.MasterLevelUpPoints ?? 0);

    /// <summary>
    /// Undoes <see cref="ClearMasterSkillsAsync"/> after its save failed: the learned master skills and the master points are back,
    /// the replaced base skills are hidden again. The cleared rows stay deleted in the persistence context, so the skills come
    /// back as new rows; the next successful save then writes the same skills again.
    /// </summary>
    /// <param name="snapshot">What <see cref="SnapshotMasterSkills"/> returned before the clear.</param>
    /// <returns>A task representing the restore.</returns>
    public async ValueTask RestoreMasterSkillsAsync((IReadOnlyList<(Skill Skill, int Level)> Skills, int MasterPoints) snapshot)
    {
        foreach (var (skill, level) in snapshot.Skills)
        {
            if (this._learnedSkills.Any(s => ReferenceEquals(s.Skill, skill)))
            {
                continue;
            }

            var entry = this._player.PersistenceContext.CreateNew<SkillEntry>();
            entry.Skill = skill;
            entry.Level = level;
            await this.AddLearnedSkillAsync(entry).ConfigureAwait(false);
            if (skill.MasterDefinition?.ReplacedSkill is { } replacedSkill)
            {
                await this._player.InvokeViewPlugInAsync<ISkillListViewPlugIn>(p => p.RemoveSkillAsync(replacedSkill)).ConfigureAwait(false);
            }
        }

        if (this._player.SelectedCharacter is { } character)
        {
            character.MasterLevelUpPoints = snapshot.MasterPoints;
        }

        await this._player.InvokeViewPlugInAsync<ISkillListViewPlugIn>(p => p.UpdateSkillListAsync()).ConfigureAwait(false);
        await this._player.InvokeViewPlugInAsync<IUpdateMasterSkillsPlugIn>(p => p.UpdateMasterSkillsAsync()).ConfigureAwait(false);
        await this._player.InvokeViewPlugInAsync<IUpdateMasterStatsPlugIn>(p => p.SendMasterStatsAsync()).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public bool ContainsSkill(ushort skillId)
    {
        return this._availableSkills.ContainsKey(skillId);
    }

    private static bool IsAllowed(SkillEntry skillEntry) => skillEntry.Skill is { } skill && ClassicRules.IsSkillAllowed(skill.Number);

    /// <summary>
    /// Releases what the skill entry derived from the attribute system of the character: its attributes and
    /// the cached power-ups of its magic effect (e.g. a buff value which depends on the energy). They are
    /// created again from the current attribute system when the skill is used the next time.
    /// </summary>
    /// <param name="skillEntry">The skill entry.</param>
    private static void ReleaseCharacterDependentState(SkillEntry skillEntry)
    {
        ReleaseSkillAttributes(skillEntry);
        skillEntry.PowerUps?.ForEach(p => ReleaseElement(p.BuffPowerUp));
        skillEntry.PowerUpsPvp?.ForEach(p => ReleaseElement(p.BuffPowerUp));
        ReleaseElement(skillEntry.PowerUpDuration);
        ReleaseElement(skillEntry.PowerUpDurationPvp);
        ReleaseElement(skillEntry.PowerUpChance);
        ReleaseElement(skillEntry.PowerUpChancePvp);
        skillEntry.PowerUps = null;
        skillEntry.PowerUpsPvp = null;
        skillEntry.PowerUpDuration = null;
        skillEntry.PowerUpDurationPvp = null;
        skillEntry.PowerUpChance = null;
        skillEntry.PowerUpChancePvp = null;
    }

    /// <summary>
    /// Releases the attributes of the skill, which follow the attribute system of the character.
    /// </summary>
    /// <param name="skillEntry">The skill entry.</param>
    private static void ReleaseSkillAttributes(SkillEntry skillEntry)
    {
        (skillEntry.Attributes as IDisposable)?.Dispose();
        skillEntry.Attributes = null;
    }

    /// <summary>
    /// Releases an element which <c>AttributeSystemExtensions.CreateElement</c>
    /// created for a cached power-up of a skill: it follows the attributes of the character and keeps its last value.
    /// Other elements, like constant values of the configuration, are left alone.
    /// </summary>
    /// <param name="element">The element.</param>
    private static void ReleaseElement(IElement? element)
    {
        (element as IDisposable)?.Dispose();
    }

    /// <summary>
    /// Creates the dictionary of the available skills from the learned skills of the character.
    /// A character may have the same skill in its stored skill list more than once - it's data which
    /// shouldn't exist, but it must never keep the character from entering the game. Such duplicates
    /// are removed from the character, keeping the entry with the highest level.
    /// Skills which this realm doesn't have stay stored at the character, but are not available.
    /// </summary>
    /// <returns>The dictionary of the available skills.</returns>
    private Dictionary<ushort, SkillEntry> CreateAvailableSkills()
    {
        var availableSkills = new Dictionary<ushort, SkillEntry>();
        foreach (var skillEntry in this._learnedSkills.Where(IsAllowed).ToList())
        {
            var skillId = skillEntry.Skill!.Number.ToUnsigned();
            if (availableSkills.TryAdd(skillId, skillEntry))
            {
                continue;
            }

            var previousEntry = availableSkills[skillId];
            var (keptEntry, obsoleteEntry) = skillEntry.Level > previousEntry.Level
                ? (skillEntry, previousEntry)
                : (previousEntry, skillEntry);
            availableSkills[skillId] = keptEntry;
            this._learnedSkills.Remove(obsoleteEntry);

            this._player.Logger.LogWarning(
                "Removed a duplicate learned skill '{Skill}' (number {Number}) of character '{Character}'.",
                skillEntry.Skill.Name,
                skillEntry.Skill.Number,
                this._player.SelectedCharacter?.Name);
        }

        return availableSkills;
    }

    private async ValueTask AddItemSkillAsync(Skill skill)
    {
        if (this.TryAddItemSkill(skill))
        {
            await this._player.InvokeViewPlugInAsync<ISkillListViewPlugIn>(p => p.AddSkillAsync(skill)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Adds the skill of an equipped item, without updating the view.
    /// </summary>
    /// <param name="skill">The skill of the item.</param>
    /// <returns><c>true</c>, if the skill became available by this call; otherwise, <c>false</c>.</returns>
    private bool TryAddItemSkill(Skill skill)
    {
        // If character is not selected (e.g., during disconnect cleanup), skill list doesn't need to be updated
        if (this._player.SelectedCharacter is null)
        {
            return false;
        }

        if (!ClassicRules.IsSkillAllowed(skill.Number)
            || !skill.QualifiedCharacters.Contains(this._player.SelectedCharacter.CharacterClass!))
        {
            return false;
        }

        var skillEntry = new SkillEntry
        {
            Skill = skill,
            Level = 0,
        };
        this._itemSkills.Add(skillEntry);

        // Item skills are always level 0, so it doesn't matter which one is added to the dictionary.
        if (this.ContainsSkill((ushort)skill.Number))
        {
            return false;
        }

        this._availableSkills.Add(skill.Number.ToUnsigned(), skillEntry);
        return true;
    }

    private async ValueTask AddLearnedSkillAsync(SkillEntry skill)
    {
        if (!IsAllowed(skill))
        {
            this._learnedSkills.Add(skill);
            return;
        }

        // A learned skill replaces the entry of an equipped item which grants the same skill: an item
        // skill is always level 0, while the learned one keeps its own level. The item skill entry stays
        // in the item skill list, so unequipping the item doesn't take the learned skill away.
        this._availableSkills[skill.Skill!.Number.ToUnsigned()] = skill;
        this._learnedSkills.Add(skill);

        this.CreatePassivePowerUps(skill);

        if (skill.Skill.SkillType != SkillType.PassiveBoost)
        {
            await this._player.InvokeViewPlugInAsync<ISkillListViewPlugIn>(p => p.AddSkillAsync(skill.Skill)).ConfigureAwait(false);
        }

        if (this._player.Attributes is { } attributes
            && attributes[Stats.Resets] >= 1
            && PlugIns.ResetOptions.ResetOptionsPlugIn.Get(this._player.GameContext)?.Configuration?.LearntSkillsNeedNoLevelAfterReset is true)
        {
            await this._player.SendSkillRequirementsAsync().ConfigureAwait(false);
        }
    }

    private void CreatePassivePowerUps(SkillEntry skillEntry)
    {
        if (skillEntry.Skill!.MasterDefinition is not { PassivePowerUps.Count: > 0 } masterDefinition)
        {
            return;
        }

        var skillAttributes = new PassiveSkillAttributes(skillEntry);
        this.PassivePowerUps.Add(skillAttributes);
        var refreshesWings = false;
        foreach (var powerUpDefinition in masterDefinition.PassivePowerUps)
        {
            if (powerUpDefinition is not { TargetAttribute: { } targetAttribute, Boost: not null })
            {
                this._player.Logger.LogWarning("Passive power-up {PowerUp} of skill {Skill} is incomplete and is ignored.", powerUpDefinition, skillEntry.Skill);
                continue;
            }

            var element = skillAttributes.Attributes.CreateElement(powerUpDefinition);
            this.PassivePowerUps.Add(new PowerUpWrapper(element, targetAttribute, this._player.Attributes!));
            if (targetAttribute == Stats.MasterWingDefenseBonus
                || targetAttribute == Stats.MasterWingAttackBonus
                || targetAttribute == Stats.MasterWingAbsorbBonus)
            {
                refreshesWings = true;
            }
        }

        if (refreshesWings
            && this._inventory is InventoryStorage inventoryStorage
            && inventoryStorage.GetItem(HNMO.DataModel.InventoryConstants.WingsSlot) is { } equippedWing)
        {
            inventoryStorage.RefreshEquippedItemPowerUps(equippedWing);
        }
    }

    private async ValueTask Inventory_WearingItemsChangedAsync(ItemEventArgs eventArgs)
    {
        var item = eventArgs.Item;
        if (!item.HasSkill || item.Definition?.Skill is null)
        {
            return;
        }

        if (!eventArgs.IsEquipped || item.Durability == 0.0)
        {
            await this.RemoveItemSkillAsync(item.Definition.Skill.Number.ToUnsigned()).ConfigureAwait(false);
            return;
        }

        if (!eventArgs.HasDurabilityFactorChanged)
        {
            await this.AddItemSkillAsync(item.Definition.Skill).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The attributes of a learned skill, which are the inputs of its <see cref="MasterSkillDefinition.PassivePowerUps"/>.
    /// They follow the level of the skill.
    /// </summary>
    private sealed class PassiveSkillAttributes : IDisposable
    {
        private readonly SkillEntry _skillEntry;
        private readonly SimpleElement _level;
        private readonly SimpleElement _value;

        public PassiveSkillAttributes(SkillEntry skillEntry)
        {
            this._skillEntry = skillEntry;
            this._level = new SimpleElement(skillEntry.Level, AggregateType.AddRaw);
            this._value = new SimpleElement(skillEntry.CalculateValue(), AggregateType.AddRaw);
            this.Attributes.AddElement(this._level, Stats.SkillLevel);
            this.Attributes.AddElement(this._value, Stats.MasterSkillValue);
            this._skillEntry.PropertyChanged += this.OnSkillEntryPropertyChanged;
        }

        public IAttributeSystem Attributes { get; } = new AttributeSystem([], [], []);

        public void Dispose()
        {
            this._skillEntry.PropertyChanged -= this.OnSkillEntryPropertyChanged;
        }

        private void OnSkillEntryPropertyChanged(object? sender, PropertyChangedEventArgs eventArgs)
        {
            if (eventArgs.PropertyName != nameof(SkillEntry.Level))
            {
                return;
            }

            this._level.Value = this._skillEntry.Level;
            this._value.Value = this._skillEntry.CalculateValue();
        }
    }
}
