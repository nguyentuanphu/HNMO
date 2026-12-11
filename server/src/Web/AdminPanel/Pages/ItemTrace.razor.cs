// <copyright file="ItemTrace.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.AspNetCore.Components;

/// <summary>
/// Admin Panel page <c>/item-trace</c> (K4): searches item origin + movement timelines and flags items without origin records.
/// </summary>
public partial class ItemTrace : ComponentBase
{
    private readonly bool _isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
    private string _query = string.Empty;
    private string? _searchError;
    private List<TraceResult> _results = [];
    private IReadOnlyList<MissingOriginItemReport> _missingOrigins = [];
    private bool _hasScanned;
    private bool _scanning;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private IDataSource<GameConfiguration> GameConfigurationSource { get; set; } = null!;

    private string L(string en, string vi) => this._isVi ? vi : en;

    private void Search()
    {
        this._searchError = null;
        this._results.Clear();
        var q = this._query.Trim();
        if (string.IsNullOrWhiteSpace(q))
        {
            this._searchError = this.L("Enter a serial UUID, character name, or account login.", "Nhập serial UUID, tên nhân vật hoặc tài khoản.");
            return;
        }

        IReadOnlyList<Guid> serials = Guid.TryParse(q, out var exactSerial) && exactSerial != Guid.Empty
            ? [exactSerial]
            : ItemTraceRegistry.SearchSerials(q);

        foreach (var serial in serials)
        {
            this._results.Add(new TraceResult(
                serial,
                ItemTraceRegistry.GetOrigin(serial),
                ItemTraceRegistry.GetTimeline(serial)));
        }

        if (this._results.Count == 0)
        {
            this._searchError = this.L("No matching traced items found.", "Không tìm thấy lịch sử vật phẩm phù hợp.");
        }
    }

    private async Task ScanMissingOriginsAsync()
    {
        if (this._scanning)
        {
            return;
        }

        this._scanning = true;
        try
        {
            var game = await this.GameConfigurationSource.GetOwnerAsync(Guid.Empty, default).ConfigureAwait(true);
            using var ctx = this.PersistenceContextProvider.CreateNewPlayerContext(game);
            var accounts = (await ctx.GetAsync<Account>().ConfigureAwait(true)).ToList();
            var candidates = new List<MissingOriginItemReport>();
            foreach (var account in accounts)
            {
                if (account.Vault is { } vault)
                {
                    foreach (var item in vault.Items)
                    {
                        candidates.Add(new MissingOriginItemReport(
                            item.GetId(),
                            item.Serial,
                            account.LoginName,
                            "Vault",
                            item.Definition?.Name.ValueInNeutralLanguage ?? "Item",
                            item.Level));
                    }
                }

                foreach (var character in account.Characters)
                {
                    if (character.Inventory is { } inv)
                    {
                        foreach (var item in inv.Items)
                        {
                            candidates.Add(new MissingOriginItemReport(
                                item.GetId(),
                                item.Serial,
                                account.LoginName,
                                character.Name,
                                item.Definition?.Name.ValueInNeutralLanguage ?? "Item",
                                item.Level));
                        }
                    }
                }
            }

            this._missingOrigins = ItemTraceRegistry.FindItemsWithoutOrigin(candidates);
            this._hasScanned = true;
        }
        finally
        {
            this._scanning = false;
        }
    }

    private sealed record TraceResult(Guid Serial, ItemOriginRecord? Origin, IReadOnlyList<ItemTraceEvent> Moves);
}
