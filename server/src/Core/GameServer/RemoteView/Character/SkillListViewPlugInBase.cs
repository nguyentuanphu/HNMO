// <copyright file="SkillListViewPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views.Character;

/// <summary>Shows the skills of a character. The client knows each one by its place in a list.</summary>
/// <param name="player">The player.</param>
/// <remarks>
/// The place of a removed skill stays empty until another skill takes it, so that the later ones keep their places.
/// Master skills aren't in the list.
/// </remarks>
public abstract class SkillListViewPlugInBase(RemotePlayer player) : ISkillListViewPlugIn
{
    private readonly Lock _lock = new();
    private readonly List<Skill?> _skills = [];

    /// <summary>Gets the player.</summary>
    protected RemotePlayer Player { get; } = player;

    /// <inheritdoc />
    public ValueTask AddSkillAsync(Skill skill)
    {
        int index;
        lock (this._lock)
        {
            index = this._skills.IndexOf(null);
            if (index is < 0 or >= byte.MaxValue)
            {
                index = this._skills.Count;
                this._skills.Add(skill);
            }
            else
            {
                this._skills[index] = skill;
            }
        }

        return this.SendAddedAsync((byte)index, (ushort)skill.Number);
    }

    /// <inheritdoc />
    public ValueTask RemoveSkillAsync(Skill skill)
    {
        int index;
        lock (this._lock)
        {
            index = this._skills.IndexOf(skill);
            if (index < 0)
            {
                return default;
            }

            this._skills[index] = null;
        }

        return this.SendRemovedAsync((byte)index, (ushort)skill.Number);
    }

    /// <inheritdoc />
    public ValueTask UpdateSkillListAsync()
    {
        ushort[] numbers;
        lock (this._lock)
        {
            this._skills.Clear();
            this._skills.AddRange((this.Player.SkillList?.Skills ?? []).Select(x => x.Skill).Where(x => x is { MasterDefinition: null }));
            numbers = [.. this._skills.Select(x => (ushort)x!.Number)];
        }

        return this.SendListAsync(numbers);
    }

    /// <inheritdoc />
    public Skill? GetSkillByIndex(byte index)
    {
        lock (this._lock)
        {
            return index < this._skills.Count ? this._skills[index] : null;
        }
    }

    /// <summary>Shows a new skill.</summary>
    /// <param name="index">Its place.</param>
    /// <param name="number">Its number.</param>
    /// <returns>A task which ends when the packet is on its way.</returns>
    protected abstract ValueTask SendAddedAsync(byte index, ushort number);

    /// <summary>Shows that a skill is gone.</summary>
    /// <param name="index">Its place.</param>
    /// <param name="number">Its number.</param>
    /// <returns>A task which ends when the packet is on its way.</returns>
    protected abstract ValueTask SendRemovedAsync(byte index, ushort number);

    /// <summary>Shows all skills. A list which doesn't fit into one packet fails, because it isn't divided.</summary>
    /// <param name="numbers">The numbers in the order of their places.</param>
    /// <returns>A task which ends when the packet is on its way.</returns>
    protected abstract ValueTask SendListAsync(ushort[] numbers);
}
