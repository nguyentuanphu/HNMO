// <copyright file="HolidayGifts.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GiftBox;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.HolidayGifts;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Components;

/// <summary>
/// Admin Panel page "Holiday gifts" ("Quà lễ hội") for scheduling seasonal box drops,
/// giving gifts to online players, launching fireworks, and starting mini-games.
/// </summary>
public partial class HolidayGifts : ComponentBase
{
    private readonly List<GiftRow> _rows = [];
    private readonly List<GameMapDefinition> _maps = [];
    private readonly List<MiniGameButton> _events = [];
    private GameConfiguration? _config;
    private PlugInConfiguration? _plugInConfig;
    private HolidayGiftsConfiguration _holidayConfig = new();
    private bool _loading = true;
    private bool _saving;
    private string? _givingKey;
    private string? _statusMessage;
    private string? _errorMessage;

    [Inject]
    private IDataSource<GameConfiguration> DataSource { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private GiftBoxAdminOperations GiftBoxOperations { get; set; } = null!;

    [Inject]
    private LiveGameOperations LiveOperations { get; set; } = null!;

    [Inject]
    private IEnumerable<IGameServer> GameServers { get; set; } = [];

    private static bool IsVi => string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);

    private static string L(string en, string vi) => IsVi ? vi : en;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        try
        {
            this._config = await this.DataSource.GetOwnerAsync().ConfigureAwait(true);
            this._maps.Clear();
            this._maps.AddRange(this._config.Maps.Where(m => m.IsActive).OrderBy(m => m.Number));

            var plugInId = typeof(HolidayGiftsPlugIn).GUID;
            this._plugInConfig = this._config.PlugInConfigurations.FirstOrDefault(p => p.TypeId == plugInId);
            if (this._plugInConfig is not null && !string.IsNullOrWhiteSpace(this._plugInConfig.CustomConfiguration))
            {
                this._holidayConfig = JsonSerializer.Deserialize<HolidayGiftsConfiguration>(this._plugInConfig.CustomConfiguration) ?? new();
            }

            var isClassic = HnmoSeasonInstance.IsClassic;
            this._rows.Clear();
            foreach (var item in HolidayGiftsPlugIn.Catalog)
            {
                if (isClassic && !item.InClassic)
                {
                    continue;
                }

                var def = this._config.Items.FirstOrDefault(i => i.Group == item.Group && i.Number == item.Number);
                if (item.SeasonNineOnly && def is null)
                {
                    continue;
                }

                var isEmpty = def is null || !def.DropItems.Any(d => d.SourceItemLevel == item.Level);
                var rule = this._holidayConfig.Rules.FirstOrDefault(r => string.Equals(r.Key, item.Key, StringComparison.Ordinal))
                    ?? new HolidayGiftDropRule { Key = item.Key, Enabled = false, DropRatePercent = 1.0 };

                if (isEmpty)
                {
                    rule.Enabled = false;
                }

                this._rows.Add(new GiftRow(item, rule, isEmpty));
            }

            await this.LoadMiniGamesAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this._errorMessage = ex.Message;
        }
        finally
        {
            this._loading = false;
        }
    }

    private async Task LoadMiniGamesAsync()
    {
        this._events.Clear();
        var server = this.GameServers.FirstOrDefault();
        if (server is not IGameServerAdministration admin)
        {
            return;
        }

        try
        {
            var events = await admin.GetEventsAsync(CancellationToken.None).ConfigureAwait(true);
            foreach (var ev in events)
            {
                this._events.Add(new MiniGameButton(server.Id, ev.Type, ev.Type, ev.Enabled, ev.Active));
            }
        }
        catch
        {
            // Ignore when game server is offline.
        }
    }

    private void OnMapChanged(GiftRow row, ChangeEventArgs e)
    {
        row.Rule.MapNumbers.Clear();
        if (int.TryParse(e.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var mapNum))
        {
            row.Rule.MapNumbers.Add(mapNum);
        }
    }

    private async Task SaveAsync()
    {
        this._saving = true;
        this._statusMessage = null;
        this._errorMessage = null;
        try
        {
            if (this._plugInConfig is null)
            {
                this._errorMessage = L("Holiday Gifts plug-in configuration is not initialized yet.", "Cấu hình Holiday Gifts chưa được khởi tạo.");
                return;
            }

            var updated = new HolidayGiftsConfiguration
            {
                Rules = this._rows.Select(r => r.Rule).ToList(),
            };
            var json = JsonSerializer.Serialize(updated);
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(this._plugInConfig.GetId(), updated, json, apply: false, confirmationToken: null, CancellationToken.None).ConfigureAwait(true);
            var token = preview["confirmationToken"]?.GetValue<string>();
            await this.PluginOperations.ReplaceFromPanelAsync(this._plugInConfig.GetId(), updated, json, apply: true, confirmationToken: token, CancellationToken.None).ConfigureAwait(true);
            this._statusMessage = L("Holiday gift drop settings saved.", "Đã lưu cài đặt rớt quà lễ hội.");
        }
        catch (Exception ex)
        {
            this._errorMessage = ex.Message;
        }
        finally
        {
            this._saving = false;
        }
    }

    private async Task GiveNowAsync(GiftRow row)
    {
        this._givingKey = row.Item.Key;
        this._statusMessage = null;
        this._errorMessage = null;
        try
        {
            var draft = new GiftBoxSendDraft(
                Guid.NewGuid(),
                GiftBoxAudienceKind.Online,
                string.Empty,
                null,
                row.Item.NameEn,
                row.Item.NameVi,
                $"Holiday gift: {row.Item.NameEn}",
                $"Quà lễ hội: {row.Item.NameVi}",
                new GiftCodeReward
                {
                    Items =
                    [
                        new GiftCodeItem
                        {
                            Group = row.Item.Group,
                            Number = row.Item.Number,
                            Level = row.Item.Level,
                            Count = 1,
                            Durability = 1,
                        },
                    ],
                },
                DateTime.UtcNow.AddDays(7),
                Bound: true);

            var preview = await this.GiftBoxOperations.SendAsync(draft, $"Holiday gift: {row.Item.NameEn}", apply: false, confirmationToken: null, CancellationToken.None).ConfigureAwait(true);
            var token = preview["confirmationToken"]?.GetValue<string>();
            await this.GiftBoxOperations.SendAsync(draft, $"Holiday gift: {row.Item.NameEn}", apply: true, confirmationToken: token, CancellationToken.None).ConfigureAwait(true);
            this._statusMessage = L($"Sent {row.Item.NameEn} to all online players.", $"Đã gửi {row.Item.NameVi} cho tất cả người chơi đang trực tuyến.");
        }
        catch (Exception ex)
        {
            this._errorMessage = ex.Message;
        }
        finally
        {
            this._givingKey = null;
        }
    }

    private async Task LaunchFireworksAsync(bool christmas)
    {
        this._statusMessage = null;
        this._errorMessage = null;
        try
        {
            var count = 0;
            foreach (var server in this.GameServers)
            {
                if (server is IGameContext context)
                {
                    count += await HolidayGiftsPlugIn.LaunchFireworksAsync(context, christmas).ConfigureAwait(true);
                }
            }

            this._statusMessage = L($"Launched fireworks for {count} online player(s).", $"Đã bắn pháo hoa cho {count} người chơi đang online.");
        }
        catch (Exception ex)
        {
            this._errorMessage = ex.Message;
        }
    }

    private async Task StartMiniGameAsync(MiniGameButton ev)
    {
        this._statusMessage = null;
        this._errorMessage = null;
        try
        {
            var preview = await this.LiveOperations.StartEventAsync(ev.ServerId, ev.EventType, restart: false, apply: false, confirmationToken: null, CancellationToken.None).ConfigureAwait(true);
            var token = preview["confirmationToken"]?.GetValue<string>();
            await this.LiveOperations.StartEventAsync(ev.ServerId, ev.EventType, restart: false, apply: true, confirmationToken: token, CancellationToken.None).ConfigureAwait(true);
            this._statusMessage = L($"Started {ev.Label}.", $"Đã bắt đầu {ev.Label}.");
            await this.LoadMiniGamesAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this._errorMessage = ex.Message;
        }
    }

    private sealed class GiftRow(HolidayGiftCatalogItem item, HolidayGiftDropRule rule, bool isEmptyBox)
    {
        public HolidayGiftCatalogItem Item { get; } = item;

        public HolidayGiftDropRule Rule { get; } = rule;

        public bool IsEmptyBox { get; } = isEmptyBox;

        public string SelectedMapChoice => this.Rule.MapNumbers.Count > 0
            ? this.Rule.MapNumbers[0].ToString(CultureInfo.InvariantCulture)
            : string.Empty;
    }

    private sealed record MiniGameButton(int ServerId, string EventType, string Label, bool Enabled, bool Active);
}
