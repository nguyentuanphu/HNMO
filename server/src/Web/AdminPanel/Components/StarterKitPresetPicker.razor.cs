// <copyright file="StarterKitPresetPicker.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Onboarding;
using Microsoft.AspNetCore.Components;

/// <summary>Shows what a ready-made starter kit changes, and takes it over into the unsaved form of the page.</summary>
public partial class StarterKitPresetPicker
{
    private StarterKitPresetPlan? _plan;
    private (List<StarterKitItem> Items, int Zen, bool ZenEnabled, bool ItemsEnabled)? _before;
    private bool _taken;

    /// <summary>Gets or sets the kit which is edited.</summary>
    [Parameter]
    [EditorRequired]
    public StarterKitConfiguration Kit { get; set; } = null!;

    /// <summary>Gets or sets the items of the kit as edited.</summary>
    [Parameter]
    [EditorRequired]
    public IList<StarterKitItem> Items { get; set; } = null!;

    /// <summary>Gets or sets the game configuration; without it there are no presets.</summary>
    [Parameter]
    public GameConfiguration? GameConfiguration { get; set; }

    /// <summary>Gets or sets the function which names an item with its level and count.</summary>
    [Parameter]
    [EditorRequired]
    public Func<StarterKitItem, string> ItemText { get; set; } = null!;

    /// <summary>Gets or sets the function which names a class by its number.</summary>
    [Parameter]
    [EditorRequired]
    public Func<int, string> ClassText { get; set; } = null!;

    /// <summary>Gets or sets the callback after the form was changed.</summary>
    [Parameter]
    public EventCallback Changed { get; set; }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string NameOf(StarterKitPreset preset) => preset switch
    {
        StarterKitPreset.Easy => L("Easy", "Dễ"),
        StarterKitPreset.Medium => L("Medium", "Vừa"),
        _ => L("Hard", "Khó"),
    };

    private static string AboutOf(StarterKitPreset preset) => preset switch
    {
        StarterKitPreset.Easy => L("More Zen, better potions, a weapon and a set of armor", "Nhiều Zen hơn, thuốc tốt hơn, có vũ khí và một bộ giáp"),
        StarterKitPreset.Medium => L("What HNMO comes with", "Như mặc định của HNMO"),
        _ => L("Little Zen, few potions and a weapon +0", "Ít Zen, ít thuốc và một vũ khí +0"),
    };

    private void Show(StarterKitPreset preset)
    {
        this._taken = false;
        this._plan = this.GameConfiguration is { } configuration ? StarterKitPresets.Plan(configuration, this.Items, preset) : null;
    }

    private IEnumerable<string> Lines(StarterKitPresetPlan plan)
    {
        var culture = CultureInfo.CurrentUICulture;
        yield return string.Format(culture, "Zen: {0:N0} → {1:N0}", this.Kit.ZenEnabled ? this.Kit.Zen : 0, plan.Zen);
        foreach (var item in plan.Added.GroupBy(i => i.ClassNumber))
        {
            var points = plan.ArmorPoints.GetValueOrDefault(item.Key);
            yield return L("New", "Thêm") + $" ({this.ClassText(item.Key)}): {string.Join(", ", item.Select(this.ItemText))}"
                + (points > 0 ? string.Format(culture, L(". The armor can be worn after spending {0} stat points.", ". Mặc được bộ giáp sau khi cộng {0} điểm chỉ số."), points) : null);
        }

        foreach (var item in plan.Removed.GroupBy(i => i.ClassNumber))
        {
            yield return L("Removed", "Bỏ") + $" ({this.ClassText(item.Key)}): {string.Join(", ", item.Select(this.ItemText))}";
        }

        foreach (var (item, before) in plan.Levels)
        {
            yield return L("Level", "Cấp") + $" ({this.ClassText(item.ClassNumber)}): {this.ItemText(item)}, " + L("was", "trước là") + $" +{before}";
        }

        if (plan.WithoutWeapon.Count > 0)
        {
            yield return L("No weapon a new character can use", "Không có vũ khí nào nhân vật mới dùng được") + $": {string.Join(", ", plan.WithoutWeapon.Select(this.ClassText))}";
        }

        if (this.Kit is { PerAccount: false, MoneyPerAccount: false } && plan.Zen > this.Kit.Zen)
        {
            yield return L("Careful: every new character gets the Zen, so a player can collect it again and again with new characters. See \"Who gets it\".", "Chú ý: mọi nhân vật mới đều nhận Zen, nên người chơi có thể tạo nhân vật mới để nhận mãi. Xem mục \"Ai được nhận\".");
        }
    }

    private async Task ApplyAsync()
    {
        if (this._plan is not { } plan)
        {
            return;
        }

        this._before ??= (this.Items.ToList(), this.Kit.Zen, this.Kit.ZenEnabled, this.Kit.ItemsEnabled);
        this.Put(plan.Items, plan.Zen, true, true);
        this._plan = null;
        this._taken = true;
        await this.Changed.InvokeAsync().ConfigureAwait(true);
    }

    private async Task UndoAsync()
    {
        if (this._before is not { } before)
        {
            return;
        }

        this.Put(before.Items, before.Zen, before.ZenEnabled, before.ItemsEnabled);
        this._before = null;
        this._plan = null;
        this._taken = false;
        await this.Changed.InvokeAsync().ConfigureAwait(true);
    }

    private void Put(IEnumerable<StarterKitItem> items, int zen, bool zenEnabled, bool itemsEnabled)
    {
        this.Items.Clear();
        foreach (var item in items)
        {
            this.Items.Add(item);
        }

        this.Kit.Zen = zen;
        this.Kit.ZenEnabled = zenEnabled;
        this.Kit.ItemsEnabled = itemsEnabled;
    }
}
