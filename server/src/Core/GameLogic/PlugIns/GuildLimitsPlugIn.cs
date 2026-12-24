// <copyright file="GuildLimitsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;

/// <summary>Limits who can found a guild, how many members it can have, and which guilds can join an alliance.</summary>
/// <remarks>
/// As long as this plug-in is active, the usual level of <see cref="Limits.IGuildRules"/> doesn't count. Unconfirmed: the members are
/// counted when somebody asks to join.
/// </remarks>
[Guid("5B8E2C41-9D37-4F6A-A2E8-61C4D07B93F5")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildLimitsPlugIn_Name), Description = nameof(PlugInResources.GuildLimitsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GuildLimitsPlugIn : IFeaturePlugIn, IGuildCreatingPlugIn, IGuildJoinRequestingPlugIn, IGuildRelationshipChangingPlugIn, ISupportCustomConfiguration<GuildLimitsConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public GuildLimitsConfiguration? Configuration { get; set; }

    private GuildLimitsConfiguration Settings => this.Configuration ??= new();

    /// <summary>Gets the level which a character needs to found a guild.</summary>
    /// <param name="context">The running game.</param>
    /// <returns>The level of the active plug-in, or else the usual one.</returns>
    public static int GetMinimumCreateLevel(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<GuildLimitsPlugIn>()?.Settings.MinimumCreateLevel ?? context.GuildRules.MinimumLevelToCreate;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new GuildLimitsConfiguration();

    /// <inheritdoc />
    public ValueTask GuildCreatingAsync(GuildCreatingArgs args)
    {
        var minimum = this.Settings.MinimumCreateLevel;
        if (!args.Cancel && minimum > 0 && !(args.Creator.Attributes?[Stats.Level] >= minimum))
        {
            args.Cancel = true;
            args.Creator.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.GuildCreationNeedsLevel, minimum));
        }

        return default;
    }

    /// <inheritdoc />
    public async ValueTask GuildJoinRequestingAsync(GuildJoinRequestingArgs args)
    {
        var maximum = this.Settings.MaximumMembers;
        if (!args.Cancel && maximum > 0 && await CountMembersAsync(args.GuildMaster).ConfigureAwait(false) >= maximum)
        {
            args.Cancel = true;
            args.Requester.Show<IGuildJoinResponsePlugIn>(x => x.ShowGuildJoinResponseAsync(GuildRequestAnswerResult.GuildFull));
        }
    }

    /// <inheritdoc />
    public async ValueTask GuildRelationshipChangingAsync(Player requester, Player target, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType, CancelEventArgs args)
    {
        var minimum = this.Settings.MinimumAllianceGuildMembers;
        if (args.Cancel || minimum <= 0 || (relationshipType, requestType) != (GuildRelationshipType.Alliance, GuildRelationshipRequestType.Join))
        {
            return;
        }

        if (await CountMembersAsync(requester).ConfigureAwait(false) < minimum || await CountMembersAsync(target).ConfigureAwait(false) < minimum)
        {
            args.Cancel = true;
            requester.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.AllianceNeedsGuildMembers, minimum));
        }
    }

    /// <summary>Counts the members of the guild of a player. Without a guild server nothing is known, so no limit is reached.</summary>
    private static async ValueTask<int?> CountMembersAsync(Player player)
        => player.GameContext is IGameServerContext { GuildServer: { } guilds } && player.GuildStatus is { } status
            ? (await guilds.GetGuildListAsync(status.GuildId).ConfigureAwait(false)).Count
            : null;
}
