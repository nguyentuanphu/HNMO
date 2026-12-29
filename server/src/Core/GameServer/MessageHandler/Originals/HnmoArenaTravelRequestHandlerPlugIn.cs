// <copyright file="HnmoArenaTravelRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles Arena travel requests (F5:52) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoArenaTravelRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoArenaTravelRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("34D38DD4-C1D1-1448-88C5-059511BF56C7")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoArenaTravelRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"ok\":false,\"inArena\":false,\"schedules\":[],\"shopItems\":[],\"message\":\"unavailable\"}";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <inheritdoc />
    public byte Key => 0x52;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 6, 6, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoArenaTravelRequestRef)packet.Span;
        var shopPlugIn = HnmoF5HandlerGuards.GetFeature<ArenaShopPlugIn>(sender);
        var hasNotices = sender.GameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<ArenaScheduleNoticesPlugIn>().Any();
        var hasRules = sender.GameContext.PlugInManager.GetActivePlugInsOf<IPlayerAttackRestrictionPlugIn>().OfType<ArenaTeamRulesPlugIn>().Any();
        var inArena = sender.GameContext.Realm == RealmKind.Arena;

        if (shopPlugIn is null && !hasNotices && !hasRules && !inArena)
        {
            await sender.InvokeViewPlugInAsync<IHnmoArenaTravelViewPlugIn>(v => v.ShowArenaTravelAsync(UnavailableJson)).ConfigureAwait(false);
            return;
        }

        var now = sender.GameContext.Clock.UtcNow;
        var schedules = ArenaScheduleNoticesPlugIn.Schedules(now)
            .Select(s => new
            {
                kind = s.Kind,
                startUtc = s.StartUtc,
                durationMinutes = s.DurationMinutes,
            })
            .ToList();

        var shopCfg = shopPlugIn?.StateOf(sender.GameContext);
        var shopItems = (shopCfg?.Items ?? [])
            .Select(i => new
            {
                key = i.Key,
                group = i.Group,
                number = i.Number,
                pricePoints = i.PricePoints,
            })
            .ToList();

        var isQuery = request.Action == 0;
        var json = JsonSerializer.Serialize(
            new
            {
                enabled = true,
                ok = isQuery,
                error = isQuery ? string.Empty : "transfer_unavailable",
                action = request.Action,
                index = request.Index,
                realm = sender.GameContext.Realm.ToString(),
                inArena,
                schedules,
                shopEnabled = shopCfg is not null,
                shopItems,
            },
            JsonOptions);

        await sender.InvokeViewPlugInAsync<IHnmoArenaTravelViewPlugIn>(v => v.ShowArenaTravelAsync(json)).ConfigureAwait(false);
    }
}
