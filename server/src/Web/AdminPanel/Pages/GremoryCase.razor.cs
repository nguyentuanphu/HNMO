// <copyright file="GremoryCase.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json.Nodes;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Components;

/// <summary>The Gremory Case of a player (Season 9): what waits, and a reviewed K3 gift into it.</summary>
public partial class GremoryCase
{
    private string _login = string.Empty;
    private IReadOnlyList<RewardRow>? _rewards;
    private string _character = string.Empty;
    private int _group = 14;
    private int _number = 13;
    private int _level;
    private int _optionLevel;
    private int _excellent;
    private int _days = 7;
    private bool _luck;
    private bool _skill;
    private bool _bound = true;
    private string _reason = string.Empty;
    private Guid _rewardId = Guid.NewGuid();
    private string? _confirmationToken;
    private string _reviewText = string.Empty;
    private bool _busy;
    private string? _statusMessage;
    private bool _statusError;

    [Inject]
    private GremoryCaseAdminOperations Operations { get; set; } = null!;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        this._bound = AdminGiftAuthorityService.LoadHostSettings().GiftBoundByDefault;
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string FormatTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), HNMO.Interfaces.HostSettings.CurrentTimeZone()).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private async Task LoadAsync()
    {
        await this.RunAsync(async () =>
        {
            var result = await this.Operations.ListAsync(this._login, default).ConfigureAwait(true);
            this._rewards = (result["rewards"] as JsonArray ?? [])
                .OfType<JsonObject>()
                .Select(RewardRow.From)
                .ToList();
            this._statusMessage = null;
        }).ConfigureAwait(true);
    }

    private GremoryCaseGiftDraft Draft() => new(
        this._rewardId,
        this._login,
        string.IsNullOrWhiteSpace(this._character) ? null : this._character,
        (byte)Math.Clamp(this._group, 0, 255),
        (short)Math.Clamp(this._number, 0, short.MaxValue),
        (byte)Math.Clamp(this._level, 0, 255),
        this._skill,
        this._luck,
        (byte)Math.Clamp(this._optionLevel, 0, 255),
        (byte)Math.Clamp(this._excellent, 0, 255),
        this._days,
        this._bound);

    private async Task PreviewAsync()
    {
        await this.RunAsync(async () =>
        {
            var preview = await this.Operations.GiveAsync(this.Draft(), this._reason, false, null, default).ConfigureAwait(true);
            this._confirmationToken = preview["confirmationToken"]?.GetValue<string>();
            var change = preview["change"] as JsonObject ?? preview;
            this._reviewText = $"{change["item"]} → {this._login}{(string.IsNullOrWhiteSpace(this._character) ? string.Empty : " / " + this._character)} ({change["storage"]}){(change["bound"]?.GetValue<bool>() == true ? " · " + L("bound", "khóa") : string.Empty)}";
            this._statusMessage = null;
        }).ConfigureAwait(true);
    }

    private async Task GiveAsync()
    {
        await this.RunAsync(async () =>
        {
            await this.Operations.GiveAsync(this.Draft(), this._reason, true, this._confirmationToken, default).ConfigureAwait(true);
            this._confirmationToken = null;
            this._rewardId = Guid.NewGuid();
            this._statusMessage = L("The item is in the player's Gremory Case.", "Vật phẩm đã vào Kho Thưởng Gremory của người chơi.");
            this._statusError = false;
            var list = await this.Operations.ListAsync(this._login, default).ConfigureAwait(true);
            this._rewards = (list["rewards"] as JsonArray ?? []).OfType<JsonObject>().Select(RewardRow.From).ToList();
        }).ConfigureAwait(true);
    }

    private void CancelReview()
    {
        this._confirmationToken = null;
        this._reviewText = string.Empty;
    }

    private async Task RunAsync(Func<Task> action)
    {
        this._busy = true;
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this._statusError = true;
            this._statusMessage = ex.Message;
        }
        finally
        {
            this._busy = false;
        }
    }

    private sealed record RewardRow(string? Character, string Item, int Level, string Source, DateTime ReceivedAtUtc, DateTime? ExpiresAtUtc, bool Gift, bool Bound, string? GrantedBy, bool Expired)
    {
        public static RewardRow From(JsonObject o) => new(
            o["character"]?.GetValue<string>(),
            o["item"]?.GetValue<string>() ?? string.Empty,
            o["level"]?.GetValue<int>() ?? 0,
            o["source"]?.GetValue<string>() ?? string.Empty,
            o["receivedAtUtc"]?.GetValue<DateTime>() ?? default,
            o["expiresAtUtc"]?.GetValue<DateTime?>(),
            o["gift"]?.GetValue<bool>() ?? false,
            o["bound"]?.GetValue<bool>() ?? false,
            o["grantedBy"]?.GetValue<string>(),
            o["expired"]?.GetValue<bool>() ?? false);
    }
}
