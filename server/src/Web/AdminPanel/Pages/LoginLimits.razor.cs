// <copyright file="LoginLimits.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.GameLogic;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Unified Login limits page replacing ConnectServer IP limits, MaximumConnectionsPerIpPlugIn, and AntiCheat MaxConnectionsPerIp (C5).
/// </summary>
public partial class LoginLimits : ComponentBase
{
    private LoginLimitsSettings _settings = new();
    private string _newExceptionIp = string.Empty;
    private int _newExceptionLimit = 8;
    private string _newExceptionNote = string.Empty;
    private string? _message;
    private int _mostWindowsFromOneIp;
    private string _mostWindowsIp = string.Empty;
    private int _blockedToday;

    /// <summary>Gets or sets the settings path override (tests only).</summary>
    internal static Func<string>? SettingsPathForTests { get; set; }

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this._settings = LoginLimitsStore.Load(ResolvePath());
        this._blockedToday = LoginLimitsStore.GetBlockedToday();
        await this.ComputeRightNowAsync().ConfigureAwait(true);
    }

    private static string ResolvePath() =>
        SettingsPathForTests?.Invoke() ?? LoginLimitsStore.ResolveDefaultPath(AppContext.BaseDirectory);

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private async Task ComputeRightNowAsync()
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var gameServers = this.Services.GetService<IDictionary<int, IGameServer>>();
        if (gameServers is not null)
        {
            foreach (var server in gameServers.Values)
            {
                if (server is IGameServerContextProvider provider)
                {
                    foreach (var p in await provider.Context.GetPlayersAsync().ConfigureAwait(true))
                    {
                        var ip = LoginLimitsStore.NormalizeIp((p as IHasIpAddress)?.IpAddress);
                        if (!string.IsNullOrEmpty(ip))
                        {
                            counts[ip] = counts.GetValueOrDefault(ip) + 1;
                        }
                    }
                }
            }
        }

        if (counts.Count > 0)
        {
            var top = counts.OrderByDescending(kv => kv.Value).First();
            this._mostWindowsFromOneIp = top.Value;
            this._mostWindowsIp = top.Key;
        }
    }

    private void AddException()
    {
        var ip = LoginLimitsStore.NormalizeIp(this._newExceptionIp);
        if (string.IsNullOrWhiteSpace(ip))
        {
            return;
        }

        this._settings.Exceptions.RemoveAll(e => string.Equals(LoginLimitsStore.NormalizeIp(e.Ip), ip, StringComparison.Ordinal));
        this._settings.Exceptions.Add(new LoginLimitException
        {
            Ip = ip,
            Limit = Math.Clamp(this._newExceptionLimit, 0, 500),
            Note = this._newExceptionNote.Trim(),
        });
        this._newExceptionIp = string.Empty;
        this._newExceptionNote = string.Empty;
    }

    private void RemoveException(int index)
    {
        if (index >= 0 && index < this._settings.Exceptions.Count)
        {
            this._settings.Exceptions.RemoveAt(index);
        }
    }

    private void Save()
    {
        this._settings.MaxWindowsPerIp = Math.Clamp(this._settings.MaxWindowsPerIp, 0, 500);
        this._settings.MaxWindowsPerPc = Math.Clamp(this._settings.MaxWindowsPerPc, 0, 500);
        LoginLimitsStore.Save(ResolvePath(), this._settings);
        HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogPlugIn.RecordExternal(new HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogEntry
        {
            Id = $"login-limits-{Guid.NewGuid():N}",
            TimestampUtc = DateTime.UtcNow,
            Kind = HNMO.GameLogic.PlugIns.ActivityLog.ActivityKind.Administration,
            Account = "host",
            Details = $"Updated login limits: perIp={this._settings.MaxWindowsPerIp}, perPc={this._settings.MaxWindowsPerPc}, mode={this._settings.OverLimitMode}, exemptHost={this._settings.ExemptHostPc}, exceptions={this._settings.Exceptions.Count}.",
        });
        this._message = L("Login limits saved.", "Đã lưu giới hạn đăng nhập.");
    }
}
