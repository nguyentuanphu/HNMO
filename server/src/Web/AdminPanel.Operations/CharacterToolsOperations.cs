// <copyright file="CharacterToolsOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;

/// <summary>Audited Character Tools backend (unstuck move, buffs, and offline-only level/stats/Zen/class edits).</summary>
/// <param name="persistence">The persistence context provider.</param>
/// <param name="configurations">The configuration source.</param>
/// <param name="login">The login server coordinator.</param>
/// <param name="servers">The server registry for live actions.</param>
/// <param name="executor">The authorization and audit executor.</param>
/// <param name="settings">The admin write settings.</param>
public sealed class CharacterToolsOperations(
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> configurations,
    ILoginServer login,
    IServerProvider servers,
    AdminOperationExecutor executor,
    AdminWriteSettings settings)
{
    /// <summary>Gets or sets an optional activity log state store key used by isolated unit tests.</summary>
    internal string? ActivityLogFileName { get; set; }

    /// <summary>Loads a character snapshot plus online status for the Character Tools UI.</summary>
    /// <param name="characterName">The exact character name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The character snapshot.</returns>
    [NotExposedToAgents("Admin panel Character Tools UI only.")]
    public async ValueTask<CharacterToolSnapshot> LoadCharacterAsync(string characterName, CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Operator, cancellationToken).ConfigureAwait(false);
        var trimmed = ValidateCharacterName(characterName);
        var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        using var context = persistence.CreateNewPlayerContext(config);
        var account = await context.GetAccountByCharacterNameAsync(trimmed, cancellationToken).ConfigureAwait(false)
            ?? throw new AdminOperationException(
                L("Character not found.", "Không tìm thấy nhân vật."),
                AdminOperationErrorKind.InvalidInput);
        var character = account.Characters.Single(c => string.Equals(c.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        var online = await login.GetSnapshotAsync().ConfigureAwait(false);
        var onlineEntry = online.FirstOrDefault(kv => string.Equals(kv.Key, account.LoginName, StringComparison.OrdinalIgnoreCase));
        var isOnline = onlineEntry.Key is not null;

        return BuildSnapshot(character, account, isOnline, isOnline ? onlineEntry.Value : null);
    }

    /// <summary>Loads available town maps, classes, and buff definitions from the active configuration.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Maps, character classes, and buff effects.</returns>
    [NotExposedToAgents("Admin panel Character Tools UI only.")]
    public async ValueTask<(IReadOnlyList<GameMapDefinition> Towns, IReadOnlyList<CharacterClass> Classes, IReadOnlyList<MagicEffectDefinition> Buffs)> LoadCatalogAsync(CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Operator, cancellationToken).ConfigureAwait(false);
        var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var towns = config.Maps
            .Where(m => m.IsActive && m.ExitGates.Any(g => g.IsSpawnGate))
            .OrderBy(m => m.Number)
            .ToList();
        var classes = config.CharacterClasses
            .OrderBy(c => c.Number)
            .ToList();
        var buffs = config.MagicEffects
            .Where(e => e.PowerUpDefinitions.Any(p => p.Boost is not null && p.TargetAttribute is not null)
                && (e.Duration?.ConstantValue?.Value ?? 0) > 0)
            .OrderBy(e => e.Number)
            .ToList();
        return (towns, classes, buffs);
    }

    /// <summary>Moves a stuck character (online or offline) to a safe town coordinate with a required reason.</summary>
    /// <param name="characterName">The exact character name.</param>
    /// <param name="targetMapNumber">The target map number, or <c>null</c> to use the character's home town.</param>
    /// <param name="reason">The required operator reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A summary JSON payload.</returns>
    [NotExposedToAgents("Admin panel Character Tools UI only.")]
    public async ValueTask<JsonObject> MoveToTownAsync(string characterName, ushort? targetMapNumber, string reason, CancellationToken cancellationToken)
    {
        await AdminChangeExecution.RequireAsync(executor, settings, AdminRoles.Operator, cancellationToken).ConfigureAwait(false);
        var trimmedName = ValidateCharacterName(characterName);
        var cleanReason = ValidateReason(reason);

        var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        using var lookup = persistence.CreateNewPlayerContext(config);
        var account = await lookup.GetAccountByCharacterNameAsync(trimmedName, cancellationToken).ConfigureAwait(false)
            ?? throw new AdminOperationException(
                L("Character not found.", "Không tìm thấy nhân vật."),
                AdminOperationErrorKind.InvalidInput);
        var ch = account.Characters.Single(c => string.Equals(c.Name, trimmedName, StringComparison.OrdinalIgnoreCase));

        var destination = targetMapNumber is { } num
            ? config.Maps.FirstOrDefault(m => m.Number == num && m.IsActive)
                ?? throw new AdminOperationException(
                    L("Target map was not found or is inactive.", "Không tìm thấy bản đồ đích hoặc bản đồ đang tắt."),
                    AdminOperationErrorKind.InvalidInput)
            : config.GetActiveSpawnMap(ch.CharacterClass?.HomeMap)
                ?? throw new AdminOperationException(
                    L("No active town spawn map is configured.", "Chưa cấu hình bản đồ thành phố hoạt động."),
                    AdminOperationErrorKind.InvalidInput);

        var (destX, destY) = ResolveSafeTownCoordinates(destination);

        return await executor.ExecuteAsync(
            AdminRoles.Operator,
            "character_tools_move_town",
            new { characterName = ch.Name, account = account.LoginName, mapNumber = destination.Number, destX, destY, reason = cleanReason },
            async actor =>
            {
                var snapshot = await login.GetSnapshotAsync().ConfigureAwait(false);
                var onlineEntry = snapshot.FirstOrDefault(kv => string.Equals(kv.Key, account.LoginName, StringComparison.OrdinalIgnoreCase));
                if (onlineEntry.Key is not null)
                {
                    var liveServer = this.ResolveLiveServer(onlineEntry.Value);
                    var live = await liveServer.GetPlayerAsync(ch.Name, cancellationToken).ConfigureAwait(false)
                        ?? throw new AdminOperationException(L(
                            "Character is not in an active live map session. Wait or retry.",
                            "Nhân vật chưa vào bản đồ trực tuyến ổn định. Hãy đợi một lát rồi thử lại."));
                    var result = await liveServer.TeleportAsync(live.Character, live.CharacterId, checked((ushort)destination.Number), destX, destY, cancellationToken).ConfigureAwait(false);
                    if (!result.Succeeded)
                    {
                        throw new AdminOperationException(result.Error ?? L("Failed to move live character.", "Không thể dịch chuyển nhân vật đang trực tuyến."));
                    }
                }
                else
                {
                    await this.WithOfflineReservationAsync(
                        account.LoginName,
                        async () =>
                        {
                            using var edit = persistence.CreateNewPlayerContext(config);
                            var lockedAccount = await edit.GetAccountByCharacterNameAsync(ch.Name, cancellationToken).ConfigureAwait(false)
                                ?? throw new AdminOperationException(L("Character no longer exists.", "Nhân vật không còn tồn tại."));
                            var lockedChar = lockedAccount.Characters.Single(c => string.Equals(c.Name, ch.Name, StringComparison.OrdinalIgnoreCase));
                            lockedChar.CurrentMap = config.Maps.Single(m => m.GetId() == destination.GetId());
                            lockedChar.PositionX = destX;
                            lockedChar.PositionY = destY;
                            await AdminChangeExecution.SaveAsync(edit, cancellationToken).ConfigureAwait(false);
                        }).ConfigureAwait(false);
                }

                this.RecordActivity(account.LoginName, ch.Name, actor.Name, 0, $"MoveToTown -> {destination.Name} ({destX},{destY}) | Reason: {cleanReason}");
                return new JsonObject
                {
                    ["characterName"] = ch.Name,
                    ["mapNumber"] = destination.Number,
                    ["mapName"] = destination.Name.ToString(),
                    ["x"] = destX,
                    ["y"] = destY,
                    ["online"] = onlineEntry.Key is not null,
                    ["reason"] = cleanReason,
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Applies a timed buff to an online character with a required reason.</summary>
    /// <param name="characterName">The exact character name.</param>
    /// <param name="effectNumber">The magic effect definition number.</param>
    /// <param name="durationSeconds">The duration in seconds (10..86400).</param>
    /// <param name="reason">The required operator reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The summary JSON payload.</returns>
    [NotExposedToAgents("Admin panel Character Tools UI only.")]
    public async ValueTask<JsonObject> ApplyBuffAsync(string characterName, short effectNumber, int durationSeconds, string reason, CancellationToken cancellationToken)
    {
        await AdminChangeExecution.RequireAsync(executor, settings, AdminRoles.Operator, cancellationToken).ConfigureAwait(false);
        var trimmedName = ValidateCharacterName(characterName);
        var cleanReason = ValidateReason(reason);
        if (durationSeconds is < 10 or > 86_400)
        {
            throw new AdminOperationException(
                L("Buff duration must be between 10 and 86,400 seconds.", "Thời gian hiệu ứng phải từ 10 đến 86.400 giây."),
                AdminOperationErrorKind.InvalidInput);
        }

        var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var effectDef = config.MagicEffects.FirstOrDefault(e => e.Number == effectNumber)
            ?? throw new AdminOperationException(
                L("Selected buff definition not found.", "Không tìm thấy hiệu ứng đã chọn."),
                AdminOperationErrorKind.InvalidInput);

        using var lookup = persistence.CreateNewPlayerContext(config);
        var account = await lookup.GetAccountByCharacterNameAsync(trimmedName, cancellationToken).ConfigureAwait(false)
            ?? throw new AdminOperationException(
                L("Character not found.", "Không tìm thấy nhân vật."),
                AdminOperationErrorKind.InvalidInput);
        var ch = account.Characters.Single(c => string.Equals(c.Name, trimmedName, StringComparison.OrdinalIgnoreCase));

        return await executor.ExecuteAsync(
            AdminRoles.Operator,
            "character_tools_apply_buff",
            new { characterName = ch.Name, account = account.LoginName, effectNumber, durationSeconds, reason = cleanReason },
            async actor =>
            {
                var snapshot = await login.GetSnapshotAsync().ConfigureAwait(false);
                var onlineEntry = snapshot.FirstOrDefault(kv => string.Equals(kv.Key, account.LoginName, StringComparison.OrdinalIgnoreCase));
                if (onlineEntry.Key is null)
                {
                    throw new AdminOperationException(
                        L("Character must be online to apply a live buff.", "Nhân vật phải đang trực tuyến mới áp dụng được hiệu ứng."),
                        AdminOperationErrorKind.InvalidInput);
                }

                var liveServer = this.ResolveLiveServer(onlineEntry.Value);
                var live = await liveServer.GetPlayerAsync(ch.Name, cancellationToken).ConfigureAwait(false)
                    ?? throw new AdminOperationException(L(
                        "Character is not currently active in a map session.",
                        "Nhân vật hiện không hoạt động trong phiên bản đồ."));
                var result = await liveServer.ApplyBuffAsync(live.Character, live.CharacterId, effectNumber, durationSeconds, cancellationToken).ConfigureAwait(false);
                if (!result.Succeeded)
                {
                    throw new AdminOperationException(result.Error ?? L("Failed to apply buff.", "Không thể áp dụng hiệu ứng."));
                }

                this.RecordActivity(account.LoginName, ch.Name, actor.Name, 0, $"ApplyBuff #{effectNumber} ({effectDef.Name}) {durationSeconds}s | Reason: {cleanReason}");
                return new JsonObject
                {
                    ["characterName"] = ch.Name,
                    ["effectNumber"] = effectNumber,
                    ["effectName"] = effectDef.Name.ToString(),
                    ["durationSeconds"] = durationSeconds,
                    ["reason"] = cleanReason,
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Clears active timed buffs from an online character with a required reason.</summary>
    /// <param name="characterName">The exact character name.</param>
    /// <param name="reason">The required operator reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The summary JSON payload.</returns>
    [NotExposedToAgents("Admin panel Character Tools UI only.")]
    public async ValueTask<JsonObject> ClearBuffsAsync(string characterName, string reason, CancellationToken cancellationToken)
    {
        await AdminChangeExecution.RequireAsync(executor, settings, AdminRoles.Operator, cancellationToken).ConfigureAwait(false);
        var trimmedName = ValidateCharacterName(characterName);
        var cleanReason = ValidateReason(reason);

        var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        using var lookup = persistence.CreateNewPlayerContext(config);
        var account = await lookup.GetAccountByCharacterNameAsync(trimmedName, cancellationToken).ConfigureAwait(false)
            ?? throw new AdminOperationException(
                L("Character not found.", "Không tìm thấy nhân vật."),
                AdminOperationErrorKind.InvalidInput);
        var ch = account.Characters.Single(c => string.Equals(c.Name, trimmedName, StringComparison.OrdinalIgnoreCase));

        return await executor.ExecuteAsync(
            AdminRoles.Operator,
            "character_tools_clear_buffs",
            new { characterName = ch.Name, account = account.LoginName, reason = cleanReason },
            async actor =>
            {
                var snapshot = await login.GetSnapshotAsync().ConfigureAwait(false);
                var onlineEntry = snapshot.FirstOrDefault(kv => string.Equals(kv.Key, account.LoginName, StringComparison.OrdinalIgnoreCase));
                if (onlineEntry.Key is null)
                {
                    throw new AdminOperationException(
                        L("Character must be online to clear live buffs.", "Nhân vật phải đang trực tuyến mới xóa được hiệu ứng."),
                        AdminOperationErrorKind.InvalidInput);
                }

                var liveServer = this.ResolveLiveServer(onlineEntry.Value);
                var live = await liveServer.GetPlayerAsync(ch.Name, cancellationToken).ConfigureAwait(false)
                    ?? throw new AdminOperationException(L(
                        "Character is not currently active in a map session.",
                        "Nhân vật hiện không hoạt động trong phiên bản đồ."));
                var result = await liveServer.ClearBuffsAsync(live.Character, live.CharacterId, cancellationToken).ConfigureAwait(false);
                if (!result.Succeeded)
                {
                    throw new AdminOperationException(result.Error ?? L("Failed to clear buffs.", "Không thể xóa hiệu ứng."));
                }

                this.RecordActivity(account.LoginName, ch.Name, actor.Name, 0, $"ClearBuffs | Reason: {cleanReason}");
                return new JsonObject
                {
                    ["characterName"] = ch.Name,
                    ["cleared"] = true,
                    ["reason"] = cleanReason,
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Edits level, master level, resets, base stats, Zen, or class for an OFFLINE character with a required reason.
    /// Refuses unsafe edits while the account is online.
    /// </summary>
    /// <param name="characterName">The exact character name.</param>
    /// <param name="request">The requested edits and reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The summary JSON payload.</returns>
    [NotExposedToAgents("Admin panel Character Tools UI only.")]
    public async ValueTask<JsonObject> EditOfflineCharacterAsync(string characterName, CharacterEditRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var caller = await AdminChangeExecution.RequireAsync(executor, settings, AdminRoles.Operator, cancellationToken).ConfigureAwait(false);
        var trimmedName = ValidateCharacterName(characterName);
        var cleanReason = ValidateReason(request.Reason);

        var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        using var lookup = persistence.CreateNewPlayerContext(config);
        var account = await lookup.GetAccountByCharacterNameAsync(trimmedName, cancellationToken).ConfigureAwait(false)
            ?? throw new AdminOperationException(
                L("Character not found.", "Không tìm thấy nhân vật."),
                AdminOperationErrorKind.InvalidInput);

        // K3: raising Zen, level, resets or stats sets a value, which only the host may do (like the /set... commands).
        var current = account.Characters.FirstOrDefault(c => string.Equals(c.Name, trimmedName, StringComparison.OrdinalIgnoreCase));
        if (current is null || RaisesValue(current, request))
        {
            await executor.Gifts.RequireHostAsync(
                caller,
                L("raise a character's Zen, level, resets or stats", "tăng Zen, cấp độ, số lần reset hoặc chỉ số của nhân vật"),
                cancellationToken).ConfigureAwait(false);
        }

        var online = await login.GetSnapshotAsync().ConfigureAwait(false);
        if (online.Keys.Any(k => string.Equals(k, account.LoginName, StringComparison.OrdinalIgnoreCase)))
        {
            throw new AdminOperationException(
                L(
                    "Unsafe edit refused: character is currently online. Disconnect them before changing level, stats, Zen, or class.",
                    "Từ chối chỉnh sửa không an toàn: nhân vật đang trực tuyến. Hãy ngắt kết nối trước khi đổi cấp, chỉ số, Zen hoặc lớp nhân vật."),
                AdminOperationErrorKind.InvalidInput);
        }

        CharacterClass? requestedClass = null;
        if (request.CharacterClassId is { } classId)
        {
            requestedClass = config.CharacterClasses.SingleOrDefault(c => c.GetId() == classId)
                ?? throw new AdminOperationException(
                    L("Selected character class was not found in configuration.", "Không tìm thấy lớp nhân vật đã chọn trong cấu hình."),
                    AdminOperationErrorKind.InvalidInput);
        }

        return await executor.ExecuteAsync(
            AdminRoles.Operator,
            "character_tools_edit_offline",
            new
            {
                characterName = trimmedName,
                account = account.LoginName,
                request.Level,
                request.MasterLevel,
                request.Resets,
                request.Strength,
                request.Agility,
                request.Vitality,
                request.Energy,
                request.Leadership,
                request.Zen,
                request.CharacterClassId,
                request.GivePointsForAddedLevels,
                reason = cleanReason,
            },
            async actor =>
            {
                var zenDelta = 0L;
                var summary = string.Empty;
                var rewardNoteEn = string.Empty;
                var rewardNoteVi = string.Empty;
                await this.WithOfflineReservationAsync(
                    account.LoginName,
                    async () =>
                    {
                        using var edit = persistence.CreateNewPlayerContext(config);
                        var lockedAccount = await edit.GetAccountByCharacterNameAsync(trimmedName, cancellationToken).ConfigureAwait(false)
                            ?? throw new AdminOperationException(L("Character no longer exists.", "Nhân vật không còn tồn tại."));
                        var lockedChar = lockedAccount.Characters.Single(c => string.Equals(c.Name, trimmedName, StringComparison.OrdinalIgnoreCase));

                        var beforeLevel = ReadStat(lockedChar, Stats.Level);
                        var beforeMasterLevel = ReadStat(lockedChar, Stats.MasterLevel);
                        var beforeMasterPoints = lockedChar.MasterLevelUpPoints;
                        var beforeZen = lockedChar.Inventory?.Money ?? 0;
                        var beforeClassObj = lockedChar.CharacterClass;
                        var beforeClass = beforeClassObj?.Name.ToString() ?? string.Empty;

                        // Everything is checked before the first change: a refused value must not leave the others changed.
                        var targetClass = requestedClass is null ? lockedChar.CharacterClass : config.CharacterClasses.Single(c => c.GetId() == requestedClass.GetId());
                        var downgradedFromMaster = beforeClassObj?.IsMasterClass is true
                            && targetClass is { IsMasterClass: false }
                            && targetClass.GetId() != beforeClassObj.GetId();
                        var changes = GetStatChanges(lockedChar, targetClass, config, request);
                        if (request.Zen is { } targetZen && targetZen != beforeZen)
                        {
                            if (targetZen < 0 || targetZen > config.MaximumInventoryMoney)
                            {
                                throw OutOfRange("Zen", 0, config.MaximumInventoryMoney);
                            }

                            var inv = lockedChar.Inventory ?? throw new AdminOperationException(L("Character inventory is missing.", "Thiếu túi đồ nhân vật."));
                            zenDelta = targetZen - inv.Money;
                            inv.Money = targetZen;
                        }

                        lockedChar.CharacterClass = targetClass;
                        AddMissingStats(edit, lockedChar);
                        foreach (var (stat, value) in changes)
                        {
                            foreach (var attribute in lockedChar.Attributes.Where(a => a.Definition?.Id == stat.Id))
                            {
                                attribute.Value = value;
                            }
                        }

                        var masterSkillsRemoved = 0;
                        if (downgradedFromMaster)
                        {
                            foreach (var attribute in lockedChar.Attributes.Where(a => a.Definition?.Id == Stats.MasterLevel.Id))
                            {
                                attribute.Value = 0;
                            }

                            lockedChar.MasterExperience = 0;
                            lockedChar.MasterLevelUpPoints = 0;
                            var masterSkills = lockedChar.LearnedSkills.Where(e => e.Skill?.MasterDefinition is not null).ToList();
                            masterSkillsRemoved = masterSkills.Count;
                            foreach (var entry in masterSkills)
                            {
                                lockedChar.LearnedSkills.Remove(entry);
                                await edit.DeleteAsync(entry).ConfigureAwait(false);
                            }
                        }

                        var level = ReadStat(lockedChar, Stats.Level);
                        var masterLevel = ReadStat(lockedChar, Stats.MasterLevel);
                        var classChanged = targetClass is not null && targetClass.GetId() != beforeClassObj?.GetId();
                        if (level != beforeLevel)
                        {
                            lockedChar.Experience = ResetApplier.ExperienceOfLevel(GameContext.BuildExperienceTable(config.ExperienceFormula, config.MaximumLevel), level);
                        }

                        if (masterLevel != beforeMasterLevel)
                        {
                            var table = GameContext.BuildMasterExperienceTable(config.MasterExperienceFormula, config.MaximumMasterLevel);
                            lockedChar.MasterExperience = ResetApplier.ExperienceOfMasterLevel(table, masterLevel);
                        }

                        var points = 0;
                        var masterPoints = 0;
                        if (request.GivePointsForAddedLevels)
                        {
                            points = PointsOfLevels(lockedChar, config, Stats.PointsPerLevelUp, level - beforeLevel, lockedChar.LevelUpPoints);
                            lockedChar.LevelUpPoints += points;
                            masterPoints = PointsOfLevels(lockedChar, config, Stats.MasterPointsPerLevelUp, masterLevel - beforeMasterLevel, lockedChar.MasterLevelUpPoints);
                            lockedChar.MasterLevelUpPoints += masterPoints;
                        }

                        var removedSkillsEn = new List<string>();
                        var refundedMasterPoints = 0;
                        if (classChanged && targetClass is not null)
                        {
                            // Keep skills usable by the target class OR any later class in its NextGenerationClass promotion chain.
                            var allowedClassIds = new HashSet<Guid> { targetClass.GetId() };
                            var cursor = targetClass;
                            while (cursor.NextGenerationClass is { } next && allowedClassIds.Add(next.GetId()))
                            {
                                cursor = next;
                            }

                            var unusableSkills = lockedChar.LearnedSkills
                                .Where(e => e.Skill is { QualifiedCharacters.Count: > 0 } s
                                    && !s.QualifiedCharacters.Any(qc => allowedClassIds.Contains(qc.GetId())))
                                .ToList();
                            var switchingBetweenMasterClasses = !downgradedFromMaster
                                && beforeClassObj?.IsMasterClass is true
                                && targetClass.IsMasterClass;
                            foreach (var entry in unusableSkills)
                            {
                                var skillName = entry.Skill!.Name.ToString();
                                if (!string.IsNullOrWhiteSpace(skillName))
                                {
                                    removedSkillsEn.Add(skillName);
                                }

                                // Match SkillListField.razor.cs: every level of a master skill costs 1 master point.
                                if (switchingBetweenMasterClasses && entry.Skill.MasterDefinition is not null)
                                {
                                    refundedMasterPoints += entry.Level;
                                }

                                lockedChar.LearnedSkills.Remove(entry);
                                await edit.DeleteAsync(entry).ConfigureAwait(false);
                            }

                            if (refundedMasterPoints > 0)
                            {
                                lockedChar.MasterLevelUpPoints += refundedMasterPoints;
                            }
                        }

                        if (classChanged || request.GiveClassQuestRewards)
                        {
                            (rewardNoteEn, rewardNoteVi) = await ApplySkippedClassQuestRewardsAsync(edit, lockedChar, targetClass, config, level).ConfigureAwait(false);
                        }

                        if (removedSkillsEn.Count > 0)
                        {
                            var removedList = string.Join(", ", removedSkillsEn);
                            var refundEn = refundedMasterPoints > 0 ? $" Refunded {refundedMasterPoints} master skill point(s)." : string.Empty;
                            var refundVi = refundedMasterPoints > 0 ? $" Đã hoàn {refundedMasterPoints} điểm kỹ năng Master." : string.Empty;
                            var removedNoteEn = $"Removed skills the new class cannot use: {removedList}.{refundEn}";
                            var removedNoteVi = $"Đã gỡ kỹ năng lớp mới không dùng được: {removedList}.{refundVi}";
                            rewardNoteEn = string.IsNullOrEmpty(rewardNoteEn) ? removedNoteEn : $"{removedNoteEn} {rewardNoteEn}";
                            rewardNoteVi = string.IsNullOrEmpty(rewardNoteVi) ? removedNoteVi : $"{removedNoteVi} {rewardNoteVi}";
                        }

                        await AdminChangeExecution.SaveAsync(edit, cancellationToken).ConfigureAwait(false);
                        var masterText = masterLevel != beforeMasterLevel ? $" M:{beforeMasterLevel}->{masterLevel}" : string.Empty;
                        var masterResetText = downgradedFromMaster ? $" MasterSkills:{masterSkillsRemoved}->0 MasterPoints:{beforeMasterPoints}->0" : string.Empty;
                        var pointsText = (points > 0 ? $" Points:+{points}" : string.Empty) + (masterPoints > 0 ? $" MasterPoints:+{masterPoints}" : string.Empty);
                        var questText = string.IsNullOrEmpty(rewardNoteEn) ? string.Empty : $" {rewardNoteEn}";
                        summary = $"EditOffline L:{beforeLevel}->{level}{masterText}{masterResetText} Z:{beforeZen}->{lockedChar.Inventory?.Money ?? 0} C:{beforeClass}->{lockedChar.CharacterClass?.Name}{pointsText}{questText} | Reason: {cleanReason}";
                    }).ConfigureAwait(false);

                this.RecordActivity(account.LoginName, trimmedName, actor.Name, zenDelta, summary);
                return new JsonObject
                {
                    ["characterName"] = trimmedName,
                    ["updated"] = true,
                    ["reason"] = cleanReason,
                    ["summary"] = summary,
                    ["classQuestRewardsEn"] = rewardNoteEn,
                    ["classQuestRewardsVi"] = rewardNoteVi,
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask<(string En, string Vi)> ApplySkippedClassQuestRewardsAsync(
        IPlayerContext edit,
        Character lockedChar,
        CharacterClass? targetClass,
        GameConfiguration config,
        int level)
    {
        if (targetClass is null || ClassicRules.Active || config.MaximumMasterLevel <= 0)
        {
            return (string.Empty, string.Empty);
        }

        // Trace the target class's ancestor lineage from season configuration (e.g. Fairy Elf -> Muse Elf -> High Elf).
        var lineageIds = new HashSet<Guid> { targetClass.GetId() };
        var added = true;
        while (added)
        {
            added = false;
            foreach (var cls in config.CharacterClasses)
            {
                if (cls.NextGenerationClass is { } next && lineageIds.Contains(next.GetId()) && lineageIds.Add(cls.GetId()))
                {
                    added = true;
                }
            }
        }

        var grantedEn = new List<string>();
        var grantedVi = new List<string>();
        var skippedEn = new List<string>();
        var skippedVi = new List<string>();
        var minSkippedLevel = int.MaxValue;

        var classQuests = config.Monsters
            .SelectMany(m => m.Quests)
            .Where(q => q.Group == QuestExtensions.ClassQuestGroup
                && q.QualifiedCharacter is { } qc
                && lineageIds.Contains(qc.GetId())
                && (qc.GetId() != targetClass.GetId() || level >= q.MinimumCharacterLevel))
            .OrderBy(q => q.MinimumCharacterLevel)
            .ThenBy(q => q.Number);

        foreach (var quest in classQuests)
        {
            var isPriorClassQuest = quest.QualifiedCharacter!.GetId() != targetClass.GetId();
            var questRewardGranted = false;
            if (level >= quest.MinimumCharacterLevel)
            {
                foreach (var skillReward in quest.Rewards.Where(r => r.RewardType == QuestRewardType.Skill && r.SkillReward is not null))
                {
                    var skill = skillReward.SkillReward!;
                    if (!ClassicRules.IsSkillAllowed(skill.Number))
                    {
                        continue;
                    }

                    if (lockedChar.LearnedSkills.Any(e => e.Skill?.Number == skill.Number))
                    {
                        continue;
                    }

                    var entry = edit.CreateNew<SkillEntry>();
                    entry.Skill = skill;
                    entry.Level = 0;
                    lockedChar.LearnedSkills.Add(entry);
                    questRewardGranted = true;

                    var skillName = skill.Name.ToString();
                    if (!string.IsNullOrWhiteSpace(skillName))
                    {
                        grantedEn.Add(skillName);
                        grantedVi.Add(skillName);
                    }
                }

                // Grant GainHeroStatusQuestCompleted and its sibling +1 point/level reward only if not already completed.
                var hasHeroStatusFlag = quest.Rewards.Any(r =>
                    r.RewardType == QuestRewardType.Attribute
                    && r.AttributeReward?.Id == Stats.GainHeroStatusQuestCompleted.Id);
                if (hasHeroStatusFlag && ReadStat(lockedChar, Stats.GainHeroStatusQuestCompleted) < 1)
                {
                    foreach (var attrReward in quest.Rewards.Where(r => r.RewardType == QuestRewardType.Attribute && r.AttributeReward is not null))
                    {
                        var attrDef = attrReward.AttributeReward!;
                        var statAttr = lockedChar.Attributes.FirstOrDefault(a => a.Definition?.Id == attrDef.Id);
                        if (statAttr is null)
                        {
                            var resolvedDef = config.Attributes.FirstOrDefault(a => a.Id == attrDef.Id) ?? attrDef;
                            statAttr = edit.CreateNew<StatAttribute>(resolvedDef, 0f);
                            lockedChar.Attributes.Add(statAttr);
                        }

                        if (attrDef.Id == Stats.GainHeroStatusQuestCompleted.Id)
                        {
                            statAttr.Value = Math.Max(statAttr.Value, attrReward.Value);
                        }
                        else
                        {
                            statAttr.Value += attrReward.Value;
                            if (attrDef.Id == Stats.PointsPerLevelUp.Id)
                            {
                                lockedChar.LevelUpPoints += Math.Max(0, level - quest.MinimumCharacterLevel) * (int)attrReward.Value;
                            }
                        }
                    }

                    questRewardGranted = true;
                    grantedEn.Add("Gain Hero Status (+1 point/level)");
                    grantedVi.Add("Gain Hero Status (+1 điểm/cấp)");
                }
            }
            else
            {
                foreach (var skillReward in quest.Rewards.Where(r => r.RewardType == QuestRewardType.Skill && r.SkillReward is not null))
                {
                    var skill = skillReward.SkillReward!;
                    if (!ClassicRules.IsSkillAllowed(skill.Number)
                        || lockedChar.LearnedSkills.Any(e => e.Skill?.Number == skill.Number))
                    {
                        continue;
                    }

                    var skillName = skill.Name.ToString();
                    if (!string.IsNullOrWhiteSpace(skillName))
                    {
                        skippedEn.Add($"{skillName} (from level {quest.MinimumCharacterLevel})");
                        skippedVi.Add($"{skillName} (từ cấp {quest.MinimumCharacterLevel})");
                        minSkippedLevel = Math.Min(minSkippedLevel, quest.MinimumCharacterLevel);
                    }
                }

                var hasHeroStatusFlag = quest.Rewards.Any(r =>
                    r.RewardType == QuestRewardType.Attribute
                    && r.AttributeReward?.Id == Stats.GainHeroStatusQuestCompleted.Id);
                if (hasHeroStatusFlag && ReadStat(lockedChar, Stats.GainHeroStatusQuestCompleted) < 1)
                {
                    skippedEn.Add($"Gain Hero Status (+1 point/level) (from level {quest.MinimumCharacterLevel})");
                    skippedVi.Add($"Gain Hero Status (+1 điểm/cấp) (từ cấp {quest.MinimumCharacterLevel})");
                    minSkippedLevel = Math.Min(minSkippedLevel, quest.MinimumCharacterLevel);
                }
            }

            if (questRewardGranted || isPriorClassQuest)
            {
                var questState = lockedChar.QuestStates.FirstOrDefault(s => s.Group == QuestExtensions.ClassQuestGroup);
                if (questState is null)
                {
                    questState = edit.CreateNew<CharacterQuestState>();
                    questState.Group = QuestExtensions.ClassQuestGroup;
                    lockedChar.QuestStates.Add(questState);
                }

                var prevLastFinished = questState.LastFinishedQuest;
                questState.SetFinished(quest);
                if (prevLastFinished is not null && prevLastFinished.Number > quest.Number)
                {
                    questState.LastFinishedQuest = prevLastFinished;
                }

                if (questState.ActiveQuest?.Number == quest.Number)
                {
                    await questState.ClearAsync(edit).ConfigureAwait(false);
                }
            }
        }

        var notesEn = new List<string>();
        var notesVi = new List<string>();
        if (grantedEn.Count > 0)
        {
            notesEn.Add($"Class-quest rewards granted: {string.Join(", ", grantedEn)}.");
            notesVi.Add($"Đã tặng phần thưởng nhiệm vụ chuyển lớp: {string.Join(", ", grantedVi)}.");
        }

        if (skippedEn.Count > 0)
        {
            var retryHintEn = minSkippedLevel < int.MaxValue ? $" Tick this again from level {minSkippedLevel}." : string.Empty;
            var retryHintVi = minSkippedLevel < int.MaxValue ? $" Hãy tích lại ô này khi nhân vật đạt cấp {minSkippedLevel}." : string.Empty;
            notesEn.Add($"Not granted (level too low): {string.Join(", ", skippedEn)}.{retryHintEn}");
            notesVi.Add($"Chưa tặng (chưa đủ cấp): {string.Join(", ", skippedVi)}.{retryHintVi}");
        }

        return (string.Join(" ", notesEn), string.Join(" ", notesVi));
    }

    private static string ValidateCharacterName(string characterName)
    {
        var trimmed = characterName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 10)
        {
            throw new AdminOperationException(
                L("A valid character name (1-10 characters) is required.", "Cần nhập tên nhân vật hợp lệ (1-10 ký tự)."),
                AdminOperationErrorKind.InvalidInput);
        }

        return trimmed;
    }

    private static string ValidateReason(string reason)
    {
        var trimmed = reason?.Trim() ?? string.Empty;
        if (trimmed.Length < 3)
        {
            throw new AdminOperationException(
                L("An operator reason (at least 3 characters) is required.", "Cần nhập lý do thao tác (tối thiểu 3 ký tự)."),
                AdminOperationErrorKind.InvalidInput);
        }

        return trimmed;
    }

    // The points for added levels need no check of their own: they are given only when a level is raised.
    private static bool RaisesValue(Character character, CharacterEditRequest request)
    {
        bool Above(AttributeDefinition def, int? target) => target is { } value && value > ReadStat(character, def);
        return Above(Stats.Level, request.Level)
            || Above(Stats.MasterLevel, request.MasterLevel)
            || Above(Stats.Resets, request.Resets)
            || Above(Stats.BaseStrength, request.Strength)
            || Above(Stats.BaseAgility, request.Agility)
            || Above(Stats.BaseVitality, request.Vitality)
            || Above(Stats.BaseEnergy, request.Energy)
            || Above(Stats.BaseLeadership, request.Leadership)
            || (request.Zen is { } zen && zen > (character.Inventory?.Money ?? 0));
    }

    private static int ReadStat(Character character, AttributeDefinition def)
        => (int)(character.Attributes.FirstOrDefault(a => a.Definition?.Id == def.Id)?.Value ?? 0);

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static AdminOperationException OutOfRange(string label, int min, int max) => new(
        L($"{label} must be between {min:N0} and {max:N0}. Nothing was saved.", $"{label} phải từ {min:N0} đến {max:N0}. Chưa lưu gì cả."),
        AdminOperationErrorKind.InvalidInput);

    /// <summary>Gets the values which differ from those of the character, and refuses the ones it can't have.</summary>
    private static List<(AttributeDefinition Stat, int Value)> GetStatChanges(Character character, CharacterClass? characterClass, GameConfiguration config, CharacterEditRequest request)
    {
        // The labels are those of the page.
        var fields = new (AttributeDefinition Stat, int? Target, int Min, int Max, string Label)[]
        {
            (Stats.Level, request.Level, 1, config.MaximumLevel, L("Level", "Cấp")),
            (Stats.MasterLevel, request.MasterLevel, 0, config.MaximumMasterLevel, L("Master", "Cấp Master")),
            (Stats.Resets, request.Resets, 0, int.MaxValue, L("Resets", "Số lần reset")),
            (Stats.BaseStrength, request.Strength, 0, short.MaxValue, "STR"),
            (Stats.BaseAgility, request.Agility, 0, short.MaxValue, "AGI"),
            (Stats.BaseVitality, request.Vitality, 0, short.MaxValue, "VIT"),
            (Stats.BaseEnergy, request.Energy, 0, short.MaxValue, "ENE"),
            (Stats.BaseLeadership, request.Leadership, 0, short.MaxValue, "CMD"),
        };

        var changes = new List<(AttributeDefinition Stat, int Value)>();
        foreach (var (stat, target, min, max, label) in fields)
        {
            // An unchanged value is kept, also above a maximum which the host lowered.
            if (target is not { } value || value == ReadStat(character, stat))
            {
                continue;
            }

            if (characterClass?.StatAttributes.Any(a => a.Attribute?.Id == stat.Id) is not true)
            {
                var className = characterClass?.Name.ToString() ?? "-";
                throw new AdminOperationException(
                    L($"{label} can't be set: the class {className} doesn't have it. Nothing was saved.", $"Không thể đặt {label}: lớp {className} không có chỉ số này. Chưa lưu gì cả."),
                    AdminOperationErrorKind.InvalidInput);
            }

            if (value < min || value > max)
            {
                throw OutOfRange(label, min, max);
            }

            changes.Add((stat, value));
        }

        return changes;
    }

    /// <summary>Adds the stats which the class has and the character doesn't, as the game does when the character enters.</summary>
    private static void AddMissingStats(IContext context, Character character)
    {
        var missing = character.CharacterClass?.StatAttributes
            .Where(a => a.Attribute is not null)
            .DistinctBy(a => a.Attribute!.Id)
            .Where(a => character.Attributes.All(c => c.Definition?.Id != a.Attribute!.Id))
            .ToList() ?? [];
        missing.ForEach(a => character.Attributes.Add(context.CreateNew<StatAttribute>(a.Attribute!, a.BaseValue)));
    }

    /// <summary>
    /// Gets the points for added levels, with the points per level which the game would use: the value of the character,
    /// which quests raise, and the fixed values of its class.
    /// </summary>
    private static int PointsOfLevels(Character character, GameConfiguration config, AttributeDefinition pointsPerLevel, int addedLevels, int currentPoints)
    {
        if (addedLevels <= 0)
        {
            return 0;
        }

        var perLevel = ReadStat(character, pointsPerLevel)
            + (character.CharacterClass?.BaseAttributeValues ?? []).Concat(config.GlobalBaseAttributeValues)
                .Where(a => a.Definition?.Id == pointsPerLevel.Id)
                .Sum(a => a.Value);
        return (int)Math.Clamp((long)perLevel * addedLevels, 0, int.MaxValue - Math.Max(0, currentPoints));
    }

    private static CharacterToolSnapshot BuildSnapshot(Character ch, Account account, bool isOnline, int? serverId)
        => new(
            ch.GetId(),
            ch.Name,
            account.LoginName,
            isOnline,
            serverId,
            ch.CharacterStatus.ToString(),
            ch.CharacterClass?.GetId() ?? Guid.Empty,
            ch.CharacterClass?.Name.ToString() ?? "-",
            (ushort)(ch.CurrentMap?.Number ?? 0),
            ch.CurrentMap?.Name.ToString() ?? "-",
            ch.PositionX,
            ch.PositionY,
            ReadStat(ch, Stats.Level),
            ReadStat(ch, Stats.MasterLevel),
            ReadStat(ch, Stats.Resets),
            ReadStat(ch, Stats.BaseStrength),
            ReadStat(ch, Stats.BaseAgility),
            ReadStat(ch, Stats.BaseVitality),
            ReadStat(ch, Stats.BaseEnergy),
            ReadStat(ch, Stats.BaseLeadership),
            ch.Inventory?.Money ?? 0,
            ch.LearnedSkills.Count(e => e.Skill?.MasterDefinition is not null));

    private static (byte X, byte Y) ResolveSafeTownCoordinates(GameMapDefinition map)
    {
        var terrain = new GameMapTerrain(map);
        var gate = map.GetSafezoneGate(terrain);
        if (gate is not null && terrain.WalkMap[gate.X1, gate.Y1])
        {
            return (gate.X1, gate.Y1);
        }

        for (int y = 0; y < 256; y++)
        {
            for (int x = 0; x < 256; x++)
            {
                if (terrain.SafezoneMap[x, y] && terrain.WalkMap[x, y])
                {
                    return ((byte)x, (byte)y);
                }
            }
        }

        for (int y = 0; y < 256; y++)
        {
            for (int x = 0; x < 256; x++)
            {
                if (terrain.WalkMap[x, y])
                {
                    return ((byte)x, (byte)y);
                }
            }
        }

        return (125, 125);
    }

    private IGameServerAdministration ResolveLiveServer(int serverId)
        => servers.Servers.OfType<IGameServer>().SingleOrDefault(s => s.Id == serverId) is { ServerState: ServerState.Started } server && server is IGameServerAdministration administration
            ? administration
            : throw new AdminOperationException(
                L("The owning game server or live administration channel is unavailable.", "Server game hoặc kênh quản trị trực tiếp hiện không khả dụng."),
                AdminOperationErrorKind.Unavailable);

    private async ValueTask WithOfflineReservationAsync(string loginName, Func<ValueTask> work)
    {
        var reservationId = RandomNumberGenerator.GetInt32(byte.MaxValue + 1, int.MaxValue);
        if (!await login.TryReserveAccountAsync(loginName, reservationId).ConfigureAwait(false))
        {
            throw new AdminOperationException(
                L("Account is online or reserved. Disconnect the account before editing.", "Tài khoản đang trực tuyến hoặc đang được giữ chỗ. Hãy ngắt kết nối trước khi chỉnh sửa."),
                AdminOperationErrorKind.InvalidInput);
        }

        Exception? failure = null;
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        try
        {
            await login.ReleaseAccountReservationAsync(loginName, reservationId).ConfigureAwait(false);
        }
        catch (Exception releaseEx)
        {
            throw new AdminOperationException(
                L("Offline operation completed, but releasing login reservation failed.", "Thao tác ngoại tuyến đã xong, nhưng nhả giữ chỗ đăng nhập thất bại."),
                AdminOperationErrorKind.Uncertain,
                failure is null ? releaseEx : new AggregateException(failure, releaseEx));
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private void RecordActivity(string accountLogin, string characterName, string adminActor, long zenDelta, string details)
    {
        var entry = new ActivityLogEntry
        {
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Administration,
            Account = accountLogin,
            Character = characterName,
            PartnerCharacter = adminActor,
            ItemSummary = "CharacterTools",
            ZenDelta = zenDelta,
            Details = details,
        };
        ActivityLogPlugIn.RecordExternal(entry, this.ActivityLogFileName);
    }
}
