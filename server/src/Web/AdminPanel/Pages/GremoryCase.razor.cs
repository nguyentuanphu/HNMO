// <copyright file="GremoryCase.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.GamePictures;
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
    private int _eventRewardDays = 7;

    // The gift (and reason) of the last give whose outcome was unknown: only that same gift may reuse its reward id.
    private (GremoryCaseGiftDraft Draft, string Reason)? _uncertain;

    private GameConfiguration? _gameConfiguration;

    [Inject]
    private IDataSource<GameConfiguration> ConfigurationSource { get; set; } = null!;

    [Inject]
    private GremoryCaseAdminOperations Operations { get; set; } = null!;

    private ItemDefinition? Item => this._gameConfiguration?.Items.FirstOrDefault(item => item.Group == this._group && item.Number == this._number);

    private string GiftSentence
    {
        get
        {
            var name = new GameWords(this._gameConfiguration).Name(GamePictureKind.Item, this._group, this._number) + (this._level > 0 ? $" +{this._level}" : string.Empty);
            var player = string.IsNullOrWhiteSpace(this._login) ? L("The account you write above", "Tài khoản bạn ghi ở trên") : this._login;
            var who = string.IsNullOrWhiteSpace(this._character) ? player : $"{this._character} ({player})";
            return string.Format(L("{0} gets {1} and has {2} days to take it. You check it once more before it is given.", "{0} nhận {1} và có {2} ngày để lấy. Bạn được kiểm tra lại trước khi tặng."), who, name, this._days);
        }
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this._bound = AdminGiftAuthorityService.LoadHostSettings().GiftBoundByDefault;
        await this.RunAsync(async () =>
        {
            var settings = await this.Operations.GetSettingsAsync(default).ConfigureAwait(true);
            this._eventRewardDays = settings["eventRewardDays"]?.GetValue<int>() ?? 7;
            this._gameConfiguration = await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    /// <summary>
    /// The reward id of the next give: a gift whose last give had an unknown outcome keeps its id only while nothing
    /// changed (so a retry settles it once); any change gets a new id, never the old one with another payload.
    /// </summary>
    /// <param name="current">The current id.</param>
    /// <param name="draft">The gift as it is now.</param>
    /// <param name="reason">The reason as it is now.</param>
    /// <param name="uncertain">The gift of the last give with an unknown outcome.</param>
    /// <returns>The id to use.</returns>
    internal static Guid RewardIdFor(Guid current, GremoryCaseGiftDraft draft, string reason, (GremoryCaseGiftDraft Draft, string Reason)? uncertain)
        => uncertain is { } last && (last.Draft != draft with { RewardId = last.Draft.RewardId } || last.Reason != reason) ? Guid.NewGuid() : current;

    private static bool CanHave(ItemDefinition? item, ItemOptionType type) =>
        item?.PossibleItemOptions.Any(options => options.PossibleOptions.Any(option => option.OptionType == type)) is true;

    // What the new item can't have is taken off, so that nothing hidden is given.
    private void ChooseItem(GameObjectChoice choice)
    {
        (this._group, this._number) = (choice.Group, choice.Number);
        var item = this.Item;
        this._skill &= item?.Skill is not null;
        this._luck &= CanHave(item, ItemOptionTypes.Luck);
        this._optionLevel = CanHave(item, ItemOptionTypes.Option) ? this._optionLevel : 0;
        this._excellent = CanHave(item, ItemOptionTypes.Excellent) ? this._excellent : 0;
    }

    private async Task SaveSettingsAsync()
    {
        await this.RunAsync(async () =>
        {
            var saved = await this.Operations.SaveEventRewardDaysAsync(this._eventRewardDays, default).ConfigureAwait(true);
            this._eventRewardDays = saved["eventRewardDays"]?.GetValue<int>() ?? this._eventRewardDays;
            this._statusError = false;
            this._statusMessage = L("Saved.", "Đã lưu.");
        }).ConfigureAwait(true);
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
        var newId = RewardIdFor(this._rewardId, this.Draft(), this._reason, this._uncertain);
        if (newId != this._rewardId)
        {
            this._rewardId = newId;
            this._uncertain = null;
        }

        await this.RunAsync(async () =>
        {
            var preview = await this.Operations.GiveAsync(this.Draft(), this._reason, false, null, default).ConfigureAwait(true);
            this._confirmationToken = preview["confirmationToken"]?.GetValue<string>();
            var change = preview["change"] as JsonObject ?? preview;
            var removes = (change["removesOldest"] as JsonArray ?? []).OfType<JsonObject>().Select(o => o["item"]?.GetValue<string>()).ToList();
            this._reviewText = $"{change["item"]} → {this._login}{(string.IsNullOrWhiteSpace(this._character) ? string.Empty : " / " + this._character)} ({change["storage"]}){(change["bound"]?.GetValue<bool>() == true ? " · " + L("bound", "khóa") : string.Empty)}"
                + (removes.Count == 0 ? string.Empty : " · " + L("the case is full; this removes the oldest: ", "kho đã đầy; sẽ xóa phần thưởng cũ nhất: ") + string.Join(", ", removes));
            this._statusMessage = null;
        }).ConfigureAwait(true);
    }

    private async Task GiveAsync()
    {
        var sent = (Draft: this.Draft(), Reason: this._reason);
        await this.RunAsync(async () =>
        {
            try
            {
                await this.Operations.GiveAsync(sent.Draft, sent.Reason, true, this._confirmationToken, default).ConfigureAwait(true);
            }
            catch (AdminOperationException ex) when (ex.Kind == AdminOperationErrorKind.Uncertain)
            {
                this._uncertain = sent;
                this._confirmationToken = null;
                throw;
            }

            this._confirmationToken = null;
            this._uncertain = null;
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
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // E.g. the database is unreachable: say so instead of breaking the page.
            this._statusError = true;
            this._statusMessage = L("The database couldn't be reached. Try again later.", "Không kết nối được cơ sở dữ liệu. Hãy thử lại sau.") + $" ({ex.GetType().Name})";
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
