// <copyright file="ArenaSettings.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// The page "Arena characters &amp; battles" (owner's wish, 2026-11-20): the arena character of every class (level, stats,
/// gear, class balance) and the main settings of the team battles and the battle royale. It saves the Arena plug-in's
/// configuration like the plug-in editor does; the templates only apply in the Arena program, so this page belongs in
/// the Arena's admin panel.
/// </summary>
public partial class ArenaSettings : ComponentBase
{
    private readonly List<string> _errors = new();
    private readonly List<TemplateRow> _rows = new();
    private ArenaConfiguration? _configuration;
    private IReadOnlyList<ItemDefinition> _itemDefinitions = [];
    private bool _isActive = true;
    private bool _isLoading = true;
    private bool _isSaving;
    private List<string> _royaleTimes = [];
    private List<string> _warTimes = [];
    private GameWords _words = new(null);

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private IDataSource<GameConfiguration> GameConfigurationSource { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<ArenaSettings> Logger { get; set; } = null!;

    private static bool IsVietnamese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";

    private static bool InArena => HnmoSeasonInstance.IsArena;

    /// <summary>The gear of a template as text, one item a line: slot, group, number, level, skill, luck, option, excellent, durability.</summary>
    /// <param name="items">The items.</param>
    /// <returns>The text.</returns>
    internal static string ItemsText(IEnumerable<ArenaTemplateItem> items)
    {
        var text = new StringBuilder();
        foreach (var i in items)
        {
            text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{i.Slot}, {i.Group}, {i.Number}, {i.Level}, {(i.Skill ? 1 : 0)}, {(i.Luck ? 1 : 0)}, {i.OptionLevel}, {i.ExcellentOptions}, {i.Durability}"));
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>Reads gear text back (see <see cref="ItemsText"/>); the last fields may be left out.</summary>
    /// <param name="text">The text.</param>
    /// <param name="items">The items.</param>
    /// <param name="error">The first wrong line, if any.</param>
    /// <returns><c>true</c>, if every line is right.</returns>
    internal static bool TryParseItems(string? text, out List<ArenaTemplateItem> items, out string? error)
    {
        items = [];
        error = null;
        var lineNumber = 0;
        foreach (var line in (text ?? string.Empty).Split('\n'))
        {
            lineNumber++;
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            var parts = trimmed.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            var numbers = new int[9];
            if (parts.Length < 3 || parts.Length > 9 || parts.Select((p, i) => int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out numbers[i])).Any(ok => !ok))
            {
                error = string.Format(CultureInfo.CurrentCulture, Properties.Resources.ArenaGearLine, lineNumber, trimmed);
                return false;
            }

            if (numbers[0] is < 0 or > 255 || numbers[1] is < 0 or > 15 || numbers[2] is < 0 or > 511 || numbers[3] is < 0 or > 15
                || numbers[6] is < 0 or > 7 || numbers[7] is < 0 or > 63 || numbers[8] is < 0 or > 255)
            {
                error = string.Format(CultureInfo.CurrentCulture, Properties.Resources.ArenaGearLineOutOfRange, lineNumber, trimmed);
                return false;
            }

            items.Add(new ArenaTemplateItem
            {
                Slot = (byte)numbers[0],
                Group = (byte)numbers[1],
                Number = (short)numbers[2],
                Level = (byte)numbers[3],
                Skill = numbers[4] != 0,
                Luck = numbers[5] != 0,
                OptionLevel = (byte)numbers[6],
                ExcellentOptions = (byte)numbers[7],
                Durability = (byte)numbers[8],
            });
        }

        return true;
    }

    /// <summary>Checks the edits and puts them into the configuration.</summary>
    /// <param name="configuration">The configuration (already holding the battle settings).</param>
    /// <param name="rows">The template rows with their gear text.</param>
    /// <returns>The errors (EN/VI by the current culture); none when it's valid.</returns>
    internal static List<string> Apply(ArenaConfiguration configuration, IReadOnlyList<(ArenaClassTemplate Template, string ItemsText)> rows)
    {
        var errors = new List<string>();
        foreach (var (template, itemsText) in rows)
        {
            if (template.Level is < 1 or > 1000 || new[] { template.Strength, template.Agility, template.Vitality, template.Energy, template.Leadership }.Any(v => v is < 0 or > 32767))
            {
                errors.Add(L($"{template.Name}: level 1-1000 and stats 0-32767.", $"{template.Name}: cấp 1-1000 và chỉ số 0-32767."));
            }

            if (template.DamagePercent is < 10 or > 500 || template.DefensePercent is < 10 or > 500)
            {
                errors.Add(L($"{template.Name}: damage and toughness 10-500 %.", $"{template.Name}: sát thương và độ chịu đòn 10-500 %."));
            }

            if (!TryParseItems(itemsText, out var items, out var error))
            {
                errors.Add(L($"{template.Name}: a gear line is wrong ({error}).", $"{template.Name}: một dòng trang bị bị sai ({error})."));
            }
            else
            {
                template.Items = items;
            }
        }

        if (!WorldBossSchedule.TryParseTimes(configuration.RoyaleTimes, out _))
        {
            errors.Add(L("Battle royale times: write them as HH:mm, separated by commas (Sydney time).", "Giờ đấu sinh tồn: ghi dạng HH:mm, cách nhau bằng dấu phẩy (giờ Sydney)."));
        }

        if (!ArenaGuildWarEngine.TryParseDays(configuration.GuildWarDays, out _) || !WorldBossSchedule.TryParseTimes(configuration.GuildWarTimes, out _))
        {
            errors.Add(L("Guild war: days like \"Sat, Sun\" and times like \"21:00\".", "Bang chiến: ngày như \"Sat, Sun\" và giờ như \"21:00\"."));
        }

        if (configuration.GuildWarMinMembers > configuration.GuildWarMaxMembers)
        {
            errors.Add(L("Guild war: the fewest members can't be more than the most.", "Bang chiến: số người tối thiểu không được lớn hơn tối đa."));
        }

        if (configuration.TeamMinSize > configuration.TeamSize || configuration.RoyaleMinPlayers > configuration.RoyaleMaxPlayers)
        {
            errors.Add(L("The fewest players can't be more than the most.", "Số người tối thiểu không được lớn hơn tối đa."));
        }

        if (errors.Count == 0)
        {
            configuration.Templates = rows.Select(r => r.Template).ToList();
        }

        return errors;
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await this.LoadAsync().ConfigureAwait(true);
    }

    private static string L(string en, string vi) => IsVietnamese ? vi : en;

    private async Task LoadAsync()
    {
        this._isLoading = true;
        this._errors.Clear();
        try
        {
            var (exists, isActive, saved) = await PlugInSettings.ReadStoredAsync<ArenaConfiguration>(this.PersistenceContextProvider, typeof(ArenaPlugIn), default).ConfigureAwait(true);
            if (!exists)
            {
                this._configuration = null;
                return;
            }

            this._isActive = isActive;
            var gameConfig = await this.GameConfigurationSource.GetOwnerAsync(Guid.Empty, default).ConfigureAwait(true);
            this._itemDefinitions = gameConfig?.Items.Where(i => i.IsActive).OrderBy(i => i.Group).ThenBy(i => i.Number).ToList() ?? [];

            // A copy, so that an unsaved edit doesn't change a cached configuration.
            var configuration = JsonSerializer.Deserialize<ArenaConfiguration>(JsonSerializer.Serialize(saved ?? new ArenaConfiguration())) ?? new ArenaConfiguration();
            if (configuration.Templates.Count == 0)
            {
                configuration.Templates = ArenaConfiguration.DefaultTemplates();
            }

            this._configuration = configuration;
            this._words = new GameWords(gameConfig);
            this._royaleTimes = SplitTimes(configuration.RoyaleTimes);
            this._warTimes = SplitTimes(configuration.GuildWarTimes);
            this._rows.Clear();
            this._rows.AddRange(configuration.Templates.OrderBy(t => t.ClassFamily).Select(t => new TemplateRow(t, ItemsText(t.Items))));
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading the Arena configuration.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private void ResetTemplate(TemplateRow row)
    {
        if (ArenaConfiguration.DefaultTemplates().FirstOrDefault(t => t.ClassFamily == row.Template.ClassFamily) is { } template)
        {
            row.Template = template;
            row.ItemsText = ItemsText(template.Items);
        }
    }

    private static List<string> SplitTimes(string? text) =>
        (text ?? string.Empty).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static string SlotName(int slot) => slot switch
    {
        0 => L("Right hand", "Tay phải"),
        1 => L("Left hand", "Tay trái"),
        2 => L("Helm", "Mũ"),
        3 => L("Armor", "Áo"),
        4 => L("Pants", "Quần"),
        5 => L("Gloves", "Găng"),
        6 => L("Boots", "Giày"),
        7 => L("Wings", "Cánh"),
        8 => L("Pet", "Thú cưng"),
        9 => L("Pendant", "Dây chuyền"),
        10 => L("First ring", "Nhẫn thứ nhất"),
        11 => L("Second ring", "Nhẫn thứ hai"),
        _ => string.Format(L("In the bag, place {0}", "Trong túi, ô {0}"), slot - 11),
    };

    private static string OptionName(int level) => level == 0 ? L("None", "Không có") : string.Format(L("+{1} (step {0})", "+{1} (bậc {0})"), level, level * 4);

    private static string ClassDetail(ArenaClassTemplate t) => string.Format(
        L("{0} pieces of gear · deals {1}% damage · {2}% toughness", "{0} món trang bị · gây {1}% sát thương · chịu đòn {2}%"),
        t.Items.Count,
        t.DamagePercent,
        t.DefensePercent);

    private static string DuelSummary(ArenaConfiguration c)
    {
        var text = string.Format(L("The winner gets {0} arena points, the loser {1}.", "Người thắng nhận {0} điểm đấu trường, người thua {1}."), c.PointsPerWin, c.PointsPerLoss);
        return text + " " + (c.DailyPointsCap > 0
            ? string.Format(L("An account earns at most {0} a day.", "Mỗi tài khoản nhận tối đa {0} điểm mỗi ngày."), c.DailyPointsCap)
            : L("There is no limit for a day.", "Không giới hạn mỗi ngày."));
    }

    private static string TeamSummary(ArenaConfiguration c) => string.Format(
        L("Two teams of {0} to {1} players fight. {2} kills win at once; after {3} minutes the team with more kills wins.", "Hai đội từ {0} đến {1} người đấu với nhau. Đạt {2} mạng là thắng ngay; sau {3} phút, đội nhiều mạng hơn thắng."),
        c.TeamMinSize,
        c.TeamSize,
        c.TeamKillsToWin,
        c.TeamMinutes);

    private string RoyaleSummary(ArenaConfiguration c) => this._royaleTimes.Count == 0
        ? L("No time is set, so it never starts.", "Chưa đặt giờ nên sẽ không bao giờ bắt đầu.")
        : string.Format(
            L("Every day {0} (Sydney time) {1} to {2} players fight until one is left. The winner gets {3} arena points.", "Mỗi ngày {0} (giờ Sydney), {1} đến {2} người đấu cho tới khi còn một người. Người thắng nhận {3} điểm đấu trường."),
            EventText.Times(this._royaleTimes),
            c.RoyaleMinPlayers,
            c.RoyaleMaxPlayers,
            c.RoyalePointsWinner);

    private string WarSummary(ArenaConfiguration c) => this._warTimes.Count == 0 || !ArenaGuildWarEngine.TryParseDays(c.GuildWarDays, out var days) || days.Count == 0
        ? L("No day or time is set, so it never starts.", "Chưa đặt ngày hoặc giờ nên sẽ không bao giờ bắt đầu.")
        : string.Format(
            L("{0} {1} (Sydney time) guilds fight with {2} to {3} members for {4} minutes.", "{0} {1} (giờ Sydney), các bang đấu với {2} đến {3} thành viên trong {4} phút."),
            EventText.Days(days.Contains),
            EventText.Times(this._warTimes),
            c.GuildWarMinMembers,
            c.GuildWarMaxMembers,
            c.GuildWarMinutes);

    private string GearDetail(ArenaTemplateItem item)
    {
        var parts = new List<string>();
        if (item.Skill)
        {
            parts.Add(L("skill", "kỹ năng"));
        }

        if (item.Luck)
        {
            parts.Add(L("luck", "may mắn"));
        }

        if (item.OptionLevel > 0)
        {
            parts.Add(string.Format(L("option +{0}", "cộng thêm +{0}"), item.OptionLevel * 4));
        }

        var definitions = this._itemDefinitions.Where(d => d.Group == item.Group && d.Number == item.Number);
        parts.AddRange(ExcellentField.Of(definitions, item.ExcellentOptions).Where(option => (item.ExcellentOptions & option.Bit) != 0).Select(option => option.Name));
        return parts.Count == 0 ? L("No options", "Không có dòng nào") : string.Join(" · ", parts);
    }

    // The text of the gear is what is checked and saved, so it follows every change.
    private void Gear(TemplateRow row, Action change)
    {
        change();
        this.SyncGearText(row);
    }

    private void AddGearItem(TemplateRow row, GameObjectChoice choice)
    {
        if (this._itemDefinitions.FirstOrDefault(d => d.Group == choice.Group && d.Number == choice.Number) is not { } def)
        {
            return;
        }

        var candidateSlots = def.ItemSlot?.ItemSlots.ToList() ?? [];
        var usedSlots = row.Template.Items.Select(i => (int)i.Slot).ToHashSet();
        var slot = candidateSlots.Cast<int?>().FirstOrDefault(s => !usedSlots.Contains(s!.Value))
            ?? (candidateSlots.Count > 0 ? candidateSlots[0] : 0);

        row.Template.Items.Add(new ArenaTemplateItem
        {
            Slot = (byte)slot,
            Group = def.Group,
            Number = def.Number,
            Level = 11,
            Skill = true,
            Luck = true,
            OptionLevel = 4,
            ExcellentOptions = 0,
            Durability = (byte)Math.Clamp((int)def.Durability, 1, 255),
        });
        row.ItemsText = ItemsText(row.Template.Items);
    }

    private void RemoveGearItem(TemplateRow row, int index)
    {
        if (index >= 0 && index < row.Template.Items.Count)
        {
            row.Template.Items.RemoveAt(index);
            row.ItemsText = ItemsText(row.Template.Items);
        }
    }

    private void SyncGearText(TemplateRow row)
    {
        row.ItemsText = ItemsText(row.Template.Items);
    }

    private async Task SaveAsync()
    {
        if (this._configuration is not { } configuration)
        {
            return;
        }

        this._errors.Clear();
        this._errors.AddRange(Apply(configuration, this._rows.Select(r => (r.Template, r.ItemsText)).ToList()));
        if (this._errors.Count > 0)
        {
            return;
        }

        this._isSaving = true;
        try
        {
            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(configuration, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(ArenaPlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, configuration, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, configuration, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<ArenaConfiguration>(this.PersistenceContextProvider, typeof(ArenaPlugIn), default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            var unknownItems = this._itemDefinitions.Count == 0
                ? 0
                : configuration.Templates.SelectMany(t => t.Items)
                    .Count(i => !this._itemDefinitions.Any(d => d.Group == i.Group && d.Number == i.Number));
            if (unknownItems > 0)
            {
                this.ToastService.ShowWarning(L(
                    $"Warning: {unknownItems} gear item(s) are unknown or disabled in the item definitions.",
                    $"Cảnh báo: có {unknownItems} trang bị không tồn tại hoặc đang tắt trong danh sách vật phẩm."));
            }

            this.Logger.LogInformation("Saved the Arena configuration: {Templates} class templates.", configuration.Templates.Count);
            this.ToastService.ShowSuccess(InArena
                ? L("Saved. New arena entries, queues, and matches use the updated settings.", "Đã lưu. Lần vào, hàng chờ và trận đấu Đấu trường mới sẽ dùng cài đặt mới.")
                : L("Saved to this server's configuration. Open the Arena admin panel to update the Arena server.", "Đã lưu vào cấu hình máy chủ này. Mở trang quản trị Đấu trường để cập nhật máy chủ Đấu trường."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving the Arena configuration.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private sealed class TemplateRow(ArenaClassTemplate template, string itemsText)
    {
        public ArenaClassTemplate Template { get; set; } = template;

        public string ItemsText { get; set; } = itemsText;
    }
}
