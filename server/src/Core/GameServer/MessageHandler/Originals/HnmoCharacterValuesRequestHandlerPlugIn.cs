// <copyright file="HnmoCharacterValuesRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;

/// <summary>Handles <c>C1 F5:6F</c> requests returning a read-only live character attribute values snapshot.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoCharacterValuesRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoCharacterValuesRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00003-0000-4000-8000-000000000003")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public sealed class HnmoCharacterValuesRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Sub-code for character attribute values snapshot requests.</summary>
    public const byte SubCode = 0x6F;

    private readonly HnmoPacketRateLimiter _limiter = new(8, 2.0);

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 4, 16, this._limiter, out var sender)
            || sender.SelectedCharacter is not { } character
            || sender.Attributes is not { } attributes)
        {
            return;
        }

        var json = JsonSerializer.Serialize(new
        {
            level = (int)attributes[Stats.Level],
            masterLevel = (int)attributes[Stats.MasterLevel],
            resets = (int)attributes[Stats.Resets],
            strength = (int)attributes[Stats.TotalStrength],
            agility = (int)attributes[Stats.TotalAgility],
            vitality = (int)attributes[Stats.TotalVitality],
            energy = (int)attributes[Stats.TotalEnergy],
            leadership = (int)attributes[Stats.TotalLeadership],
            health = (int)Math.Min(int.MaxValue, attributes.GetDisplayHealthInteger(Stats.CurrentHealth)),
            maxHealth = (int)attributes[Stats.MaximumHealth],
            mana = (int)attributes[Stats.CurrentMana],
            maxMana = (int)attributes[Stats.MaximumMana],
            shield = (int)attributes[Stats.CurrentShield],
            maxShield = (int)attributes[Stats.MaximumShield],
            money = sender.Money,
            levelUpPoints = character.LevelUpPoints,
            masterLevelUpPoints = character.MasterLevelUpPoints,
        });

        await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(json, MessageType.BlueNormal)).ConfigureAwait(false);
    }
}
