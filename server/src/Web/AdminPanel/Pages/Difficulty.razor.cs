// <copyright file="Difficulty.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Difficulty;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.AdminPanel.Components.EasyForm;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>Sets the whole server to easy, medium or hard (<c>/difficulty</c>): shows first what changes, and can go back.</summary>
public partial class Difficulty : ComponentBase
{
    private DifficultyConfiguration? _current;
    private GameConfiguration? _game;
    private IReadOnlyList<GameServerDefinition> _servers = [];
    private DifficultyPreset? _chosen;
    private DifficultyPreview? _preview;
    private bool _isArena;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isBusy;
    private bool _isError;
    private string? _message;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider Persistence { get; set; } = null!;

    [Inject]
    private IDataSource<GameConfiguration> GameSource { get; set; } = null!;

    [Inject]
    private PluginWriteOperations Operations { get; set; } = null!;

    [Inject]
    private ILogger<Difficulty> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await this.TryAsync(this.LoadAsync).ConfigureAwait(true);
        this._isLoading = false;
    }

    private static string L(string en, string vi) => EventText.L(en, vi);

    private static string Number(double value) => value.ToString("#,0.##", CultureInfo.CurrentUICulture);

    private static string Percent(int value) => value.ToString("#,0", CultureInfo.CurrentUICulture) + "\u00a0%";

    private static string Percents(IEnumerable<int> values) => string.Join(" / ", values) + "\u00a0%";

    private static string NameOf(string id) => id switch
    {
        "easy" => L("Easy / fun", "Dễ / Vui"),
        "medium" => L("Medium / balanced", "Vừa / Cân bằng"),
        "hard" => L("Hard / classic grind", "Khó / Cày cổ điển"),
        _ => L("your own settings", "cài đặt riêng của bạn"),
    };

    private static string DescriptionOf(string id) => id switch
    {
        "easy" => L("Fast levels, many jewels, cheap resets.", "Lên cấp nhanh, nhiều ngọc, reset rẻ."),
        "medium" => L("Quicker than the original game, but items still have to be earned.", "Nhanh hơn game gốc, nhưng đồ vẫn phải cày mới có."),
        _ => L("Your own rates without a bonus, risky upgrades, expensive resets.", "Đúng tỉ lệ của bạn, không cộng thêm; ép đồ rủi ro, reset đắt."),
    };

    private static string RateCaption(string key) => key switch
    {
        "experience" => L("Experience", "Kinh nghiệm"),
        "items" => L("Item drops", "Rớt đồ"),
        "jewels" => L("Jewels", "Ngọc"),
        "zen" => L("Zen of monsters", "Zen của quái"),
        "eventZen" => L("Zen of events", "Zen của sự kiện"),
        "bossZen" => L("Zen of world bosses", "Zen của boss thế giới"),
        _ when key.StartsWith("upgrade+", StringComparison.Ordinal) => string.Format(L("Chaos Machine +{0}", "Máy Chaos +{0}"), key["upgrade+".Length..]),
        _ => key,
    };

    private (double Min, double Max)? FinalExperienceRange(int percent)
    {
        if (this._game is not { } game)
        {
            return null;
        }

        var factor = percent / 100.0;
        if (this._servers.Count == 0)
        {
            var single = game.ExperienceRate * factor;
            return (single, single);
        }

        var min = double.MaxValue;
        var max = double.MinValue;
        foreach (var server in this._servers)
        {
            var rate = game.ExperienceRate * server.ExperienceRate * factor;
            min = Math.Min(min, rate);
            max = Math.Max(max, rate);
        }

        return (min, max);
    }

    private string FormatFinalExpRange(int percent)
    {
        if (this.FinalExperienceRange(percent) is not var (min, max))
        {
            return string.Empty;
        }

        return Math.Abs(max - min) < 0.01
            ? $"×{Number(min)}"
            : $"×{Number(min)} – ×{Number(max)}";
    }

    private double? PreviewMaxFinalExperienceRate(DifficultyPreview preview) =>
        this.FinalExperienceRange(preview.IsActiveAfter ? preview.After.ExperiencePercent : 100)?.Max;

    private IEnumerable<(string Caption, string Before, string After)> Lines(DifficultyPreview preview)
    {
        // Switched off is the same as 100 % everywhere.
        var standard = new DifficultyConfiguration();
        var (before, after) = (preview.IsActiveBefore ? preview.Before : standard, preview.IsActiveAfter ? preview.After : standard);
        var lines = new List<(string Caption, int Before, int After)>
        {
            (L("Experience", "Kinh nghiệm"), before.ExperiencePercent, after.ExperiencePercent),
            (L("Item drops", "Rớt đồ"), before.ItemDropPercent, after.ItemDropPercent),
            (L("Jewels, on top of the item drops", "Ngọc, nhân thêm vào rớt đồ"), before.JewelDropPercent, after.JewelDropPercent),
            (L("Zen of monsters", "Zen của quái"), before.ZenDropPercent, after.ZenDropPercent),
            (L("Zen of events", "Zen của sự kiện"), before.EventZenPercent, after.EventZenPercent),
            (L("Zen of world bosses", "Zen của boss thế giới"), before.BossZenPercent, after.BossZenPercent),
        };
        for (var i = 0; i < DifficultyPlugIn.UpgradeLevels; i++)
        {
            lines.Add((
                string.Format(L("Chaos Machine +{0}", "Máy Chaos +{0}"), DifficultyPlugIn.FirstUpgradeLevel + i),
                before.UpgradePercents.ElementAtOrDefault(i) is > 0 and var old ? old : 100,
                after.UpgradePercents.ElementAtOrDefault(i) is > 0 and var next ? next : 100));
        }

        foreach (var (caption, old, next) in lines.Where(line => line.Before != line.After))
        {
            if (caption == L("Experience", "Kinh nghiệm") && this._game is not null)
            {
                yield return (
                    L("Final EXP rate (base × server × difficulty)", "Tỉ lệ EXP cuối cùng (gốc × server × độ khó)"),
                    this.FormatFinalExpRange(old),
                    this.FormatFinalExpRange(next));
            }

            yield return (caption, Percent(old), Percent(next));
        }

        if (preview.Before.Preset != preview.After.Preset)
        {
            yield return (L("Difficulty", "Độ khó"), NameOf(preview.Before.Preset), NameOf(preview.After.Preset));
        }

        foreach (var tier in preview.ResetTiers)
        {
            var caption = tier.ToResets < 0
                ? string.Format(L("Reset from {0} resets on", "Reset từ mốc {0} lần"), tier.FromResets)
                : string.Format(L("Reset with {0} to {1} resets", "Reset từ {0} đến {1} lần"), tier.FromResets, tier.ToResets);
            var format = L("level {0}, {1} Zen", "cấp {0}, {1} Zen");
            yield return (caption, string.Format(format, tier.OldLevel, Number(tier.OldZen)), string.Format(format, tier.NewLevel, Number(tier.NewZen)));
        }
    }

    private string NameOfCurrent() => this._isActive ? NameOf(this._current?.Preset ?? string.Empty) : L("switched off, nothing is changed", "đang tắt, không thay đổi gì");

    private async Task LoadAsync()
    {
        this._isArena = HNMO.GameLogic.PlugIns.Arena.ArenaRules.Active
            || string.Equals(AdminPanelSeason.Of(this.ServiceProvider), "arena", StringComparison.OrdinalIgnoreCase);
        var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<DifficultyConfiguration>(this.Persistence, typeof(DifficultyPlugIn), default).ConfigureAwait(true);
        (this._current, this._isActive) = (saved ?? new DifficultyConfiguration(), isActive);
        this._game = await this.GameSource.GetOwnerAsync().ConfigureAwait(true);
        using var serverContext = this.Persistence.CreateNewContext(this._game);
        this._servers = (await serverContext.GetAsync<GameServerDefinition>().ConfigureAwait(true)).ToList();
    }

    private Task AskAsync(DifficultyPreset preset) => this.TryAsync(async () =>
    {
        if (this._isArena)
        {
            return;
        }

        (this._preview, this._chosen) = (null, preset);
        var preview = await this.Operations.CompareWithDifficultyAsync(preset, default).ConfigureAwait(true);
        if (preview.Changes.Count == 0)
        {
            this._message = L("The server is set like this already.", "Server đang đặt đúng như vậy rồi.");
            return;
        }

        this._preview = preview;
    });

    private Task AskBackAsync() => this.TryAsync(async () =>
    {
        if (this._isArena)
        {
            return;
        }

        this._chosen = null;
        this._preview = await this.Operations.CompareWithPreviousDifficultyAsync(default).ConfigureAwait(true);
    });

    private Task ApplyAsync() => this.TryAsync(async () =>
    {
        if (this._isArena || this._preview is not { } preview)
        {
            return;
        }

        this._preview = null;
        await this.Operations.ApplyPanelChangesAsync(preview.Changes, default).ConfigureAwait(true);
        await this.LoadAsync().ConfigureAwait(true);
        this._message = L("Saved. It works at once.", "Đã lưu. Có hiệu lực ngay.");
    });

    private async Task TryAsync(Func<Task> action)
    {
        if (this._isBusy)
        {
            return;
        }

        (this._isBusy, this._isError, this._message) = (true, false, null);
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (AdminOperationException ex) when (ex.Kind == AdminOperationErrorKind.Conflict)
        {
            (this._isError, this._message) = (true, L("The settings were changed in the meantime. Look at the preview again; not everything was written.", "Cài đặt vừa được sửa ở nơi khác. Hãy xem lại thay đổi; chưa ghi được tất cả."));
        }
        catch (AdminOperationException ex)
        {
            (this._isError, this._message) = (true, ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            (this._isError, this._message) = (true, AdminHostError.ForHost(ex, this.Logger, "Could not change the difficulty."));
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private void Close() => (this._preview, this._message) = (null, null);
}
