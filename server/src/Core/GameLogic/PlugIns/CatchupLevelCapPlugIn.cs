// <copyright file="CatchupLevelCapPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Resets;

/// <summary>Raises daily level cap or daily reset cap each day after the first player reaches the threshold.</summary>
[Guid("6c9d8b41-3e7f-4d2a-b8a0-7e4c9a1b5d20")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CatchupLevelCapPlugIn_Name), Description = nameof(PlugInResources.CatchupLevelCapPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class CatchupLevelCapPlugIn
    : IFeaturePlugIn,
      IPeriodicTaskPlugIn,
      ICharacterLevelUpPlugIn,
      ISupportCustomConfiguration<CatchupLevelCapConfiguration>,
      ISupportDefaultCustomConfiguration,
      IDisabledByDefault
{
    private const string SectionKey = "catchupCap";

    /// <inheritdoc />
    public CatchupLevelCapConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the state store adapter.</summary>
    internal IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new CatchupLevelCapConfiguration();

    /// <inheritdoc />
    public void ForceStart()
    {
    }

    /// <inheritdoc />
    public ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var settings = this.Configuration ??= new();
        var (day, _) = GetCapDay(gameContext.Clock.UtcNow, settings);
        if (settings.ResetCapEnabled && settings.TriggerResets == 0)
        {
            this.StateStore.Update<CatchupState>(settings.FileName, SectionKey, current =>
            {
                var next = current ?? new();
                if (!next.ResetTriggered)
                {
                    next.ResetTriggered = true;
                    next.ResetTriggerDay = day.ToString("yyyy-MM-dd");
                }

                return next;
            });
        }

        var state = this.StateStore.Read<CatchupState>(settings.FileName, SectionKey) ?? new();
        if (settings.LevelCapEnabled)
        {
            gameContext.EffectiveMaximumLevel = this.ComputeTodayLevelCap(settings, state, day);
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask CharacterLeveledUpAsync(Player player)
    {
        var settings = this.Configuration ??= new();
        if (!settings.LevelCapEnabled || player.Attributes is not { } attributes)
        {
            return default;
        }

        var level = (int)attributes[Stats.Level];
        var initialCap = Math.Clamp(settings.InitialLevelCap, 1, 1000);
        if (level < initialCap)
        {
            return default;
        }

        var (day, _) = GetCapDay(player.GameContext.Clock.UtcNow, settings);
        var announced = false;
        this.StateStore.Update<CatchupState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            if (!next.LevelTriggered)
            {
                next.LevelTriggered = true;
                next.LevelTriggerDay = day.ToString("yyyy-MM-dd");
                next.LevelFirstPlayer = player.Name;
                announced = settings.AnnounceInGame;
            }

            return next;
        });

        if (announced)
        {
            return new ValueTask(AnnounceAsync(player.GameContext, $"{player.Name} reached level {initialCap} and unlocked daily level cap progression!"));
        }

        return default;
    }

    /// <summary>Builds the JSON payload sent via <c>HnmoCatchupCapState</c> (<c>C2 F5:3D</c>).</summary>
    /// <param name="context">The game context.</param>
    /// <returns>Serialized ASCII JSON payload.</returns>
    public string BuildStateJson(IGameContext context)
    {
        var settings = this.Configuration ??= new();
        var state = this.StateStore.Read<CatchupState>(settings.FileName, SectionKey) ?? new();
        var now = context.Clock.UtcNow;
        var (day, nextDayUtc) = GetCapDay(now, settings);
        var enabled = settings.LevelCapEnabled || settings.ResetCapEnabled;

        return JsonSerializer.Serialize(new
        {
            v = 1,
            enabled,
            now = new DateTimeOffset(DateTime.SpecifyKind(now, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            nextDayAt = new DateTimeOffset(DateTime.SpecifyKind(nextDayUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            levelCap = new
            {
                enabled = settings.LevelCapEnabled,
                todayCap = this.ComputeTodayLevelCap(settings, state, day),
                initialCap = settings.InitialLevelCap,
                hardMax = settings.HardMaxLevelCap,
                perDay = settings.LevelsPerDay,
                triggered = state.LevelTriggered,
                firstPlayer = state.LevelFirstPlayer,
            },
            resetCap = new
            {
                enabled = settings.ResetCapEnabled,
                todayDailyLimit = this.ComputeTodayResetLimit(settings, state, day),
                initialDailyLimit = settings.InitialDailyResets,
                perDay = settings.DailyResetsPerDay,
                hardMax = settings.HardMaxDailyResets,
                triggerResets = settings.TriggerResets,
                triggered = state.ResetTriggered,
                firstPlayer = state.ResetFirstPlayer,
            },
        });
    }

    /// <summary>Gets the active level cap for <paramref name="context"/>, or <c>null</c> if inactive/disabled.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The effective maximum level override.</returns>
    internal static int? GetEffectiveMaxLevel(IGameContext context)
    {
        if (new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<CatchupLevelCapPlugIn>() is not { } plugin)
        {
            return null;
        }

        var settings = plugin.Configuration ??= new();
        if (!settings.LevelCapEnabled)
        {
            return null;
        }

        var state = plugin.StateStore.Read<CatchupState>(settings.FileName, SectionKey) ?? new();
        var (day, _) = GetCapDay(context.Clock.UtcNow, settings);
        return plugin.ComputeTodayLevelCap(settings, state, day);
    }

    /// <summary>Checks daily reset cap before reset and updates reset cap trigger/counts when allowed.</summary>
    /// <param name="player">The player attempting reset.</param>
    /// <returns><c>true</c> if the daily reset cap blocked the reset; <c>false</c> to proceed with normal reset.</returns>
    internal static bool ShouldBlockReset(Player player)
    {
        if (new FeaturePlugInContainer(player.GameContext.PlugInManager).GetPlugIn<CatchupLevelCapPlugIn>() is not { } plugin)
        {
            return false;
        }

        var settings = plugin.Configuration ??= new();
        if (!settings.ResetCapEnabled || player.SelectedCharacter is not { } character)
        {
            return false;
        }

        var (day, _) = GetCapDay(player.GameContext.Clock.UtcNow, settings);
        var state = plugin.StateStore.Read<CatchupState>(settings.FileName, SectionKey) ?? new();
        var dayKey = day.ToString("yyyy-MM-dd");
        var limit = plugin.ComputeTodayResetLimit(settings, state, day);
        var charKey = GetCharKey(character);
        var usedToday = string.Equals(state.DailyResetDay, dayKey, StringComparison.Ordinal)
            && state.DailyResetsByCharacter.TryGetValue(charKey, out var count)
            ? count
            : 0;

        if (usedToday >= limit)
        {
            player.ShowMessage(() => player.GetText(
                $"Daily reset limit reached ({usedToday}/{limit}).",
                $"Đã đạt giới hạn reset trong ngày ({usedToday}/{limit})."));
            return true;
        }

        return false;
    }

    /// <summary>Records a completed reset for daily reset cap tracking and leader trigger checks.</summary>
    /// <param name="player">The player who reset.</param>
    /// <param name="newResetCount">The character's new total resets.</param>
    internal static void RecordResetCompleted(Player player, int newResetCount)
    {
        if (new FeaturePlugInContainer(player.GameContext.PlugInManager).GetPlugIn<CatchupLevelCapPlugIn>() is not { } plugin)
        {
            return;
        }

        var settings = plugin.Configuration ??= new();
        if (!settings.ResetCapEnabled || player.SelectedCharacter is not { } character)
        {
            return;
        }

        var (day, _) = GetCapDay(player.GameContext.Clock.UtcNow, settings);
        var dayKey = day.ToString("yyyy-MM-dd");
        var charKey = GetCharKey(character);
        var triggerAnnounced = false;

        plugin.StateStore.Update<CatchupState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            if (!string.Equals(next.DailyResetDay, dayKey, StringComparison.Ordinal))
            {
                next.DailyResetDay = dayKey;
                next.DailyResetsByCharacter.Clear();
            }

            next.DailyResetsByCharacter.TryGetValue(charKey, out var used);
            next.DailyResetsByCharacter[charKey] = used + 1;

            if (!next.ResetTriggered && (settings.TriggerResets == 0 || newResetCount >= settings.TriggerResets))
            {
                next.ResetTriggered = true;
                next.ResetTriggerDay = dayKey;
                next.ResetFirstPlayer = settings.TriggerResets == 0 ? null : player.Name;
                triggerAnnounced = settings.AnnounceInGame && next.ResetFirstPlayer is not null;
            }

            return next;
        });

        if (triggerAnnounced)
        {
            _ = AnnounceAsync(player.GameContext, $"{player.Name} unlocked daily reset cap progression!");
        }
    }

    private static async Task AnnounceAsync(IGameContext context, string message)
    {
        foreach (var player in await context.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.SelectedCharacter is not null)
            {
                player.ShowMessage(() => message);
            }
        }
    }

    private static string GetCharKey(Character character)
        => character.Id != Guid.Empty ? character.Id.ToString("N") : character.Name;

    private static (DateOnly Day, DateTime NextDayUtc) GetCapDay(DateTime utcNow, CatchupLevelCapConfiguration settings)
    {
        var tz = ResolveTimeZone(settings.TimeZone);
        var startHour = Math.Clamp(settings.DayStartHour, 0, 23);
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), tz);
        var shifted = localNow.AddHours(-startHour);
        var day = DateOnly.FromDateTime(shifted);
        var nextShiftedLocal = day.AddDays(1).ToDateTime(new TimeOnly(startHour, 0));
        var nextLocalUnspecified = DateTime.SpecifyKind(nextShiftedLocal, DateTimeKind.Unspecified);
        if (tz.IsInvalidTime(nextLocalUnspecified))
        {
            nextLocalUnspecified = nextLocalUnspecified.AddHours(1);
        }

        var nextUtc = TimeZoneInfo.ConvertTimeToUtc(nextLocalUnspecified, tz);
        return (day, nextUtc);
    }

    private static TimeZoneInfo ResolveTimeZone(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.Utc;
    }

    private int ComputeTodayLevelCap(CatchupLevelCapConfiguration settings, CatchupState state, DateOnly today)
    {
        var initial = Math.Clamp(settings.InitialLevelCap, 1, 1000);
        var hardMax = Math.Clamp(settings.HardMaxLevelCap, initial, 1000);
        if (!state.LevelTriggered || !DateOnly.TryParseExact(state.LevelTriggerDay, "yyyy-MM-dd", out var triggerDay))
        {
            return initial;
        }

        var days = Math.Max(0, today.DayNumber - triggerDay.DayNumber);
        return (int)Math.Min((long)hardMax, initial + ((long)days * Math.Max(0, settings.LevelsPerDay)));
    }

    private int ComputeTodayResetLimit(CatchupLevelCapConfiguration settings, CatchupState state, DateOnly today)
    {
        var initial = Math.Max(0, settings.InitialDailyResets);
        var triggered = state.ResetTriggered || settings.TriggerResets == 0;
        var days = triggered && DateOnly.TryParseExact(state.ResetTriggerDay, "yyyy-MM-dd", out var triggerDay)
            ? Math.Max(0, today.DayNumber - triggerDay.DayNumber)
            : 0;
        var value = initial + ((long)days * Math.Max(0, settings.DailyResetsPerDay));
        if (settings.HardMaxDailyResets > 0)
        {
            value = Math.Min(value, settings.HardMaxDailyResets);
        }

        return (int)Math.Min(value, int.MaxValue);
    }

    private sealed class CatchupState
    {
        public bool LevelTriggered { get; set; }

        public string? LevelTriggerDay { get; set; }

        public string? LevelFirstPlayer { get; set; }

        public bool ResetTriggered { get; set; }

        public string? ResetTriggerDay { get; set; }

        public string? ResetFirstPlayer { get; set; }

        public string? DailyResetDay { get; set; }

        public Dictionary<string, int> DailyResetsByCharacter { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
