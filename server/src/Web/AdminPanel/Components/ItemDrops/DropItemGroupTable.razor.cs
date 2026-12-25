// <copyright file="DropItemGroupTable.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.ItemDrops;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Properties;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

/// <summary>
/// The <see cref="DropItemGroup"/>s as lines which explain themselves and open to edit.
/// </summary>
public partial class DropItemGroupTable
{
    private static readonly CultureInfo NeutralCulture = CultureInfo.GetCultureInfo(LocalizedString.NeutralLanguageCode);

    private readonly Dictionary<DropItemGroup, EditContext> _editContexts = [];
    private readonly Dictionary<DropItemGroup, IList<ItemDefinition>> _possibleItems = [];
    private readonly Dictionary<DropItemGroup, IList<GameMapDefinition>> _assignedMaps = [];

    /// <summary>
    /// Gets or sets the drop item groups which should be shown.
    /// </summary>
    [Parameter]
    public IReadOnlyList<DropItemGroup> Groups { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether the groups are <see cref="ItemDropItemGroup"/>s
    /// which are dropped by items, e.g. boxes.
    /// </summary>
    [Parameter]
    public bool IsItemBoxDrop { get; set; }

    /// <summary>
    /// Gets or sets all available maps. If set, the maps to which a group is assigned can be edited.
    /// </summary>
    [Parameter]
    public IEnumerable<GameMapDefinition>? Maps { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the <see cref="DropItemGroup.Monster"/> restriction can be edited.
    /// </summary>
    [Parameter]
    public bool ShowMonsterRestriction { get; set; }

    /// <summary>
    /// Gets or sets the function which provides a text which describes where a group is used.
    /// If it's <see langword="null"/>, it is not shown.
    /// </summary>
    [Parameter]
    public Func<DropItemGroup, string?>? UsageProvider { get; set; }

    /// <summary>
    /// Gets or sets the callback which is called when the remove button of a group has been clicked.
    /// If it has no delegate, no remove button is shown.
    /// </summary>
    [Parameter]
    public EventCallback<DropItemGroup> OnRemove { get; set; }

    /// <summary>
    /// Gets or sets the title of the remove button.
    /// </summary>
    [Parameter]
    public string? RemoveTitle { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a warning is shown for groups which are not assigned to any map.
    /// Such groups don't drop anywhere, see <see cref="Maps"/>.
    /// </summary>
    [Parameter]
    public bool WarnWhenUnassigned { get; set; }

    /// <summary>
    /// Gets or sets the callback which is called when the map assignment of a group changed.
    /// </summary>
    [Parameter]
    public EventCallback OnMapsChanged { get; set; }

    private static double ToPercent(double chance) => Math.Round(chance * 100.0, 8);

    private static double FromPercent(double percent) => Math.Clamp(percent / 100.0, 0.0, 1.0);

    private static double? ToPercent(float? chance) => chance is { } value ? Math.Round(value * 100.0, 8) : null;

    private static float? FromPercent(double? percent) => percent is { } value ? (float)Math.Clamp(value / 100.0, 0.0, 1.0) : null;

    private static void SetDescription(DropItemGroup group, string? text)
    {
        group.Description = group.Description.WithTranslation(NeutralCulture, text);
    }

    private static string TypeName(SpecialItemType type) => type switch
    {
        SpecialItemType.None => EventText.L("Only the items chosen below", "Chỉ các vật phẩm chọn bên dưới"),
        SpecialItemType.Ancient => EventText.L("A random Ancient item", "Một món Ancient ngẫu nhiên"),
        SpecialItemType.Excellent => EventText.L("An Excellent item", "Một món Excellent"),
        SpecialItemType.RandomItem => EventText.L("A random item", "Một món ngẫu nhiên"),
        SpecialItemType.SocketItem => EventText.L("A random socket item", "Một món có lỗ khảm ngẫu nhiên"),
        SpecialItemType.Money => "Zen",
        SpecialItemType.Jewel => EventText.L("A jewel (choose which below)", "Một viên ngọc (chọn bên dưới)"),
        _ => type.ToString(),
    };

    private static string EffectName(ItemDropEffect effect) => effect switch
    {
        ItemDropEffect.Undefined => EventText.L("None", "Không có"),
        ItemDropEffect.Fireworks => EventText.L("Fireworks", "Pháo hoa"),
        ItemDropEffect.ChristmasFireworks => EventText.L("Christmas fireworks", "Pháo hoa Giáng sinh"),
        ItemDropEffect.FanfareSound => EventText.L("Fanfare sound", "Tiếng kèn"),
        ItemDropEffect.Swirl => EventText.L("Swirl", "Vòng xoáy"),
        _ => effect.ToString(),
    };

    private string GetItemsSummary(DropItemGroup group)
    {
        // The amount of a box and Zen from a monster are different: only the box has its own amount.
        if (group.ItemType == SpecialItemType.Money && group is ItemDropItemGroup money)
        {
            return $"{EventText.Amount(money.MoneyAmount)} Zen";
        }

        // The game chooses from all Ancient items, whatever is in the list.
        if (group.ItemType == SpecialItemType.Ancient)
        {
            return EventText.L("a random Ancient item", "một món Ancient ngẫu nhiên");
        }

        if (group.PossibleItems.Count == 0)
        {
            return group.ItemType switch
            {
                _ when this.IsItemBoxDrop => EventText.L("nothing, because no item is chosen", "không có gì, vì chưa chọn vật phẩm"),
                SpecialItemType.Money => "Zen",
                SpecialItemType.RandomItem => EventText.L("a random item which fits the monster's level", "một món ngẫu nhiên hợp cấp quái"),
                SpecialItemType.Excellent => EventText.L("a random Excellent item which fits the monster's level", "một món Excellent ngẫu nhiên hợp cấp quái"),
                SpecialItemType.SocketItem => EventText.L("a random socket item which fits the monster's level", "một món có lỗ khảm ngẫu nhiên hợp cấp quái"),
                _ => EventText.L("nothing, because no item is chosen", "không có gì, vì chưa chọn vật phẩm"),
            };
        }

        const int mostNames = 6;
        var names = group.PossibleItems
            .Select(item => item.GetNameForLevel(group.ItemLevel ?? 0))
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var list = names.Count > mostNames
            ? string.Format(EventText.L("{0} and {1} more", "{0} và {1} món khác"), string.Join(", ", names.Take(mostNames)), names.Count - mostNames)
            : EventText.Or(names);
        return group.ItemType == SpecialItemType.Excellent ? $"Excellent: {list}" : list;
    }

    private string Sentence(DropItemGroup group)
    {
        var chance = ToPercent(group.Chance).ToString("0.######", CultureInfo.CurrentCulture);
        var what = this.GetItemsSummary(group);
        if (this.IsItemBoxDrop && group is ItemDropItemGroup box)
        {
            var levels = box.ItemType == SpecialItemType.Money || box.MaximumLevel == 0
                ? null
                : box.MinimumLevel == box.MaximumLevel ? $" +{box.MinimumLevel}" : $" +{box.MinimumLevel} {EventText.L("to", "đến")} +{box.MaximumLevel}";
            var needed = box.RequiredCharacterLevel > 0
                ? string.Format(EventText.L(" The player needs level {0}.", " Nhân vật cần cấp {0}."), box.RequiredCharacterLevel)
                : null;
            return string.Format(EventText.L("Box +{0}, {1}%: {2}{3}.", "Hộp +{0}, {1}%: {2}{3}."), box.SourceItemLevel, chance, what, levels) + needed;
        }

        // The level only counts for chosen items; random ones get theirs from the monster's level.
        var level = group.PossibleItems.Count > 0 && group.ItemLevel is { } itemLevel and > 0 ? $" +{itemLevel}" : null;
        var from = (group.Monster, group.MinimumMonsterLevel, group.MaximumMonsterLevel) switch
        {
            // A group of a monster itself counts always; the limits only apply to the groups of a map.
            _ when this.Maps is null => null,
            ({ } monster, _, _) => string.Format(EventText.L(" Only from {0}.", " Chỉ từ {0}."), monster.Designation),
            (_, { } minimum, { } maximum) => string.Format(EventText.L(" From monsters of level {0} to {1}.", " Từ quái cấp {0} đến {1}."), minimum, maximum),
            (_, { } minimum, _) => string.Format(EventText.L(" From monsters of level {0} and up.", " Từ quái cấp {0} trở lên."), minimum),
            (_, _, { } maximum) => string.Format(EventText.L(" From monsters up to level {0}.", " Từ quái cấp {0} trở xuống."), maximum),
            _ => null,
        };
        return string.Format(EventText.L("{0}%: {1}{2}.", "{0}%: {1}{2}."), chance, what, level) + from;
    }

    private EditContext GetEditContext(DropItemGroup group)
    {
        if (!this._editContexts.TryGetValue(group, out var editContext))
        {
            editContext = new EditContext(group);
            this._editContexts.Add(group, editContext);
        }

        return editContext;
    }

    private IList<ItemDefinition> GetPossibleItems(DropItemGroup group)
    {
        if (!this._possibleItems.TryGetValue(group, out var list))
        {
            list = new CollectionListAdapter<ItemDefinition>(group.PossibleItems);
            this._possibleItems.Add(group, list);
        }

        return list;
    }

    private IList<GameMapDefinition> GetAssignedMaps(DropItemGroup group)
    {
        if (!this._assignedMaps.TryGetValue(group, out var list))
        {
            list = new DropGroupAssignmentList<GameMapDefinition>(group, this.Maps ?? [], map => map.DropItemGroups);
            this._assignedMaps.Add(group, list);
        }

        return list;
    }

    private async Task AssignToAllMapsAsync(DropItemGroup group)
    {
        var list = this.GetAssignedMaps(group);
        foreach (var map in this.Maps ?? [])
        {
            list.Add(map);
        }

        await this.OnMapsChanged.InvokeAsync().ConfigureAwait(true);
    }

    private async Task RemoveFromAllMapsAsync(DropItemGroup group)
    {
        this.GetAssignedMaps(group).Clear();
        await this.OnMapsChanged.InvokeAsync().ConfigureAwait(true);
    }
}
