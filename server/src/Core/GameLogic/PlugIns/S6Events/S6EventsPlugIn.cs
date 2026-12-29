// <copyright file="S6EventsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S6Events;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Coordinates Season 6 events: LMS, Cherry Blossom, Lucky Coin, Loren Deep, Mining, Mu Rummy, and Christmas.</summary>
[Guid("8D5A31E9-72C4-4A18-9F6B-3E2D4C5A6B71")]
[PlugIn]
[Display(Name = nameof(PlugInResources.S6EventsPlugIn_Name), Description = nameof(PlugInResources.S6EventsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class S6EventsPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<S6EventsConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly ConditionalWeakTable<Player, MuRummySession> _rummySessions = [];

    /// <summary>Gets the Last Man Standing runtime state.</summary>
    public LmsEventState Lms { get; } = new();

    /// <summary>Gets the Loren Deep runtime state.</summary>
    public LorenDeepEventState LorenDeep { get; } = new();

    /// <inheritdoc />
    public S6EventsConfiguration? Configuration { get; set; }

    /// <summary>Finds the active <see cref="S6EventsPlugIn"/> on <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The active plug-in, or <c>null</c> if disabled.</returns>
    public static S6EventsPlugIn? Find(IGameContext context)
    {
        var plugIn = new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<S6EventsPlugIn>();
        return plugIn?.Configuration is { Enabled: true } ? plugIn : null;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new S6EventsConfiguration();

    /// <summary>Opens Last Man Standing registration when enabled.</summary>
    /// <returns><c>true</c> if opened.</returns>
    public bool TryStartLmsRegistration()
        => this.Configuration is { Enabled: true, LmsEnabled: true } && this.Lms.TryOpenRegistration();

    /// <summary>Joins an active Last Man Standing registration window, verifying minimum level and optional Zen entry fee.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if joined.</returns>
    public bool TryJoinLms(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (this.Configuration is not { Enabled: true, LmsEnabled: true } cfg
            || player.SelectedCharacter is not { } character
            || !this.Lms.IsRegistering)
        {
            return false;
        }

        if (player.Attributes is not null && player.Attributes[Attributes.Stats.Level] < cfg.LmsMinLevel)
        {
            return false;
        }

        if (cfg.LmsEntryFeeZen > 0 && !player.TryRemoveMoney(cfg.LmsEntryFeeZen))
        {
            return false;
        }

        if (!this.Lms.TryJoin(character.Id, character.Name))
        {
            if (cfg.LmsEntryFeeZen > 0)
            {
                player.TryAddMoney(cfg.LmsEntryFeeZen);
            }

            return false;
        }

        return true;
    }

    /// <summary>Starts Last Man Standing once minimum players joined.</summary>
    /// <returns><c>true</c> if started.</returns>
    public bool TryStartLms()
        => this.Configuration is { Enabled: true, LmsEnabled: true } cfg && this.Lms.TryStart(cfg.LmsMinPlayers);

    /// <summary>Starts Loren Deep using configured assault/raid weights.</summary>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="random">Optional random source.</param>
    /// <returns><c>true</c> if started.</returns>
    public bool TryStartLorenDeep(DateTime utcNow, IRandomizer? random = null)
        => this.Configuration is { Enabled: true, LorenDeepEnabled: true } cfg
            && this.LorenDeep.TryStart(
                utcNow,
                TimeSpan.FromMinutes(Math.Max(1, cfg.LorenDeepDurationMinutes)),
                cfg.LorenDeepCommonAssaultWeight,
                cfg.LorenDeepSpecialRaidWeight,
                random ?? Rand.GetRandomizer());

    /// <summary>Determines whether <paramref name="utcNow"/> falls inside the configured Christmas date window (<c>MM-dd</c>).</summary>
    public bool IsXMasWindowActive(DateTime utcNow)
    {
        var cfg = this.Configuration ?? new S6EventsConfiguration();
        if (!cfg.XMasEnabled)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(cfg.XMasFirstDay) && string.IsNullOrWhiteSpace(cfg.XMasLastDay))
        {
            return true;
        }

        var tz = BonusEventsPlugIn.ResolveTimeZone(cfg.TimeZone);
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow.ToUniversalTime(), DateTimeKind.Utc), tz);
        var mmdd = (local.Month * 100) + local.Day;

        if (!TryParseMonthDay(cfg.XMasFirstDay, out var first) || !TryParseMonthDay(cfg.XMasLastDay, out var last))
        {
            return true;
        }

        return first <= last ? (mmdd >= first && mmdd <= last) : (mmdd >= first || mmdd <= last);
    }

    /// <summary>Handles a client Mu Rummy command (<c>F5 6C</c>) and pushes <c>HnmoMuRummyState</c> (<c>F5 6D</c>).</summary>
    public async ValueTask HandleMuRummyAsync(Player player, string json)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cfg = this.Configuration ?? new S6EventsConfiguration();
        var session = this._rummySessions.GetValue(player, _ => new());

        JsonObject? cmd;
        try
        {
            cmd = JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject;
        }
        catch (JsonException)
        {
            cmd = null;
        }

        var action = (cmd?["action"]?.GetValue<string>() ?? "status").Trim().ToLowerInvariant();
        var ok = true;
        var error = string.Empty;
        var message = string.Empty;
        var reward = string.Empty;

        if (!cfg.Enabled || !cfg.MuRummyEnabled)
        {
            ok = false;
            error = "disabled";
            message = "Mu Rummy is disabled.";
        }
        else
        {
            switch (action)
            {
                case "status":
                    break;

                case "start":
                    session.Start(Rand.GetRandomizer());
                    message = "Mu Rummy started.";
                    break;

                case "match":
                    var slots = (cmd?["slots"] as JsonArray)?
                        .Select(n => n?.GetValue<int>() ?? -1)
                        .ToArray() ?? [];
                    if (!session.TryMatch(slots, out var pts, out error))
                    {
                        ok = false;
                        message = "Invalid meld.";
                    }
                    else
                    {
                        message = $"Matched +{pts} points.";
                    }

                    break;

                case "throw":
                    var slot = (cmd?["slots"] as JsonArray)?.FirstOrDefault()?.GetValue<int>() ?? -1;
                    if (!session.TryThrow(slot, out error))
                    {
                        ok = false;
                        message = "Cannot discard.";
                    }

                    break;

                case "finish":
                    if (!session.Active)
                    {
                        ok = false;
                        error = "notActive";
                    }
                    else
                    {
                        reward = session.Score >= cfg.MuRummyRewardScoreSecond
                            ? "second"
                            : session.Score >= cfg.MuRummyRewardScoreFirst ? "first" : "none";
                        session.Active = false;
                        session.Rev++;
                        message = $"Finished with {session.Score} points ({reward}).";
                    }

                    break;

                default:
                    ok = false;
                    error = "unknownAction";
                    break;
            }
        }

        var payload = new
        {
            action,
            ok,
            enabled = cfg.Enabled && cfg.MuRummyEnabled,
            error,
            message,
            pieces = 0,
            requiredPieces = cfg.MuRummyRequiredPieces,
            decks = 0,
            active = session.Active,
            rev = session.Rev,
            score = session.Score,
            deckLeft = session.Deck.Count,
            rewardScoreFirst = cfg.MuRummyRewardScoreFirst,
            rewardScoreSecond = cfg.MuRummyRewardScoreSecond,
            hand = session.Hand.Select(c => c is { } card ? new { color = card.Color, number = card.Number } : new { color = 0, number = 0 }),
            reward,
        };

        var responseJson = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoS9ServerFeaturesViewPlugIn>(v => v.ShowMuRummyStateAsync(responseJson)).ConfigureAwait(false);
    }

    /// <summary>Repairs a Pandora Pick (<c>0:41</c>) in inventory using <c>14:13</c> (+4) or <c>12:30</c> (+40/+80/+120).</summary>
    public async ValueTask<(bool Success, string Message)> TryRepairPandoraPickAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cfg = this.Configuration ?? new S6EventsConfiguration();
        if (!cfg.Enabled || !cfg.MiningEnabled || player.Inventory is null)
        {
            return (false, "Mining repair is disabled.");
        }

        var pick = player.Inventory.Items.FirstOrDefault(i => i.Definition is { Group: 0, Number: 41 });
        if (pick is null)
        {
            return (false, "Pandora Pick not found in inventory.");
        }

        var maxDur = (byte)Math.Clamp(cfg.MiningRepairMaxDurability, 1, 255);
        if (pick.Durability >= maxDur)
        {
            return (false, "Pandora Pick is already at maximum durability.");
        }

        var bundle = player.Inventory.Items.FirstOrDefault(i => i.Definition is { Group: 12, Number: 30 });
        if (bundle is not null)
        {
            var restore = bundle.Level switch
            {
                0 => 40,
                1 => 80,
                _ => 120,
            };
            if (!await ConsumeOnePieceAsync(player, bundle).ConfigureAwait(false))
            {
                return (false, "Could not consume Bless bundle.");
            }

            pick.Durability = (byte)Math.Min(maxDur, pick.Durability + restore);
            return (true, $"Repaired Pandora Pick (+{restore}).");
        }

        var bless = player.Inventory.Items.FirstOrDefault(i => i.Definition is { Group: 14, Number: 13 });
        if (bless is not null)
        {
            if (!await ConsumeOnePieceAsync(player, bless).ConfigureAwait(false))
            {
                return (false, "Could not consume Jewel of Bless.");
            }

            pick.Durability = (byte)Math.Min(maxDur, pick.Durability + 4);
            return (true, "Repaired Pandora Pick (+4).");
        }

        return (false, "Need Jewel of Bless or Bless bundle to repair.");
    }

    private static async ValueTask<bool> ConsumeOnePieceAsync(Player player, Item item)
    {
        if (player.Inventory is not { } inventory)
        {
            return false;
        }

        if (item.IsStackable() && item.Durability > 1)
        {
            lock (inventory.ItemStorage)
            {
                item.Durability -= 1;
            }

            player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(item, true));
            return true;
        }

        var slot = item.ItemSlot;
        if (!await inventory.RemoveItemAsync(item).ConfigureAwait(false))
        {
            return false;
        }

        await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
        return true;
    }

    private static bool TryParseMonthDay(string? raw, out int mmdd)
    {
        mmdd = 0;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var parts = raw.Trim().Split('-');
        if (parts.Length == 2
            && int.TryParse(parts[0], CultureInfo.InvariantCulture, out var m)
            && int.TryParse(parts[1], CultureInfo.InvariantCulture, out var d)
            && m is >= 1 and <= 12
            && d is >= 1 and <= 31)
        {
            mmdd = (m * 100) + d;
            return true;
        }

        return false;
    }
}
