// <copyright file="MoveChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// A chat command plugin which handles move commands.
/// </summary>
[Guid("4564AE2B-4819-4155-B5B2-FE2ED0CF7A7F")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MoveChatCommandPlugIn_Name), Description = nameof(PlugInResources.MoveChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(MoveChatCommandArgs), CharacterStatus.Normal)]
public class MoveChatCommandPlugIn : ChatCommandPlugInBase<MoveChatCommandArgs>
{
    private const string Command = "/move";

    private static readonly IReadOnlyDictionary<string, string> FallbackAliases =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["aida"] = "aida1",
            ["elbeland"] = "elveland",
            ["elbeland2"] = "elveland2",
            ["elbeland3"] = "elveland3",
            ["elvenland"] = "elveland",
            ["kanturu"] = "kantururuins1",
            ["swamp"] = "peaceswamp",
            ["karutan"] = "karutan1",
        };

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player sender, MoveChatCommandArgs arguments)
    {
        var senderIsGameMaster = sender.SelectedCharacter?.CharacterStatus == CharacterStatus.GameMaster;
        var isGameMasterWarpingCharacter = senderIsGameMaster && !string.IsNullOrWhiteSpace(arguments.MapIdOrName);

        if (isGameMasterWarpingCharacter)
        {
            if (!await this.AuthorizeGmCommandBranchAsync(sender).ConfigureAwait(false))
            {
                return;
            }

            var targetPlayer = await this.GetPlayerByCharacterNameAsync(sender, arguments.Target!).ConfigureAwait(false);
            var exitGate = await this.GetExitGateAsync(sender, arguments.MapIdOrName!, arguments.Coordinates).ConfigureAwait(false);
            if (targetPlayer is null || exitGate is null)
            {
                return;
            }

            await targetPlayer.WarpToAsync(exitGate).ConfigureAwait(false);

            if (!targetPlayer.Name.Equals(sender.Name))
            {
                await targetPlayer.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MovedByGameMaster)).ConfigureAwait(false);
                await sender.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MovedPlayerResult), this.Key, targetPlayer.Name, exitGate!.Map!.Name.GetTranslation(sender.Culture), targetPlayer.Position.X, targetPlayer.Position.Y).ConfigureAwait(false);
            }
        }
        else
        {
            var warpInfo = this.GetWarpInfo(sender, arguments.Target!);
            if (warpInfo is null && !senderIsGameMaster && !string.IsNullOrWhiteSpace(arguments.MapIdOrName))
            {
                warpInfo = ResolveFallbackWarpInfo(sender, $"{arguments.Target} {arguments.MapIdOrName}");
            }

            warpInfo ??= ResolveFallbackWarpInfo(sender, arguments.Target!);
            if (warpInfo != null)
            {
                await new WarpAction().WarpToAsync(sender, warpInfo).ConfigureAwait(false);
            }
            else
            {
                var isVi = string.Equals(sender.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
                await sender.ShowBlueMessageAsync(
                    isVi ? $"Không tìm thấy bản đồ hoặc điểm đến '{arguments.Target}'." : $"Map or destination '{arguments.Target}' was not found.").ConfigureAwait(false);
            }
        }
    }

    private static WarpInfo? ResolveFallbackWarpInfo(Player sender, string target)
    {
        if (string.IsNullOrWhiteSpace(target) || ushort.TryParse(target, out _))
        {
            return null;
        }

        var normalizedTarget = NormalizeWarpKey(target);
        if (normalizedTarget.Length == 0)
        {
            return null;
        }

        var warps = sender.GameContext.Configuration.WarpList
            .OrderBy(w => w.Index)
            .ThenBy(w => w.LevelRequirement)
            .ToList();

        return FindByNormalizedName(warps, static w => w.Name, sender.Culture, normalizedTarget)
            ?? FindByNormalizedName(warps, static w => w.Gate?.Map?.Name, sender.Culture, normalizedTarget)
            ?? (FallbackAliases.TryGetValue(normalizedTarget, out var aliasKey)
                ? FindByNormalizedName(warps, static w => w.Name, sender.Culture, aliasKey)
                    ?? FindByNormalizedName(warps, static w => w.Gate?.Map?.Name, sender.Culture, aliasKey)
                : null);
    }

    private static WarpInfo? FindByNormalizedName(
        IReadOnlyList<WarpInfo> warps,
        Func<WarpInfo, LocalizedString?> selector,
        CultureInfo culture,
        string normalizedKey)
    {
        foreach (var warp in warps)
        {
            if (selector(warp) is { } text && MatchesLocalizedKey(text, culture, normalizedKey))
            {
                return warp;
            }
        }

        return null;
    }

    private static bool MatchesLocalizedKey(LocalizedString text, CultureInfo culture, string normalizedKey)
    {
        return string.Equals(NormalizeWarpKey(text.GetTranslationAsSpan(culture)), normalizedKey, StringComparison.Ordinal)
            || string.Equals(NormalizeWarpKey(text.ValueInNeutralLanguageAsSpan), normalizedKey, StringComparison.Ordinal);
    }

    private static string NormalizeWarpKey(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(char.ToLowerInvariant(ch));
            }
        }

        return builder.ToString();
    }
}