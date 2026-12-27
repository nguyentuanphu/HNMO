// <copyright file="MarriagePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Manages character marriage proposals, divorces, custom titles, spouse teleport, and couple bonuses.</summary>
[Guid("5f42a81d-8e13-4b76-a2e9-70b4f3d19248")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MarriagePlugIn_Name), Description = nameof(PlugInResources.MarriagePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class MarriagePlugIn :
    IFeaturePlugIn,
    IPlayerStateChangedPlugIn,
    IPeriodicTaskPlugIn,
    ISupportCustomConfiguration<MarriageConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    private const string SectionKey = "marriage";
    private readonly ConditionalWeakTable<Player, HnmoAttributeModifierHelper> _buffs = [];

    /// <inheritdoc />
    public MarriageConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the persistent state store.</summary>
    internal IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MarriageConfiguration();

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
        => await this.RefreshCoupleBonusesAsync(gameContext).ConfigureAwait(false);

    /// <inheritdoc />
    public void ForceStart()
    {
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld)
        {
            await this.RefreshCoupleBonusesAsync(player.GameContext).ConfigureAwait(false);
            await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
        }
        else if (currentState == PlayerState.Disconnected || currentState == PlayerState.CharacterSelection)
        {
            if (this._buffs.TryGetValue(player, out var helper))
            {
                helper.Clear(player.Attributes);
            }

            if (player.SelectedCharacter is { Name: { } name })
            {
                var settings = this.Configuration ??= new();
                this.StateStore.Update<MarriageState>(settings.FileName, SectionKey, current =>
                {
                    var next = current ?? new();
                    next.PendingProposals.Remove(name);
                    return next;
                });
            }

            await this.RefreshCoupleBonusesAsync(player.GameContext).ConfigureAwait(false);
        }
    }

    /// <summary>Gets the spouse name for <paramref name="characterName"/>, or <c>null</c> if unmarried.</summary>
    /// <param name="characterName">The character name.</param>
    /// <returns>Spouse character name or <c>null</c>.</returns>
    public string? GetSpouseName(string characterName)
    {
        var settings = this.Configuration ??= new();
        var state = this.StateStore.Read<MarriageState>(settings.FileName, SectionKey);
        return this.FindCouple(state, characterName) is { } pair
            ? (string.Equals(pair.PartnerA, characterName, StringComparison.OrdinalIgnoreCase) ? pair.PartnerB : pair.PartnerA)
            : null;
    }

    /// <summary>Sends a marriage proposal from <paramref name="proposer"/> to <paramref name="targetName"/>.</summary>
    /// <param name="proposer">The proposing player.</param>
    /// <param name="targetName">Target character name.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> ProposeAsync(Player proposer, string? targetName)
    {
        var settings = this.Configuration ??= new();
        if (proposer.SelectedCharacter is not { } proposerChar)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        var cleanedTarget = targetName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(cleanedTarget) || string.Equals(cleanedTarget, proposerChar.Name, StringComparison.OrdinalIgnoreCase))
        {
            var invalid = proposer.GetText("Specify another online player to propose to.", "Hãy nhập tên một người chơi khác đang trực tuyến.");
            await this.SendStateAsync(proposer, requested: true, success: false, invalid).ConfigureAwait(false);
            return (false, invalid);
        }

        var players = await proposer.GameContext.GetPlayersAsync().ConfigureAwait(false);
        var target = players.FirstOrDefault(p => string.Equals(p.SelectedCharacter?.Name, cleanedTarget, StringComparison.OrdinalIgnoreCase));
        if (target?.SelectedCharacter is not { } targetChar || target.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            var offline = proposer.GetText($"Player '{cleanedTarget}' is not online.", $"Người chơi '{cleanedTarget}' hiện không trực tuyến.");
            await this.SendStateAsync(proposer, requested: true, success: false, offline).ConfigureAwait(false);
            return (false, offline);
        }

        if (await this.ValidateMarriageEligibilityAsync(proposer, target, settings).ConfigureAwait(false) is { } error)
        {
            await this.SendStateAsync(proposer, requested: true, success: false, error).ConfigureAwait(false);
            return (false, error);
        }

        this.StateStore.Update<MarriageState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            next.PendingProposals[targetChar.Name] = new ProposalRecord
            {
                ProposerName = proposerChar.Name,
                CreatedAtUtc = proposer.GameContext.Clock.UtcNow,
            };
            return next;
        });

        target.ShowMessage(() => target.GetText(
            $"{proposerChar.Name} proposed marriage to you! Type /marry accept or /marry decline.",
            $"{proposerChar.Name} đã cầu hôn bạn! Nhập /marry accept để đồng ý hoặc /marry decline để từ chối."));
        await this.SendStateAsync(target, requested: false).ConfigureAwait(false);

        var ok = proposer.GetText($"Marriage proposal sent to {targetChar.Name}.", $"Đã gửi lời cầu hôn đến {targetChar.Name}.");
        await this.SendStateAsync(proposer, requested: true, success: true, ok).ConfigureAwait(false);
        return (true, ok);
    }

    /// <summary>Accepts an incoming pending marriage proposal for <paramref name="player"/>.</summary>
    /// <param name="player">The accepting player.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> AcceptAsync(Player player)
    {
        var settings = this.Configuration ??= new();
        if (player.SelectedCharacter is not { } targetChar)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        var state = this.StateStore.Read<MarriageState>(settings.FileName, SectionKey) ?? new();
        if (!state.PendingProposals.TryGetValue(targetChar.Name, out var proposal))
        {
            var none = player.GetText("You have no pending marriage proposal.", "Bạn không có lời cầu hôn nào.");
            await this.SendStateAsync(player, requested: true, success: false, none).ConfigureAwait(false);
            return (false, none);
        }

        var players = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
        var proposer = players.FirstOrDefault(p => string.Equals(p.SelectedCharacter?.Name, proposal.ProposerName, StringComparison.OrdinalIgnoreCase));
        if (proposer?.SelectedCharacter is not { } proposerChar || proposer.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            var gone = player.GetText($"{proposal.ProposerName} is no longer online.", $"{proposal.ProposerName} đã thoát trò chơi.");
            await this.SendStateAsync(player, requested: true, success: false, gone).ConfigureAwait(false);
            return (false, gone);
        }

        if (await this.ValidateMarriageEligibilityAsync(proposer, player, settings).ConfigureAwait(false) is { } error)
        {
            await this.SendStateAsync(player, requested: true, success: false, error).ConfigureAwait(false);
            return (false, error);
        }

        if (settings.CeremonyZenCost > 0 && !proposer.TryRemoveMoney(settings.CeremonyZenCost))
        {
            var noZen = player.GetText($"{proposerChar.Name} does not have enough Zen ({settings.CeremonyZenCost:N0}).", $"{proposerChar.Name} không đủ Zen ({settings.CeremonyZenCost:N0}).");
            await this.SendStateAsync(player, requested: true, success: false, noZen).ConfigureAwait(false);
            return (false, noZen);
        }

        var now = player.GameContext.Clock.UtcNow;
        this.StateStore.Update<MarriageState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            next.PendingProposals.Remove(targetChar.Name);
            next.Couples.Add(new CoupleRecord
            {
                PartnerA = proposerChar.Name,
                PartnerB = targetChar.Name,
                MarriedAtUtc = now,
            });
            return next;
        });

        await this.RefreshCoupleBonusesAsync(player.GameContext).ConfigureAwait(false);

        proposer.ShowMessage(() => proposer.GetText(
            $"Congratulations! You and {targetChar.Name} are now married!",
            $"Chúc mừng! Bạn và {targetChar.Name} đã thành phu thê!"));
        await this.SendStateAsync(proposer, requested: false).ConfigureAwait(false);

        var ok = player.GetText(
            $"Congratulations! You and {proposerChar.Name} are now married!",
            $"Chúc mừng! Bạn và {proposerChar.Name} đã thành phu thê!");
        await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
        return (true, ok);
    }

    /// <summary>Declines a pending proposal for <paramref name="player"/>.</summary>
    /// <param name="player">The declining player.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> DeclineAsync(Player player)
    {
        var settings = this.Configuration ??= new();
        if (player.SelectedCharacter is not { } targetChar)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        string? proposerName = null;
        this.StateStore.Update<MarriageState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            if (next.PendingProposals.Remove(targetChar.Name, out var proposal))
            {
                proposerName = proposal.ProposerName;
            }

            return next;
        });

        if (proposerName is null)
        {
            var none = player.GetText("You have no pending marriage proposal.", "Bạn không có lời cầu hôn nào.");
            await this.SendStateAsync(player, requested: true, success: false, none).ConfigureAwait(false);
            return (false, none);
        }

        var players = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
        if (players.FirstOrDefault(p => string.Equals(p.SelectedCharacter?.Name, proposerName, StringComparison.OrdinalIgnoreCase)) is { } proposer)
        {
            proposer.ShowMessage(() => proposer.GetText($"{targetChar.Name} declined your marriage proposal.", $"{targetChar.Name} đã từ chối lời cầu hôn của bạn."));
        }

        var ok = player.GetText($"Declined marriage proposal from {proposerName}.", $"Đã từ chối lời cầu hôn từ {proposerName}.");
        await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
        return (true, ok);
    }

    /// <summary>Divorces <paramref name="player"/> from their spouse, charging <see cref="MarriageConfiguration.DivorceZenFee"/> and applying cooldown.</summary>
    /// <param name="player">The player initiating divorce.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> DivorceAsync(Player player)
    {
        var settings = this.Configuration ??= new();
        if (player.SelectedCharacter is not { } character)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        if (this.GetSpouseName(character.Name) is not { } spouseName)
        {
            var notMarried = player.GetText("You are not married.", "Bạn chưa kết hôn.");
            await this.SendStateAsync(player, requested: true, success: false, notMarried).ConfigureAwait(false);
            return (false, notMarried);
        }

        if (settings.DivorceZenFee > 0 && !player.TryRemoveMoney(settings.DivorceZenFee))
        {
            var noZen = player.GetText($"You need {settings.DivorceZenFee:N0} Zen to divorce.", $"Cần {settings.DivorceZenFee:N0} Zen để ly hôn.");
            await this.SendStateAsync(player, requested: true, success: false, noZen).ConfigureAwait(false);
            return (false, noZen);
        }

        var cooldownUntil = player.GameContext.Clock.UtcNow.AddHours(Math.Max(0, settings.RemarryCooldownHours));
        this.StateStore.Update<MarriageState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            next.Couples.RemoveAll(c =>
                string.Equals(c.PartnerA, character.Name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.PartnerB, character.Name, StringComparison.OrdinalIgnoreCase));
            next.CooldownUntilByCharacter[character.Name] = cooldownUntil;
            next.CooldownUntilByCharacter[spouseName] = cooldownUntil;
            return next;
        });

        await this.RefreshCoupleBonusesAsync(player.GameContext).ConfigureAwait(false);

        var players = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
        if (players.FirstOrDefault(p => string.Equals(p.SelectedCharacter?.Name, spouseName, StringComparison.OrdinalIgnoreCase)) is { } spouse)
        {
            spouse.ShowMessage(() => spouse.GetText($"{character.Name} has divorced you.", $"{character.Name} đã ly hôn với bạn."));
            await this.SendStateAsync(spouse, requested: false).ConfigureAwait(false);
        }

        var ok = player.GetText($"You divorced {spouseName}.", $"Bạn đã ly hôn với {spouseName}.");
        await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
        return (true, ok);
    }

    /// <summary>Updates <paramref name="player"/>'s custom partner title.</summary>
    /// <param name="player">The player.</param>
    /// <param name="title">New title (or empty to reset to default).</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> SetTitleAsync(Player player, string? title)
    {
        var settings = this.Configuration ??= new();
        if (!settings.AllowCustomTitle)
        {
            var off = player.GetText("Custom marriage titles are disabled.", "Đổi danh hiệu phu thê đang tắt.");
            await this.SendStateAsync(player, requested: true, success: false, off).ConfigureAwait(false);
            return (false, off);
        }

        if (player.SelectedCharacter is not { } character)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        if (this.GetSpouseName(character.Name) is null)
        {
            var notMarried = player.GetText("You are not married.", "Bạn chưa kết hôn.");
            await this.SendStateAsync(player, requested: true, success: false, notMarried).ConfigureAwait(false);
            return (false, notMarried);
        }

        var cleaned = title?.Trim() ?? string.Empty;
        if (cleaned.Length > 32)
        {
            cleaned = cleaned[..32];
        }

        this.StateStore.Update<MarriageState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            if (this.FindCouple(next, character.Name) is { } couple)
            {
                if (string.IsNullOrEmpty(cleaned))
                {
                    couple.TitlesByCharacter.Remove(character.Name);
                }
                else
                {
                    couple.TitlesByCharacter[character.Name] = cleaned;
                }
            }

            return next;
        });

        var ok = string.IsNullOrEmpty(cleaned)
            ? player.GetText("Marriage title reset to default.", "Đã đặt lại danh hiệu phu thê mặc định.")
            : player.GetText($"Marriage title set to '{cleaned}'.", $"Đã đặt danh hiệu phu thê thành '{cleaned}'.");
        await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
        return (true, ok);
    }

    /// <summary>Teleports <paramref name="player"/> to their online spouse when allowed by warp rules.</summary>
    /// <param name="player">The teleporting spouse.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> TeleportToSpouseAsync(Player player)
    {
        var settings = this.Configuration ??= new();
        if (!settings.AllowSpouseWarp)
        {
            var off = player.GetText("Teleporting to spouse is disabled.", "Dịch chuyển tới bạn đời đang tắt.");
            await this.SendStateAsync(player, requested: true, success: false, off).ConfigureAwait(false);
            return (false, off);
        }

        if (player.SelectedCharacter is not { } character)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        if (this.GetSpouseName(character.Name) is not { } spouseName)
        {
            var notMarried = player.GetText("You are not married.", "Bạn chưa kết hôn.");
            await this.SendStateAsync(player, requested: true, success: false, notMarried).ConfigureAwait(false);
            return (false, notMarried);
        }

        var players = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
        var spouse = players.FirstOrDefault(p => string.Equals(p.SelectedCharacter?.Name, spouseName, StringComparison.OrdinalIgnoreCase));
        if (spouse is null || spouse.PlayerState.CurrentState != PlayerState.EnteredWorld || spouse.CurrentMap?.Definition is not { } mapDef)
        {
            var offline = player.GetText($"{spouseName} is not online.", $"{spouseName} hiện không trực tuyến.");
            await this.SendStateAsync(player, requested: true, success: false, offline).ConfigureAwait(false);
            return (false, offline);
        }

        if (player.GameContext.WarpRules.GetRefusal(player, mapDef) is { } refusal)
        {
            await this.SendStateAsync(player, requested: true, success: false, refusal).ConfigureAwait(false);
            return (false, refusal);
        }

        var pos = spouse.Position;
        var warped = await player.WarpToAsync(new ExitGate
        {
            Map = mapDef,
            X1 = pos.X,
            X2 = pos.X,
            Y1 = pos.Y,
            Y2 = pos.Y,
        }).ConfigureAwait(false);

        if (!warped)
        {
            var fail = player.GetText("Cannot warp to your spouse right now.", "Không thể dịch chuyển tới bạn đời lúc này.");
            await this.SendStateAsync(player, requested: true, success: false, fail).ConfigureAwait(false);
            return (false, fail);
        }

        var ok = player.GetText($"Warped to {spouseName}.", $"Đã dịch chuyển tới {spouseName}.");
        await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
        return (true, ok);
    }

    /// <summary>Sends marriage state and bonuses JSON to <see cref="IHnmoMarriageViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether explicitly requested.</param>
    /// <param name="success">Outcome flag.</param>
    /// <param name="message">Optional status message.</param>
    /// <returns>The task.</returns>
    public async ValueTask SendStateAsync(Player player, bool requested = true, bool success = true, string? message = null)
    {
        var settings = this.Configuration ??= new();
        var state = this.StateStore.Read<MarriageState>(settings.FileName, SectionKey) ?? new();
        var charName = player.SelectedCharacter?.Name ?? string.Empty;
        var couple = !string.IsNullOrEmpty(charName) ? this.FindCouple(state, charName) : null;
        var spouseName = couple is null
            ? null
            : (string.Equals(couple.PartnerA, charName, StringComparison.OrdinalIgnoreCase) ? couple.PartnerB : couple.PartnerA);

        var nowMs = new DateTimeOffset(DateTime.SpecifyKind(player.GameContext.Clock.UtcNow, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        var online = (await player.GameContext.GetPlayersAsync().ConfigureAwait(false))
            .Where(p => p.PlayerState.CurrentState == PlayerState.EnteredWorld && p.SelectedCharacter is not null)
            .ToDictionary(p => p.SelectedCharacter!.Name, p => p, StringComparer.OrdinalIgnoreCase);

        var spousePlayer = spouseName is not null && online.TryGetValue(spouseName, out var foundSpouse) ? foundSpouse : null;
        var bonusActiveNow = spousePlayer is not null
            && player.Party is not null
            && player.Party == spousePlayer.Party
            && player.CurrentMap == spousePlayer.CurrentMap;

        var titleEn = string.Empty;
        var titleVi = string.Empty;
        var customTitle = string.Empty;
        if (spouseName is not null && couple is not null)
        {
            couple.TitlesByCharacter.TryGetValue(charName, out var custom);
            customTitle = custom ?? string.Empty;
            titleEn = string.IsNullOrWhiteSpace(custom)
                ? settings.DefaultTitleEn.Replace("{spouse}", spouseName, StringComparison.Ordinal)
                : custom;
            titleVi = string.IsNullOrWhiteSpace(custom)
                ? settings.DefaultTitleVi.Replace("{spouse}", spouseName, StringComparison.Ordinal)
                : custom;
        }

        state.PendingProposals.TryGetValue(charName, out var incoming);
        var outgoing = state.PendingProposals
            .FirstOrDefault(kv => string.Equals(kv.Value.ProposerName, charName, StringComparison.OrdinalIgnoreCase)).Key;

        var json = JsonSerializer.Serialize(new
        {
            v = 1,
            enabled = true,
            now = nowMs,
            rules = new
            {
                minLevel = settings.MinimumLevel,
                requireCeremonyLocation = settings.RequireCeremonyLocation,
                ceremonyMapNumber = settings.CeremonyMapNumber,
                ceremonyX = settings.CeremonyX,
                ceremonyY = settings.CeremonyY,
                ceremonyZenCost = settings.CeremonyZenCost,
                allowCustomTitle = settings.AllowCustomTitle,
                partyExpBonusPercent = settings.CoupleExpBonusPercent,
                partyDefenseBonus = settings.CoupleDefenseBonus,
                divorceZenFee = settings.DivorceZenFee,
                remarryCooldownHours = settings.RemarryCooldownHours,
                allowSpouseWarp = settings.AllowSpouseWarp,
            },
            me = string.IsNullOrEmpty(charName) ? null : new
            {
                character = charName,
                married = spouseName is not null,
                spouse = spouseName,
                titleEn,
                titleVi,
                customTitle,
                marriedAt = couple is not null ? new DateTimeOffset(DateTime.SpecifyKind(couple.MarriedAtUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds() : 0L,
                bonusActiveNow,
                incomingProposalFrom = incoming?.ProposerName,
                outgoingProposalTo = outgoing,
            },
            couples = state.Couples.Select(c => new
            {
                id = $"{c.PartnerA}:{c.PartnerB}",
                partnerA = c.PartnerA,
                partnerB = c.PartnerB,
                title = c.TitlesByCharacter.Values.FirstOrDefault() ?? settings.DefaultTitleEn.Replace("{spouse}", c.PartnerB, StringComparison.Ordinal),
                marriedAt = new DateTimeOffset(DateTime.SpecifyKind(c.MarriedAtUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
                days = Math.Max(0, (int)(player.GameContext.Clock.UtcNow - c.MarriedAtUtc).TotalDays),
            }),
            @event = string.IsNullOrEmpty(message) ? null : new
            {
                result = success ? "ok" : "error",
                textEn = message,
                textVi = message,
            },
        });

        await player.InvokeViewPlugInAsync<IHnmoMarriageViewPlugIn>(x => x.ShowMarriageAsync(json, requested)).ConfigureAwait(false);
    }

    internal static MarriagePlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<MarriagePlugIn>();

    private async ValueTask<string?> ValidateMarriageEligibilityAsync(Player proposer, Player target, MarriageConfiguration settings)
    {
        var proposerChar = proposer.SelectedCharacter!;
        var targetChar = target.SelectedCharacter!;
        var now = proposer.GameContext.Clock.UtcNow;

        if ((proposer.Attributes?[Stats.Level] ?? 1) < settings.MinimumLevel
            || (target.Attributes?[Stats.Level] ?? 1) < settings.MinimumLevel)
        {
            return proposer.GetText(
                $"Both players must be at least Level {settings.MinimumLevel}.",
                $"Cả hai người chơi phải đạt ít nhất Cấp {settings.MinimumLevel}.");
        }

        var state = this.StateStore.Read<MarriageState>(settings.FileName, SectionKey) ?? new();
        if (this.FindCouple(state, proposerChar.Name) is not null)
        {
            return proposer.GetText("You are already married.", "Bạn đã kết hôn rồi.");
        }

        if (this.FindCouple(state, targetChar.Name) is not null)
        {
            return proposer.GetText($"{targetChar.Name} is already married.", $"{targetChar.Name} đã kết hôn rồi.");
        }

        if (state.CooldownUntilByCharacter.TryGetValue(proposerChar.Name, out var pCd) && pCd > now)
        {
            return proposer.GetText("You are still in remarry cooldown.", "Bạn vẫn đang trong thời gian chờ tái hôn.");
        }

        if (state.CooldownUntilByCharacter.TryGetValue(targetChar.Name, out var tCd) && tCd > now)
        {
            return proposer.GetText($"{targetChar.Name} is still in remarry cooldown.", $"{targetChar.Name} đang trong thời gian chờ tái hôn.");
        }

        if (settings.RequireCeremonyLocation && (!this.IsAtCeremonySpot(proposer, settings) || !this.IsAtCeremonySpot(target, settings)))
        {
            return proposer.GetText(
                $"Both players must meet at Devias chapel ({settings.CeremonyX}, {settings.CeremonyY}).",
                $"Cả hai người chơi phải đứng tại lễ đường Devias ({settings.CeremonyX}, {settings.CeremonyY}).");
        }

        if (settings.CeremonyZenCost > 0 && proposer.Money < settings.CeremonyZenCost)
        {
            return proposer.GetText(
                $"Proposer needs {settings.CeremonyZenCost:N0} Zen for the ceremony.",
                $"Cần {settings.CeremonyZenCost:N0} Zen để làm lễ cưới.");
        }

        await ValueTask.CompletedTask.ConfigureAwait(false);
        return null;
    }

    private bool IsAtCeremonySpot(Player player, MarriageConfiguration settings)
    {
        if (player.CurrentMap?.Definition.Number != settings.CeremonyMapNumber)
        {
            return false;
        }

        var pos = player.Position;
        return Math.Abs(pos.X - settings.CeremonyX) <= settings.CeremonyRadius
            && Math.Abs(pos.Y - settings.CeremonyY) <= settings.CeremonyRadius;
    }

    private async ValueTask RefreshCoupleBonusesAsync(IGameContext gameContext)
    {
        var settings = this.Configuration ??= new();
        var state = this.StateStore.Read<MarriageState>(settings.FileName, SectionKey) ?? new();
        var online = (await gameContext.GetPlayersAsync().ConfigureAwait(false))
            .Where(p => p.PlayerState.CurrentState == PlayerState.EnteredWorld && p.SelectedCharacter is not null)
            .ToDictionary(p => p.SelectedCharacter!.Name, p => p, StringComparer.OrdinalIgnoreCase);

        foreach (var (_, player) in online)
        {
            var helper = this._buffs.GetOrCreateValue(player);
            var spouseName = this.GetSpouseName(player.SelectedCharacter!.Name);
            var bonusActive = spouseName is not null
                && online.TryGetValue(spouseName, out var spouse)
                && player.Party is not null
                && player.Party == spouse.Party
                && player.CurrentMap == spouse.CurrentMap;
            if (bonusActive)
            {
                helper.ApplyBonuses(player.Attributes, settings.CoupleExpBonusPercent, zenPercent: 0, settings.CoupleDefenseBonus);
            }
            else
            {
                helper.Clear(player.Attributes);
            }
        }
    }

    private CoupleRecord? FindCouple(MarriageState? state, string characterName)
        => state?.Couples.FirstOrDefault(c =>
            string.Equals(c.PartnerA, characterName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(c.PartnerB, characterName, StringComparison.OrdinalIgnoreCase));

    private sealed class MarriageState
    {
        public List<CoupleRecord> Couples { get; set; } = [];

        public Dictionary<string, ProposalRecord> PendingProposals { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, DateTime> CooldownUntilByCharacter { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class CoupleRecord
    {
        public string PartnerA { get; set; } = string.Empty;

        public string PartnerB { get; set; } = string.Empty;

        public DateTime MarriedAtUtc { get; set; }

        public Dictionary<string, string> TitlesByCharacter { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class ProposalRecord
    {
        public string ProposerName { get; set; } = string.Empty;

        public DateTime CreatedAtUtc { get; set; }
    }
}
