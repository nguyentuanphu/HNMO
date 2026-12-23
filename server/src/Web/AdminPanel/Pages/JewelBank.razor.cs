// <copyright file="JewelBank.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin configuration and database receipt history page for <see cref="JewelBankPlugIn"/>.
/// </summary>
public partial class JewelBank : ComponentBase
{
    private static readonly TimeZoneInfo SydneyZone = ResolveSydneyZone();
    private JewelBankConfiguration? _configuration;
    private JewelBankEntryConfig? _newJewel;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private bool _isImporting;
    private IReadOnlyList<AssetOperationSummary> _receipts = [];
    private JewelBankImportReport? _importPreview;
    private string _accountLogin = string.Empty;
    private bool _accountChecked;
    private IReadOnlyDictionary<string, (int Free, int Bound)>? _accountBalances;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private JewelBankOperations JewelBankOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<JewelBank> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // Admin operations require the interactive panel circuit.
        if (firstRender)
        {
            await this.LoadAsync().ConfigureAwait(true);
            this.StateHasChanged();
        }
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string SydneyTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), SydneyZone)
            .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static TimeZoneInfo ResolveSydneyZone() => HNMO.Interfaces.HostSettings.CurrentTimeZone();

    private static string KindCaption(string kind) => kind switch
    {
        "jewel-deposit" => L("Put in", "Gửi vào"),
        "jewel-withdraw" => L("Taken out in the game", "Rút trong game"),
        JewelBankPlugIn.WebsiteWithdrawKind => L("Taken out on the website", "Rút trên website"),
        "jewel-delivery" => L("Handed over in the game", "Đã giao trong game"),
        JewelBankDatabaseImport.BalanceKind or "jewel-import-pending" => L("Taken over from the older version", "Chuyển từ phiên bản cũ"),
        _ => kind,
    };

    private static string SourceCaption(string source) => source switch
    {
        "game" => L("Game", "Trong game"),
        "website" or "web" => "Website",
        _ => source,
    };

    private static void ChooseJewel(JewelBankEntryConfig jewel, GameObjectChoice choice)
    {
        jewel.Group = (byte)choice.Group;
        jewel.Number = (short)choice.Number;
        jewel.NameEn = choice.Name.ValueInNeutralLanguage;
        jewel.NameVi = choice.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) is { Length: > 0 } name ? name : jewel.NameEn;
    }

    private static string ClearSummary(JewelBankConfiguration c)
    {
        var price = EventText.Reward(c.ClearMasterCoins, c.ClearMasterCoinType, c.ClearMasterZen);
        return price.Length == 0
            ? L("Taking the points back is free.", "Tẩy điểm miễn phí.")
            : string.Format(L("Taking the points back costs {0}.", "Mỗi lần tẩy điểm tốn {0}."), price);
    }

    private string BankSummary(JewelBankConfiguration c)
    {
        var names = c.Jewels.Where(j => j.Enabled).Select(j => L(j.NameEn, j.NameVi)).ToList();
        if (names.Count == 0)
        {
            return L("Players can't store anything: no jewel is switched on.", "Người chơi không gửi được gì: chưa bật loại ngọc nào.");
        }

        var where = (c.SafeZoneOnly, c.AllowWebsite) switch
        {
            (true, true) => L("in a safe zone of the game and on the website", "trong vùng an toàn của game và trên website"),
            (true, false) => L("in a safe zone of the game", "trong vùng an toàn của game"),
            (false, true) => L("everywhere in the game and on the website", "ở bất kỳ đâu trong game và trên website"),
            _ => L("everywhere in the game", "ở bất kỳ đâu trong game"),
        };
        var fee = c.DepositZenFee == 0 && c.WithdrawZenFee == 0
            ? L("It is free.", "Miễn phí.")
            : string.Format(L("Putting in costs {0} Zen, taking out {1} Zen.", "Gửi tốn {0} Zen, rút tốn {1} Zen."), EventText.Amount(c.DepositZenFee), EventText.Amount(c.WithdrawZenFee));
        return string.Format(L("Players use it {0}. They can store {1}. {2}", "Người chơi dùng {0}. Có thể gửi {1}. {2}"), where, EventText.And(names), fee);
    }

    /// <summary>"2 × Jewel of Bless" for the "bless:2" of a stored movement.</summary>
    private string JewelsOf(string? detail)
    {
        var jewels = (detail ?? string.Empty).Split(['|', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(part => (Part: part, Colon: part.LastIndexOf(':')))
            .Where(part => part.Colon > 0 && !part.Part.StartsWith("fee:", StringComparison.Ordinal) && int.TryParse(part.Part[(part.Colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            .Select(part => $"{part.Part[(part.Colon + 1)..]} × {this.JewelName(part.Part[..part.Colon])}")
            .ToList();
        return EventText.And(jewels);
    }

    private void AddJewel(GameObjectChoice choice)
    {
        if (this._configuration is not { } configuration)
        {
            return;
        }

        var number = configuration.Jewels.Count + 1;
        while (configuration.Jewels.Any(j => string.Equals(j.Key, $"jewel{number}", StringComparison.OrdinalIgnoreCase)))
        {
            number++;
        }

        this._newJewel = new JewelBankEntryConfig { Key = $"jewel{number}" };
        ChooseJewel(this._newJewel, choice);
        configuration.Jewels.Add(this._newJewel);
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<JewelBankConfiguration>(
                this.PersistenceContextProvider,
                typeof(JewelBankPlugIn),
                default).ConfigureAwait(true);

            this._isActive = isActive;
            var cfg = saved ?? new JewelBankConfiguration();
            cfg = JsonSerializer.Deserialize<JewelBankConfiguration>(JsonSerializer.Serialize(cfg)) ?? new JewelBankConfiguration();
            this._configuration = cfg;

            this._receipts = await this.JewelBankOperations.LoadReceiptsAsync(100).ConfigureAwait(true);
            this._importPreview = await this.JewelBankOperations.PreviewImportAsync(cfg.FileName).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Jewel Bank settings.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private JewelBankEntryConfig? FindJewel(string key) =>
        this._configuration?.Jewels.FirstOrDefault(j => string.Equals(j.Key, JewelBankEngine.SplitBankKey(key).Key, StringComparison.OrdinalIgnoreCase));

    private string JewelName(string key)
    {
        var name = this.FindJewel(key) is { } jewel ? L(jewel.NameEn, jewel.NameVi) : JewelBankEngine.SplitBankKey(key).Key;
        return key.StartsWith(JewelBankEngine.BoundKeyPrefix, StringComparison.OrdinalIgnoreCase) ? name + L(" (bound)", " (đã khóa)") : name;
    }

    // K3: one account's free and bound balances, side by side.
    private async Task LoadAccountAsync()
    {
        try
        {
            this._accountBalances = await this.JewelBankOperations.LoadAccountBalancesAsync(this._accountLogin).ConfigureAwait(true);
            this._accountChecked = true;
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Jewel Bank balances of an account.");
            this.ToastService.ShowError(ex.Message);
        }
    }

    private async Task RunImportAsync()
    {
        if (this._configuration is not { } cfg || this._isImporting)
        {
            return;
        }

        this._isImporting = true;
        try
        {
            var result = await this.JewelBankOperations.RunImportAsync(cfg.FileName).ConfigureAwait(true);
            this.ToastService.ShowSuccess(string.Format(
                CultureInfo.CurrentUICulture,
                Resources.JewelBankImportDone,
                result.Imported.Count,
                result.AlreadyImported,
                result.Conflicts.Count));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error importing Jewel Bank JSON data.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isImporting = false;
        }
    }

    private async Task SaveAsync()
    {
        if (this._configuration is not { } cfg)
        {
            return;
        }

        cfg.Jewels = cfg.Jewels.Where(j => !string.IsNullOrWhiteSpace(j.Key)).ToList();
        this._isSaving = true;
        try
        {
            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(JewelBankPlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<JewelBankConfiguration>(this.PersistenceContextProvider, typeof(JewelBankPlugIn), default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            this.ToastService.ShowSuccess(L("Saved Jewel Bank settings.", "Đã lưu cài đặt Ngân hàng ngọc."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Jewel Bank settings.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
