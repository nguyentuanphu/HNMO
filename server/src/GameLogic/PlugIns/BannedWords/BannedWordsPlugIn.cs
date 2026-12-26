// <copyright file="BannedWordsPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.BannedWords;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// Configurable EN/VI banned and reserved words filter for chat messages and character/guild/account names (ON by default).
/// </summary>
[PlugIn]
[Display(Name = "HNMO Banned Words Filter", Description = "Filters banned and reserved English and Vietnamese words in chat and character, guild, and account names (ON by default).")]
[Guid("7F4B2C91-5A18-4D62-B390-8E2C1D4F09A1")]
public sealed class BannedWordsPlugIn :
    IFeaturePlugIn,
    ISupportCustomConfiguration<BannedWordsConfiguration>,
    ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public BannedWordsConfiguration? Configuration { get; set; }

    /// <summary>
    /// Gets the active <see cref="BannedWordsPlugIn"/> from <paramref name="gameContext"/>, or <c>null</c> when disabled.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The active plug-in, or <c>null</c>.</returns>
    public static BannedWordsPlugIn? Get(IGameContext gameContext) =>
        gameContext.FeaturePlugIns.GetPlugIn<BannedWordsPlugIn>();

    /// <summary>
    /// Resolves whether the banned words filter is active and returns its effective configuration.
    /// </summary>
    /// <param name="gameConfiguration">The game configuration owning plug-in settings, if available.</param>
    /// <param name="plugInConfigurations">An optional explicit plug-in configuration sequence.</param>
    /// <returns>A tuple of <c>(IsActive, Configuration)</c>.</returns>
    public static (bool IsActive, BannedWordsConfiguration Configuration) ResolveConfiguration(
        GameConfiguration? gameConfiguration,
        IEnumerable<PlugInConfiguration>? plugInConfigurations = null)
    {
        var id = typeof(BannedWordsPlugIn).GUID;
        var row = (plugInConfigurations ?? gameConfiguration?.PlugInConfigurations)?.FirstOrDefault(p => p.TypeId == id);
        if (row is null)
        {
            return (true, new BannedWordsConfiguration { Migrated = true, MigrationNoticeDismissed = true });
        }

        return (row.IsActive, DeserializeConfiguration(row.CustomConfiguration));
    }

    /// <summary>
    /// Deserializes a stored <see cref="BannedWordsConfiguration"/> JSON payload safely.
    /// </summary>
    /// <param name="json">The raw JSON string.</param>
    /// <returns>The parsed configuration, or a fresh default configuration on blank/invalid input.</returns>
    public static BannedWordsConfiguration DeserializeConfiguration(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new BannedWordsConfiguration();
        }

        try
        {
            return SavedPlugInSettings.Read<BannedWordsConfiguration>(json) ?? new BannedWordsConfiguration();
        }
        catch (JsonException)
        {
            return new BannedWordsConfiguration();
        }
    }

    /// <summary>
    /// Applies the one-time 1.0.8 migration to a <see cref="PlugInConfiguration"/> row if not yet migrated.
    /// Preserves the host's existing <see cref="PlugInConfiguration.IsActive"/> state (never re-enabling a disabled filter),
    /// merges missing name-only reserved terms and default match modes, and marks <see cref="BannedWordsConfiguration.Migrated"/> as <c>true</c>.
    /// </summary>
    /// <param name="row">The plug-in configuration row.</param>
    /// <returns><c>true</c> if the configuration changed; otherwise <c>false</c>.</returns>
    public static bool ApplyOneTimeMigration(PlugInConfiguration row)
    {
        ArgumentNullException.ThrowIfNull(row);
        BannedWordsConfiguration cfg;
        try
        {
            cfg = SavedPlugInSettings.Read<BannedWordsConfiguration>(row.CustomConfiguration) ?? new BannedWordsConfiguration();
        }
        catch (JsonException)
        {
            // Settings which can't be read stay as they are: the defaults would replace the host's own words.
            return false;
        }

        if (cfg.Migrated)
        {
            return false;
        }

        cfg.ReservedEnglishWords ??= [];
        cfg.ReservedVietnameseWords ??= [];
        MergeMissingTerms(cfg.ReservedEnglishWords, BannedWordsConfiguration.DefaultEnglishReservedWords);
        MergeMissingTerms(cfg.ReservedVietnameseWords, BannedWordsConfiguration.DefaultVietnameseReservedWords);
        foreach (var (word, mode) in BannedWordsConfiguration.CreateDefaultWordMatchModes())
        {
            cfg.WordMatchModes.TryAdd(word, mode);
        }

        cfg.Migrated = true;
        cfg.MigrationNoticeDismissed = false;
        row.CustomConfiguration = JsonSerializer.Serialize(cfg);
        return true;
    }

    /// <summary>
    /// Evaluates whether an account or character name is allowed by the active <see cref="BannedWordsPlugIn"/> settings.
    /// </summary>
    /// <param name="name">The candidate name.</param>
    /// <param name="gameConfiguration">The game configuration owning plug-in settings, if available.</param>
    /// <param name="isGameMasterCharacter">Whether the character has <see cref="CharacterStatus.GameMaster"/>.</param>
    /// <param name="allowReservedName">Whether an administrator explicitly opted into allowing reserved names.</param>
    /// <returns>The match evaluation result when rejected, or an unmatched result when allowed.</returns>
    public static BannedWordsMatchResult EvaluateForAdminOrRegistration(
        string name,
        GameConfiguration? gameConfiguration,
        bool isGameMasterCharacter = false,
        bool allowReservedName = false)
    {
        if (allowReservedName)
        {
            return new BannedWordsMatchResult(false, null, name);
        }

        var (isActive, cfg) = ResolveConfiguration(gameConfiguration);
        if (!isActive || !cfg.FilterCharacterNames)
        {
            return new BannedWordsMatchResult(false, null, name);
        }

        if (isGameMasterCharacter && cfg.ExemptGameMasters)
        {
            return new BannedWordsMatchResult(false, null, name);
        }

        return BannedWordsEngine.EvaluateName(name, cfg);
    }

    private static void MergeMissingTerms(List<string> target, IEnumerable<string> additions)
    {
        var seen = new HashSet<string>(target.Select(BannedWordsEngine.FoldTermForKey), StringComparer.OrdinalIgnoreCase);
        var seenRaw = new HashSet<string>(target.Select(t => t.Trim()), StringComparer.OrdinalIgnoreCase);
        foreach (var word in additions)
        {
            var key = BannedWordsEngine.FoldTermForKey(word);
            if (!seenRaw.Contains(word) && (key.Length == 0 || !seen.Contains(key)))
            {
                target.Add(word);
                seenRaw.Add(word);
                if (key.Length > 0)
                {
                    seen.Add(key);
                }
            }
        }
    }

    /// <summary>
    /// Evaluates an outgoing chat message and either returns it censored or blocks delivery with a player notice.
    /// </summary>
    /// <param name="sender">The player sending the chat line.</param>
    /// <param name="message">The raw chat message.</param>
    /// <returns>A tuple indicating whether the message is allowed and the filtered message text.</returns>
    public static async ValueTask<(bool Allowed, string FilteredMessage)> FilterChatAsync(Player sender, string message)
    {
        if (Get(sender.GameContext) is not { } plugIn)
        {
            return (true, message);
        }

        var cfg = plugIn.Configuration ?? new BannedWordsConfiguration();
        if (!cfg.FilterChat || (cfg.ExemptGameMasters && sender.SelectedCharacter?.CharacterStatus is CharacterStatus.GameMaster))
        {
            return (true, message);
        }

        var result = BannedWordsEngine.EvaluateChat(message, cfg);
        if (!result.IsMatched)
        {
            return (true, message);
        }

        if (cfg.ChatAction == BannedWordChatAction.Block)
        {
            var isVi = sender.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
            var notice = isVi
                ? "Tin nhắn của bạn chứa từ ngữ bị cấm nên không được gửi."
                : "Your message contains restricted words and was not sent.";
            await sender.ShowBlueMessageAsync(notice).ConfigureAwait(false);
            return (false, message);
        }

        return (true, result.FilteredText);
    }

    /// <summary>
    /// Checks whether a proposed character name passes the active banned words filter.
    /// </summary>
    /// <param name="player">The player creating the character.</param>
    /// <param name="characterName">The proposed character name.</param>
    /// <returns><c>true</c> if allowed; otherwise <c>false</c> after sending a localized notice.</returns>
    public static async ValueTask<bool> IsCharacterNameAllowedAsync(Player player, string characterName)
    {
        if (Get(player.GameContext) is not { } plugIn)
        {
            return true;
        }

        var cfg = plugIn.Configuration ?? new BannedWordsConfiguration();
        if (!cfg.FilterCharacterNames)
        {
            return true;
        }

        var result = BannedWordsEngine.EvaluateName(characterName, cfg);
        if (!result.IsMatched)
        {
            return true;
        }

        var isVi = player.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        var notice = isVi
            ? "Tên nhân vật chứa từ ngữ bị cấm."
            : "This character name contains restricted words.";
        await player.ShowBlueMessageAsync(notice).ConfigureAwait(false);
        return false;
    }

    /// <summary>
    /// Checks whether a proposed guild name passes the active banned words filter.
    /// </summary>
    /// <param name="creator">The player creating the guild.</param>
    /// <param name="guildName">The proposed guild name.</param>
    /// <returns><c>true</c> if allowed; otherwise <c>false</c> after sending a localized notice.</returns>
    public static async ValueTask<bool> IsGuildNameAllowedAsync(Player creator, string guildName)
    {
        if (Get(creator.GameContext) is not { } plugIn)
        {
            return true;
        }

        var cfg = plugIn.Configuration ?? new BannedWordsConfiguration();
        if (!cfg.FilterGuildNames || (cfg.ExemptGameMasters && creator.SelectedCharacter?.CharacterStatus is CharacterStatus.GameMaster))
        {
            return true;
        }

        var result = BannedWordsEngine.EvaluateName(guildName, cfg);
        if (!result.IsMatched)
        {
            return true;
        }

        var isVi = creator.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        var notice = isVi
            ? "Tên hội (Guild) chứa từ ngữ bị cấm."
            : "This guild name contains restricted words.";
        await creator.ShowBlueMessageAsync(notice).ConfigureAwait(false);
        return false;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new BannedWordsConfiguration
    {
        Migrated = true,
        MigrationNoticeDismissed = true,
    };
}
