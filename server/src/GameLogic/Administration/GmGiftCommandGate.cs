// <copyright file="GmGiftCommandGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using HNMO.Interfaces;

/// <summary>
/// K3: GM chat commands that give items, zen, points or stats only work for the host or a host-delegated admin, and
/// every use and refused use is written to <see cref="GmCommandLogRegistry"/>.
/// </summary>
public static class GmGiftCommandGate
{
    /// <summary>Outcome written for an allowed command.</summary>
    public const string Allowed = "Allowed";

    /// <summary>Outcome written for a refused command.</summary>
    public const string Refused = "Refused";

    /// <summary>
    /// Gets or sets the check of the admin panel. Without one (a game server without the admin panel), only the host's
    /// game accounts saved in <see cref="HostSettings.HostGameAccounts"/> may use these commands.
    /// </summary>
    public static IGmGiftAuthority? Authority { get; set; }

    /// <summary>Gets or sets an optional <see cref="HostSettings"/> file override (used by tests).</summary>
    public static string? HostSettingsPathOverride { get; set; }

    /// <summary>Checks the command, logs it, and tells the GM when it is refused.</summary>
    /// <param name="gameMaster">The GM.</param>
    /// <param name="command">The command.</param>
    /// <param name="target">The character it changes.</param>
    /// <param name="values">What it asks for.</param>
    /// <param name="reason">The reason given, if any.</param>
    /// <param name="itemCount">Item pieces it creates.</param>
    /// <param name="coinCount">Coins it gives.</param>
    /// <param name="hostOnly">Whether only the host may use it.</param>
    /// <returns><see langword="true"/> when the command may go ahead.</returns>
    public static async ValueTask<bool> AuthorizeAsync(
        Player gameMaster,
        string command,
        string target,
        string values,
        string? reason,
        long itemCount,
        long coinCount,
        bool hostOnly)
    {
        var login = gameMaster.Account?.LoginName ?? string.Empty;
        var cleanReason = reason?.Trim() ?? string.Empty;
        var isVi = gameMaster.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        string? refusal;
        string? playerRefusal = null;
        if (string.IsNullOrWhiteSpace(login))
        {
            refusal = "This GM character has no account.";
            playerRefusal = isVi ? "Nhân vật GM này chưa có tài khoản." : refusal;
        }
        else if (Authority is { } authority)
        {
            try
            {
                refusal = await authority.CheckAsync(login, command, target, values, cleanReason, itemCount, coinCount, hostOnly).ConfigureAwait(false);
                playerRefusal = refusal;
            }
            catch (Exception ex)
            {
                // Fail closed: a check that can't run doesn't allow anything.
                gameMaster.Logger.LogError(ex, "The gift check of {command} failed.", command);
                refusal = "Gift check is not available right now.";
                playerRefusal = isVi ? "Hiện không kiểm tra được quyền tặng quà." : refusal;
            }
        }
        else
        {
            (refusal, playerRefusal) = CheckHostOnly(login, isVi);
        }

        var entry = new GmCommandLogEntry(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            login,
            gameMaster.SelectedCharacter?.Name ?? string.Empty,
            command,
            target,
            values,
            cleanReason,
            refusal is null ? Allowed : Refused,
            refusal);
        try
        {
            GmCommandLogRegistry.Store.Append(entry);
        }
        catch (Exception ex)
        {
            // Nothing is given without a log row.
            gameMaster.Logger.LogError(ex, "The GM command log could not be written for {command}.", command);
            if (refusal is null)
            {
                refusal = "GM command log is not available right now.";
                playerRefusal = isVi ? "Hiện không ghi được nhật ký lệnh GM." : refusal;
            }
        }

        if (refusal is not null)
        {
            // Also in the server log, so a refused command can be diagnosed without the GM's chat.
            gameMaster.Logger.LogInformation("The gated GM command {command} of account {account} was refused: {refusal}", command, login, refusal);
            await gameMaster.ShowBlueMessageAsync($"{command}: {playerRefusal ?? refusal}").ConfigureAwait(false);
            return false;
        }

        return true;
    }

    /// <summary>Records whether an authorized GM command actually succeeded.</summary>
    /// <param name="gameMaster">The GM.</param>
    /// <param name="command">The command.</param>
    /// <param name="target">The character it changed.</param>
    /// <param name="values">What it asked for.</param>
    /// <param name="reason">The reason given, if any.</param>
    /// <param name="itemCount">Item pieces created.</param>
    /// <param name="coinCount">Coins given.</param>
    /// <param name="succeeded">Whether the command succeeded.</param>
    /// <param name="failureReason">Optional failure message.</param>
    /// <returns>A task representing the asynchronous write.</returns>
    public static ValueTask RecordOutcomeAsync(
        Player gameMaster,
        string command,
        string target,
        string values,
        string? reason,
        long itemCount,
        long coinCount,
        bool succeeded,
        string? failureReason = null)
    {
        if (Authority is not { } authority)
        {
            return ValueTask.CompletedTask;
        }

        var login = gameMaster.Account?.LoginName ?? string.Empty;
        if (string.IsNullOrWhiteSpace(login))
        {
            return ValueTask.CompletedTask;
        }

        return authority.RecordOutcomeAsync(
            login,
            command,
            target,
            values,
            reason?.Trim() ?? string.Empty,
            itemCount,
            coinCount,
            succeeded,
            failureReason);
    }

    private static (string? LogRefusal, string? PlayerRefusal) CheckHostOnly(string login, bool isVi)
    {
        var settings = HostSettingsStore.TryLoad(HostSettingsPathOverride ?? HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)) ?? new HostSettings();
        if (settings.HostGameAccounts.Any(a => string.Equals(a?.Trim(), login, StringComparison.OrdinalIgnoreCase)))
        {
            return (null, null);
        }

        const string En = "Only the host's game accounts may use this command.";
        return (En, isVi ? "Chỉ tài khoản game của chủ server mới dùng được lệnh này." : En);
    }
}
