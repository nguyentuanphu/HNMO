// <copyright file="SkillList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Views.Character;
using Microsoft.Extensions.Logging;

/// <summary>The skills of a character in the world.</summary>
/// <remarks>
/// Unconfirmed: a worn item gives its skill whatever the skill says about classes, and also when it's broken. The client isn't told
/// about master skills here, because its list has none. A master skill without an effect has the one of the skill which it replaces.
/// </remarks>
public sealed class SkillList : ISkillList, IDisposable
{
    /// <summary>The spec of the requests has the same limit for replaced skills.</summary>
    private const int MaximumReplacedSkills = 10;

    private readonly Lock _lock = new();
    private readonly Player _player;
    private readonly Character _character;
    private readonly ItemAwareAttributeSystem _attributes;
    private readonly IInventoryStorage _inventory;
    private readonly Dictionary<SkillEntry, PassiveSkill> _passiveSkills = new(ReferenceEqualityComparer.Instance);
    private readonly List<SkillEntry> _learned;
    private List<SkillEntry> _ofItems = [];
    private volatile IReadOnlyList<SkillEntry> _skills = [];
    private bool _isDisposed;

    /// <summary>Initializes a new instance of the <see cref="SkillList"/> class.</summary>
    /// <param name="player">The player.</param>
    /// <param name="character">The character.</param>
    /// <param name="attributes">The attributes of the character.</param>
    /// <param name="inventory">The inventory with the worn items.</param>
    internal SkillList(Player player, Character character, ItemAwareAttributeSystem attributes, IInventoryStorage inventory)
    {
        this._player = player;
        this._character = character;
        this._attributes = attributes;
        this._inventory = inventory;
        this._learned = [.. character.LearnedSkills.Where(x => x.Skill is not null)];
        foreach (var skill in this._learned)
        {
            this.AddPassive(skill);
        }

        inventory.EquippedItemsChanged += this.OnEquippedItemsChanged;
        this.UpdateSkillsOfItems(false);
    }

    /// <inheritdoc />
    public IReadOnlyList<SkillEntry> Skills => this._skills;

    /// <inheritdoc />
    public SkillEntry? GetSkill(ushort skillId) => this._skills.FirstOrDefault(x => x.Skill!.Number == skillId);

    /// <inheritdoc />
    public bool ContainsSkill(ushort skillId) => this.GetSkill(skillId) is not null;

    /// <inheritdoc />
    public SkillEntry Learn(Skill skill, int level = 0)
    {
        SkillEntry result;
        bool isNew;
        lock (this._lock)
        {
            if (this._learned.Find(x => x.Skill!.Number == skill.Number) is { } known)
            {
                return known;
            }

            result = this._player.PersistenceContext.CreateNew<SkillEntry>();
            (result.Skill, result.Level) = (skill, level);
            this._character.LearnedSkills.Add(result);
            this._learned.Add(result);
            isNew = !this.ContainsSkill((ushort)skill.Number);
            this.Update();
            if (!this._isDisposed)
            {
                this.AddPassive(result);
            }
        }

        if (isNew && skill.MasterDefinition is null)
        {
            this._player.Show<ISkillListViewPlugIn>(x => x.AddSkillAsync(skill));
        }

        return result;
    }

    /// <inheritdoc />
    public IReadOnlyList<SkillEntry> GetWithReplaced(SkillEntry skill)
    {
        var result = new List<SkillEntry> { skill };
        var replaced = skill.Skill?.MasterDefinition?.ReplacedSkill;
        for (var i = 0; i < MaximumReplacedSkills && replaced is not null; i++)
        {
            if (this.GetSkill((ushort)replaced.Number) is { } entry && !result.Contains(entry))
            {
                result.Add(entry);
            }

            replaced = replaced.MasterDefinition?.ReplacedSkill;
        }

        return result;
    }

    /// <inheritdoc />
    public AttackSkill GetAttackSkill(SkillEntry skill)
    {
        var definition = skill.Skill ?? throw new ArgumentException("The entry has no skill.", nameof(skill));
        var known = this.GetWithReplaced(skill);
        var result = definition.ToAttackSkill();
        var skillAttributes = SkillAttributeSystem.Create(definition, known, this._attributes);
        var effectEntry = known.FirstOrDefault(x => x.Skill?.MasterDefinition?.TargetAttribute == Stats.MasterSkillEffectValue);
        var masterEffectValue = effectEntry is not null ? effectEntry.CalculateValue() : 0f;
        return result with
        {
            SkillNumber = definition.Number,
            Effect = result.Effect ?? known.Select(x => x.Skill!.MagicEffectDef).FirstOrDefault(x => x is not null),
            MasterValues = [.. known.Where(x => x.Skill!.MasterDefinition is { TargetAttribute: null }).Select(x => x.CalculateValue())],
            MasterEffectValue = masterEffectValue,
            ReplacedSkillChain = [.. known.Select(x => x.Skill!.Number)],
            Attributes = skillAttributes,
        };
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this._inventory.EquippedItemsChanged -= this.OnEquippedItemsChanged;
        lock (this._lock)
        {
            this._isDisposed = true;
            foreach (var skill in this._passiveSkills.Values)
            {
                skill.Dispose();
            }

            this._passiveSkills.Clear();
        }
    }

    /// <summary>Removes all learned master skills from the character and disposes their passive effects.</summary>
    /// <returns>The removed master skill entries with their levels.</returns>
    internal IReadOnlyList<(Skill Skill, int Level)> RemoveLearnedMasterSkills()
    {
        var removed = new List<(Skill Skill, int Level)>();
        lock (this._lock)
        {
            var masters = this._learned.Where(e => e.Skill?.MasterDefinition is not null).ToList();
            foreach (var entry in masters)
            {
                this._learned.Remove(entry);
                this._character.LearnedSkills.Remove(entry);
                if (this._passiveSkills.Remove(entry, out var passive))
                {
                    passive.Dispose();
                }

                if (entry.Skill is { } def)
                {
                    removed.Add((def, entry.Level));
                }
            }

            if (removed.Count > 0)
            {
                this.Update();
            }
        }

        return removed;
    }

    /// <summary>Removes a single learned skill by its number when present.</summary>
    /// <param name="skillNumber">The skill number.</param>
    /// <returns><c>true</c> if removed.</returns>
    internal bool ForgetLearnedSkill(short skillNumber)
    {
        Skill? removedDef = null;
        lock (this._lock)
        {
            var entry = this._learned.FirstOrDefault(e => e.Skill?.Number == skillNumber);
            if (entry is null)
            {
                return false;
            }

            removedDef = entry.Skill;
            this._learned.Remove(entry);
            this._character.LearnedSkills.Remove(entry);
            if (this._passiveSkills.Remove(entry, out var passive))
            {
                passive.Dispose();
            }

            this.Update();
        }

        if (removedDef is not null && removedDef.MasterDefinition is null)
        {
            this._player.Show<ISkillListViewPlugIn>(x => x.RemoveSkillAsync(removedDef));
        }

        return true;
    }

    private void OnEquippedItemsChanged(object? sender, EquippedItemsChangedEventArgs e) => this.UpdateSkillsOfItems(true);

    private void UpdateSkillsOfItems(bool isShown)
    {
        lock (this._lock)
        {
            if (this._isDisposed)
            {
                return;
            }

            // What is worn now counts, because the notice of an older change can come later than the one of a newer change.
            var characterClass = this._character.CharacterClass;
            var given = this._inventory.EquippedItems
                .Where(x => x.HasSkill)
                .Select(x => x.Definition?.Skill)
                .OfType<Skill>()
                .Where(x => characterClass is null || x.QualifiedCharacters.Count == 0 || x.QualifiedCharacters.Contains(characterClass))
                .DistinctBy(x => x.Number)
                .ToList();
            var before = this._skills;
            this._ofItems = given.ConvertAll(x => this._ofItems.Find(entry => entry.Skill == x) ?? new SkillEntry { Skill = x });
            this.Update();
            if (!isShown)
            {
                return;
            }

            // The list follows the lock, so that the client never gets an older change after a newer one.
            foreach (var old in before.Except(this._skills).Select(x => x.Skill!).ToList())
            {
                this._player.Show<ISkillListViewPlugIn>(x => x.RemoveSkillAsync(old));
            }

            foreach (var added in this._skills.Except(before).Select(x => x.Skill!).ToList())
            {
                this._player.Show<ISkillListViewPlugIn>(x => x.AddSkillAsync(added));
            }
        }
    }

    private void Update() => this._skills = [.. this._learned.Concat(this._ofItems).DistinctBy(x => x.Skill!.Number)];

    private void AddPassive(SkillEntry skill)
    {
        if (skill.Skill is { MasterDefinition: { } definition }
            && (skill.Skill.SkillType == SkillType.PassiveBoost || definition.PassivePowerUps.Count > 0))
        {
            try
            {
                this._passiveSkills.Add(skill, new(skill, definition, this._attributes));
            }
#pragma warning disable CA1031 // A mistake in the configuration of a skill must not lock out the character.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                this._player.Logger.LogError(ex, "The passive skill {Skill} has no effect.", skill.Skill.Number);
            }
        }
    }
}
