// <copyright file="GensRelationshipRulesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;

/// <summary>Keeps the two gens apart in parties, guilds and alliances.</summary>
/// <remarks>
/// Guilds only care about the gens if <see cref="GensConfiguration.GuildRequiresGens"/> is set, and alliances only if
/// <see cref="GensConfiguration.AllianceRequiresSameGens"/> is. Hostile guilds can always belong to different gens.
/// </remarks>
[Guid("F2A6C83D-1B79-4E54-9C0E-7D5B3A8F1E29")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GensRelationshipRulesPlugIn_Name), Description = nameof(PlugInResources.GensRelationshipRulesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GensRelationshipRulesPlugIn : IPartyRequestingPlugIn, IGuildCreatingPlugIn, IGuildJoinRequestingPlugIn, IGuildRelationshipChangingPlugIn
{
    /// <inheritdoc />
    public ValueTask PartyRequestingAsync(PartyRequestingArgs args)
    {
        if (args.Cancel || GensRegister.GetSettings(args.Requester.GameContext) is not { } settings)
        {
            return default;
        }

        if (!settings.AllowPartyInBattleZone && (IsInBattleZone(args.Requester) || IsInBattleZone(args.Receiver)))
        {
            args.Cancel = true;
            TellBoth(() => PlayerMessage.GensNoPartyInBattleZone);
        }
        else if (!settings.AllowPartyWithOtherGens && (args.Requester.Party?.PartyList ?? [args.Requester]).Any(x => GensRegister.AreRivals(x, args.Receiver)))
        {
            args.Cancel = true;
            TellBoth(() => PlayerMessage.GensNoPartyWithOtherGens);
        }
        else
        {
            // They can be in one party. Somebody without a gens can be in any.
        }

        return default;

        void TellBoth(Func<string> make)
        {
            args.Requester.ShowMessage(make);
            args.Receiver.ShowMessage(make);
        }

        bool IsInBattleZone(Player player) => player.CurrentMap is { } map && settings.IsBattleZone(map.Definition.Number);
    }

    /// <inheritdoc />
    public ValueTask GuildCreatingAsync(GuildCreatingArgs args)
    {
        if (!args.Cancel && IsGuildLimited(args.Creator) && GensRegister.GetGens(args.Creator) == GensType.None)
        {
            args.Cancel = true;
            args.Creator.ShowMessage(() => PlayerMessage.GensRequiredToCreateGuild);
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask GuildJoinRequestingAsync(GuildJoinRequestingArgs args)
    {
        if (args.Cancel || !IsGuildLimited(args.Requester))
        {
            return default;
        }

        GuildRequestAnswerResult? refusal = (GensRegister.GetGens(args.GuildMaster), GensRegister.GetGens(args.Requester)) switch
        {
            (GensType.None, _) => GuildRequestAnswerResult.GuildMasterNotInGens,
            (_, GensType.None) => GuildRequestAnswerResult.NotInGensOfGuildMaster,
            var (master, requester) when master != requester => GuildRequestAnswerResult.GuildMasterInDifferentGens,
            _ => null,
        };
        if (refusal is { } result)
        {
            args.Cancel = true;
            args.Requester.Show<IGuildJoinResponsePlugIn>(x => x.ShowGuildJoinResponseAsync(result));
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask GuildRelationshipChangingAsync(Player requester, Player target, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType, CancelEventArgs args)
    {
        if (args.Cancel || GensRegister.GetSettings(requester.GameContext) is not { AllianceRequiresSameGens: true } || (relationshipType, requestType) != (GuildRelationshipType.Alliance, GuildRelationshipRequestType.Join))
        {
            return default;
        }

        GuildRelationshipChangeResultType? refusal = (GensRegister.GetGens(requester), GensRegister.GetGens(target)) switch
        {
            (GensType.None, _) => GuildRelationshipChangeResultType.AllianceMasterNotInGens,
            (_, GensType.None) => GuildRelationshipChangeResultType.GuildMasterNotInGens,
            var (first, second) when first != second => GuildRelationshipChangeResultType.DifferentGens,
            _ => null,
        };
        if (refusal is { } result)
        {
            args.Cancel = true;
            requester.Show<IGuildRelationshipChangeResultPlugIn>(x => x.ShowResultAsync(relationshipType, requestType, result, target.Id));
        }

        return default;
    }

    private static bool IsGuildLimited(Player player) => GensRegister.GetSettings(player.GameContext) is { GuildRequiresGens: true };
}
