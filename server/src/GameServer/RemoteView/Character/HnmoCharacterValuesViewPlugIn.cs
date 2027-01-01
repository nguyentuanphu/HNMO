// <copyright file="HnmoCharacterValuesViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Character;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>Sends <see cref="HnmoCharacterValues"/> (<c>F5 79</c>).</summary>
[PlugIn]
[Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.HnmoCharacterValuesViewPlugIn_Name), Description = nameof(PlugInResources.HnmoCharacterValuesViewPlugIn_Description))]
[Guid("C41D7E92-3B6A-4F58-9D07-A1E85C2F6B34")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public sealed class HnmoCharacterValuesViewPlugIn : IHnmoCharacterValuesViewPlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>Initializes a new instance of the <see cref="HnmoCharacterValuesViewPlugIn"/> class.</summary>
    /// <param name="player">The remote player.</param>
    public HnmoCharacterValuesViewPlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc />
    public async ValueTask ShowCharacterValuesAsync(CharacterValues values)
    {
        await this._player.Connection.SendHnmoCharacterValuesAsync(
            (uint)values.MinimumPhysicalDamage,
            (uint)values.MaximumPhysicalDamage,
            (uint)values.MinimumWizardryDamage,
            (uint)values.MaximumWizardryDamage,
            (uint)values.MinimumCurseDamage,
            (uint)values.MaximumCurseDamage,
            (uint)values.AttackRate,
            (uint)values.AttackRatePvp,
            (uint)values.Defense,
            (uint)values.DefenseRate,
            (uint)values.DefenseRatePvp,
            unchecked((ulong)values.MonsterKills)).ConfigureAwait(false);
    }
}
