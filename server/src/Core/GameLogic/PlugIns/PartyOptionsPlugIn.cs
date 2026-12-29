// <copyright file="PartyOptionsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Manages password-protected parties and hunting-spot party listings.</summary>
[Guid("8f5a1c32-6d04-4b9e-8a11-9d2c4e7f108a")]
[PlugIn]
[Display(Name = nameof(PlugInResources.PartyOptionsPlugIn_Name), Description = nameof(PlugInResources.PartyOptionsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class PartyOptionsPlugIn : IFeaturePlugIn, IPlayerStateChangedPlugIn, ISupportCustomConfiguration<PartyOptionsConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private const string SectionKey = "partyOptions";

    /// <inheritdoc />
    public PartyOptionsConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the persistent state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new PartyOptionsConfiguration();

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
        => previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld
            ? this.SendStateAsync(player, requested: false)
            : default;

    /// <summary>Sets or clears a party password for <paramref name="player"/> (solo or current party leader).</summary>
    /// <param name="player">The player.</param>
    /// <param name="password">The password, or <c>null</c>/empty to clear.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> SetPasswordAsync(Player player, string? password)
    {
        var settings = this.Configuration ??= new();
        if (!settings.AllowPasswordJoin)
        {
            var disabled = player.GetText("Password-protected parties are disabled.", "Tính năng mật khẩu tổ đội đang tắt.");
            await this.SendStateAsync(player, requested: true, success: false, disabled).ConfigureAwait(false);
            return (false, disabled);
        }

        if (player.SelectedCharacter is not { } character)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        if (player.Party is { } party && party.PartyMaster != player)
        {
            var notMaster = player.GetText("Only the party leader can change the party password.", "Chỉ chủ tổ đội mới đổi được mật khẩu.");
            await this.SendStateAsync(player, requested: true, success: false, notMaster).ConfigureAwait(false);
            return (false, notMaster);
        }

        var normalized = password?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(normalized))
        {
            this.StateStore.Update<PartyOptionsState>(settings.FileName, SectionKey, current =>
            {
                var next = current ?? new();
                next.PasswordsByLeader.Remove(character.Name);
                if (next.SpotsByLeader.TryGetValue(character.Name, out var existing))
                {
                    existing.HasPassword = false;
                }

                return next;
            });

            var cleared = player.GetText("Party password cleared.", "Đã tắt mật khẩu tổ đội.");
            await this.SendStateAsync(player, requested: true, success: true, cleared).ConfigureAwait(false);
            return (true, cleared);
        }

        var maxLen = Math.Clamp(settings.MaxPasswordLength, 1, 64);
        if (normalized.Length > maxLen)
        {
            var tooLong = player.GetText($"Party password cannot exceed {maxLen} characters.", $"Mật khẩu tổ đội tối đa {maxLen} ký tự.");
            await this.SendStateAsync(player, requested: true, success: false, tooLong).ConfigureAwait(false);
            return (false, tooLong);
        }

        this.StateStore.Update<PartyOptionsState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            next.PasswordsByLeader[character.Name] = normalized;
            if (next.SpotsByLeader.TryGetValue(character.Name, out var existing))
            {
                existing.HasPassword = true;
            }

            return next;
        });

        var setMsg = player.GetText($"Party password set for leader {character.Name}.", $"Đã đặt mật khẩu tổ đội cho {character.Name}.");
        await this.SendStateAsync(player, requested: true, success: true, setMsg).ConfigureAwait(false);
        return (true, setMsg);
    }

    /// <summary>Joins a leader's party using its configured password.</summary>
    /// <param name="player">The joining player.</param>
    /// <param name="leaderName">The party leader character name.</param>
    /// <param name="password">The party password.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> JoinWithPasswordAsync(Player player, string? leaderName, string? password)
    {
        var settings = this.Configuration ??= new();
        if (!settings.AllowPasswordJoin)
        {
            var disabled = player.GetText("Password-protected parties are disabled.", "Tính năng mật khẩu tổ đội đang tắt.");
            await this.SendStateAsync(player, requested: true, success: false, disabled).ConfigureAwait(false);
            return (false, disabled);
        }

        if (player.SelectedCharacter is null)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        if (player.Party is not null)
        {
            var inParty = player.GetText("You are already in a party.", "Bạn đã ở trong một tổ đội rồi.");
            await this.SendStateAsync(player, requested: true, success: false, inParty).ConfigureAwait(false);
            return (false, inParty);
        }

        var leaderKey = leaderName?.Trim() ?? string.Empty;
        var pin = password?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(leaderKey))
        {
            var usage = player.GetText("Usage: /partypass join <leader> <pin>", "Cách dùng: /partypass join <tên chủ pt> <mật khẩu>");
            await this.SendStateAsync(player, requested: true, success: false, usage).ConfigureAwait(false);
            return (false, usage);
        }

        var players = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
        var leader = players.FirstOrDefault(p => string.Equals(p.SelectedCharacter?.Name, leaderKey, StringComparison.OrdinalIgnoreCase));
        if (leader?.SelectedCharacter is not { } leaderChar)
        {
            var offline = player.GetText($"Party leader '{leaderKey}' is not online.", $"Chủ tổ đội '{leaderKey}' không trực tuyến.");
            await this.SendStateAsync(player, requested: true, success: false, offline).ConfigureAwait(false);
            return (false, offline);
        }

        if (leader == player || player.IsInDuel || leader.IsInDuel || player.CurrentMiniGame is { Definition.AllowParty: false })
        {
            var busy = player.GetText("Cannot join this party right now.", "Không thể tham gia tổ đội lúc này.");
            await this.SendStateAsync(player, requested: true, success: false, busy).ConfigureAwait(false);
            return (false, busy);
        }

        if (leader.Party is { } existingParty && existingParty.PartyMaster != leader)
        {
            var notMaster = player.GetText($"'{leaderChar.Name}' is not the party leader.", $"'{leaderChar.Name}' không phải chủ tổ đội.");
            await this.SendStateAsync(player, requested: true, success: false, notMaster).ConfigureAwait(false);
            return (false, notMaster);
        }

        var state = this.StateStore.Read<PartyOptionsState>(settings.FileName, SectionKey);
        var hasPassword = state is not null && state.PasswordsByLeader.TryGetValue(leaderChar.Name, out _);
        SpotListing? spot = null;
        var hasSpot = state is not null && state.SpotsByLeader.TryGetValue(leaderChar.Name, out spot);
        if (hasPassword)
        {
            var expectedPin = state!.PasswordsByLeader[leaderChar.Name];
            if (string.IsNullOrEmpty(pin) || !string.Equals(expectedPin, pin, StringComparison.Ordinal))
            {
                var badPin = player.GetText("Incorrect party password or no password set.", "Sai mật khẩu hoặc tổ đội chưa đặt mật khẩu.");
                await this.SendStateAsync(player, requested: true, success: false, badPin).ConfigureAwait(false);
                return (false, badPin);
            }
        }
        else if (!hasSpot)
        {
            var badPin = player.GetText("Incorrect party password or no password set.", "Sai mật khẩu hoặc tổ đội chưa đặt mật khẩu.");
            await this.SendStateAsync(player, requested: true, success: false, badPin).ConfigureAwait(false);
            return (false, badPin);
        }

        if (spot is not null)
        {
            var serverMaxLevel = player.GameContext.Leveling.Rules.MaximumLevel;
            var minLevel = Math.Max(1, spot.MinLevel);
            var maxLevel = spot.MaxLevel > 0 ? Math.Min(spot.MaxLevel, serverMaxLevel) : serverMaxLevel;
            var playerLevel = (int)(player.Attributes?[Stats.Level] ?? 1);
            if (playerLevel < minLevel || playerLevel > maxLevel)
            {
                var rangeMsg = player.GetText(
                    $"Level {playerLevel} is outside this party's range ({minLevel}-{maxLevel}).",
                    $"Cấp độ {playerLevel} nằm ngoài giới hạn tổ đội ({minLevel}-{maxLevel}).");
                await this.SendStateAsync(player, requested: true, success: false, rangeMsg).ConfigureAwait(false);
                return (false, rangeMsg);
            }
        }

        var joined = leader.Party is { } targetParty
            ? targetParty.Add(player)
            : player.GameContext.PartyManager.CreateParty(leader, player) is not null;

        if (!joined)
        {
            var full = player.GetText("Could not join the party (it may be full).", "Không thể vào tổ đội (có thể đã đủ thành viên).");
            await this.SendStateAsync(player, requested: true, success: false, full).ConfigureAwait(false);
            return (false, full);
        }

        var ok = player.GetText($"Joined {leaderChar.Name}'s party.", $"Đã tham gia tổ đội của {leaderChar.Name}.");
        await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
        return (true, ok);
    }

    /// <summary>Registers or clears an auto-spot party listing for <paramref name="player"/>.</summary>
    /// <param name="player">The leader player.</param>
    /// <param name="spotName">Hunting spot label, or empty to clear.</param>
    /// <param name="minLevel">Optional minimum character level.</param>
    /// <param name="maxLevel">Optional maximum character level.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> SetSpotListingAsync(Player player, string? spotName, int? minLevel = null, int? maxLevel = null)
    {
        var settings = this.Configuration ??= new();
        if (!settings.AllowAutoSpotParty)
        {
            var disabled = player.GetText("Spot party listings are disabled.", "Tìm tổ đội theo bãi đang tắt.");
            await this.SendStateAsync(player, requested: true, success: false, disabled).ConfigureAwait(false);
            return (false, disabled);
        }

        if (player.SelectedCharacter is not { } character)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        if (player.Party is { } party && party.PartyMaster != player)
        {
            var notMaster = player.GetText("Only the party leader can advertise a spot party.", "Chỉ chủ tổ đội mới đăng tìm tổ đội được.");
            await this.SendStateAsync(player, requested: true, success: false, notMaster).ConfigureAwait(false);
            return (false, notMaster);
        }

        var normalizedSpot = spotName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(normalizedSpot))
        {
            this.StateStore.Update<PartyOptionsState>(settings.FileName, SectionKey, current =>
            {
                var next = current ?? new();
                next.SpotsByLeader.Remove(character.Name);
                return next;
            });

            var cleared = player.GetText("Removed your spot party listing.", "Đã gỡ tin tìm tổ đội theo bãi.");
            await this.SendStateAsync(player, requested: true, success: true, cleared).ConfigureAwait(false);
            return (true, cleared);
        }

        var serverMaxLevel = player.GameContext.Leveling.Rules.MaximumLevel;
        var resolvedMin = minLevel ?? 1;
        var resolvedMax = maxLevel ?? serverMaxLevel;
        if (resolvedMin < 1 || resolvedMax < resolvedMin || resolvedMax > serverMaxLevel)
        {
            var badRange = player.GetText(
                $"Level range must be between 1 and {serverMaxLevel} with min <= max.",
                $"Giới hạn cấp phải từ 1 đến {serverMaxLevel} và cấp thấp <= cấp cao.");
            await this.SendStateAsync(player, requested: true, success: false, badRange).ConfigureAwait(false);
            return (false, badRange);
        }

        this.StateStore.Update<PartyOptionsState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            next.SpotsByLeader[character.Name] = new SpotListing
            {
                LeaderName = character.Name,
                SpotName = normalizedSpot,
                MinLevel = resolvedMin,
                MaxLevel = resolvedMax,
                HasPassword = next.PasswordsByLeader.ContainsKey(character.Name),
                UpdatedUtc = player.GameContext.Clock.UtcNow,
            };
            return next;
        });

        var msg = player.GetText($"Listed spot party at {normalizedSpot}.", $"Đã đăng tìm tổ đội tại {normalizedSpot}.");
        await this.SendStateAsync(player, requested: true, success: true, msg).ConfigureAwait(false);
        return (true, msg);
    }

    /// <summary>Gets the configured party password for a leader, if any.</summary>
    /// <param name="leaderName">The leader character name.</param>
    /// <returns>The password or <c>null</c>.</returns>
    public string? GetPassword(string leaderName)
    {
        var settings = this.Configuration ??= new();
        var state = this.StateStore.Read<PartyOptionsState>(settings.FileName, SectionKey);
        return state is not null && state.PasswordsByLeader.TryGetValue(leaderName, out var pin) ? pin : null;
    }

    /// <summary>Sends current party options and active spot listings to <see cref="IHnmoPartyOptionsViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether explicitly requested.</param>
    /// <param name="success">Outcome flag.</param>
    /// <param name="message">Optional status message.</param>
    /// <returns>The task.</returns>
    public async ValueTask SendStateAsync(Player player, bool requested = true, bool success = true, string? message = null)
    {
        var settings = this.Configuration ??= new();
        var state = this.StateStore.Read<PartyOptionsState>(settings.FileName, SectionKey);
        var players = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
        var onlineLeaders = players
            .Where(p => p.SelectedCharacter is not null)
            .ToDictionary(p => p.SelectedCharacter!.Name, p => p, StringComparer.OrdinalIgnoreCase);

        var myName = player.SelectedCharacter?.Name;
        var hasOwnPassword = myName is not null && state is not null && state.PasswordsByLeader.ContainsKey(myName);

        var hasParty = player.Party is not null;
        var isLeader = !hasParty || player.Party?.PartyMaster == player;
        var mySpot = myName is not null && state is not null && state.SpotsByLeader.TryGetValue(myName, out var mine) ? mine : null;

        var ads = (state?.SpotsByLeader.Values ?? Enumerable.Empty<SpotListing>())
            .Where(s => onlineLeaders.ContainsKey(s.LeaderName))
            .Select(s =>
            {
                var leader = onlineLeaders[s.LeaderName];
                var count = leader.Party?.PartyList.Count ?? 1;
                var maxSize = player.GameContext.Configuration.MaximumPartySize;
                return new
                {
                    leaderName = s.LeaderName,
                    mapName = leader.CurrentMap?.Definition.Name.ToString() ?? string.Empty,
                    spotName = s.SpotName,
                    minLevel = Math.Max(1, s.MinLevel),
                    maxLevel = s.MaxLevel > 0 ? Math.Min(s.MaxLevel, player.GameContext.Leveling.Rules.MaximumLevel) : player.GameContext.Leveling.Rules.MaximumLevel,
                    hasPassword = s.HasPassword || (state is not null && state.PasswordsByLeader.ContainsKey(s.LeaderName)),
                    memberCount = count,
                    maxSize,
                    canJoin = !hasParty && count < maxSize,
                };
            });

        var json = JsonSerializer.Serialize(new
        {
            v = 1,
            enabled = true,
            allowPasswordJoin = settings.AllowPasswordJoin,
            allowAutoSpotParty = settings.AllowAutoSpotParty,
            huntingSpots = settings.HuntingSpots,
            hasParty,
            isLeader,
            ownAd = mySpot is null ? null : new
            {
                spotName = mySpot.SpotName,
                hasPassword = hasOwnPassword,
                minLevel = Math.Max(1, mySpot.MinLevel),
                maxLevel = mySpot.MaxLevel > 0 ? Math.Min(mySpot.MaxLevel, player.GameContext.Leveling.Rules.MaximumLevel) : player.GameContext.Leveling.Rules.MaximumLevel,
            },
            notice = string.IsNullOrEmpty(message) ? null : new
            {
                status = success ? "ok" : "error",
                messageEn = message,
                messageVi = message,
            },
            ads,
        });

        await player.InvokeViewPlugInAsync<IHnmoPartyOptionsViewPlugIn>(x => x.ShowPartyOptionsAsync(json, requested)).ConfigureAwait(false);
    }

    internal static PartyOptionsPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<PartyOptionsPlugIn>();

    private sealed class PartyOptionsState
    {
        public Dictionary<string, string> PasswordsByLeader { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, SpotListing> SpotsByLeader { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class SpotListing
    {
        public string LeaderName { get; set; } = string.Empty;

        public string SpotName { get; set; } = string.Empty;

        public int MinLevel { get; set; } = 1;

        public int MaxLevel { get; set; }

        public bool HasPassword { get; set; }

        public DateTime UpdatedUtc { get; set; }
    }
}
