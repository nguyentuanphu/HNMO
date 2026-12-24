// <copyright file="DropTestCard.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.ItemDrops;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.DropRules;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.Shared.Components.GamePictures;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// A card which tries what a monster would drop in 1,000 kills. It uses the settings which are saved on a running
/// game server and its real drop rules (<see cref="DropTester"/>), and saves nothing.
/// </summary>
public sealed partial class DropTestCard : ComponentBase, IDisposable
{
    private const byte ZenItemGroup = 14;
    private const short ZenItemNumber = 15;

    private readonly CancellationTokenSource _disposed = new();
    private List<(string Name, IGameServerContext Context)> _servers = [];
    private IReadOnlyList<GameMapDefinition> _maps = [];
    private IReadOnlyList<DropTestRow> _rows = [];
    private DropTestResult? _result;
    private string? _error;
    private int _serverIndex;
    private int _mapIndex;
    private int _monsterNumber;
    private int _level = 1;
    private bool _hasMonsters;
    private bool _hadUnsavedChanges;
    private bool _isRunning;

    /// <summary>Gets or sets the check whether the page has changes which are not saved yet. It is asked at the start of a test.</summary>
    [Parameter]
    public Func<bool>? HasUnsavedChanges { get; set; }

    /// <summary>Gets or sets one more sentence for the page on which the card is.</summary>
    [Parameter]
    public string? Note { get; set; }

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private IGameServerContext? Server => this._serverIndex >= 0 && this._serverIndex < this._servers.Count ? this._servers[this._serverIndex].Context : null;

    private int MaximumLevel => Math.Max(1, (int)(this.Server?.Configuration.MaximumLevel ?? 1));

    /// <inheritdoc />
    public void Dispose()
    {
        this._disposed.Cancel();
        this._disposed.Dispose();
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        this._servers = (this.ServiceProvider.GetService<IList<IManageableServer>>() ?? [])
            .Where(server => server is IGameServerContextProvider)
            .Select(server => (server.Description, ((IGameServerContextProvider)server).Context))
            .ToList();
        var first = this.Server?.Configuration.Maps
            .Where(map => map.IsActive)
            .OrderBy(map => map.Number)
            .SelectMany(map => map.MonsterSpawns)
            .Select(spawn => spawn.MonsterDefinition)
            .FirstOrDefault(monster => monster is { ObjectKind: NpcObjectKind.Monster, IsActive: true });
        if (first is not null)
        {
            this._hasMonsters = true;
            this.ChooseMonster(first.Number);
        }
    }

    private static string Amount(long amount) => amount.ToString("N0", CultureInfo.CurrentUICulture);

    private static string Share(int count, int kills) => string.Format(CultureInfo.CurrentUICulture, "{0:0.#}%", count * 100.0 / kills);

    private static string Words(DropTestItem item)
    {
        var words = new List<string>();
        Add(EventText.L("Luck", "May mắn"), item.WithLuck);
        Add(EventText.L("Skill", "Kỹ năng"), item.WithSkill);
        Add(EventText.L("Additional option", "Dòng cộng thêm"), item.WithOption);
        Add(EventText.L("Sockets", "Lỗ khảm"), item.WithSockets);
        if (item.ExcellentOptions.Count > 0)
        {
            var options = item.ExcellentOptions.Select(entry => $"{OptionName(entry.Option)} ({Amount(entry.Count)})");
            words.Add(string.Format(CultureInfo.CurrentUICulture, EventText.L("Excellent options: {0}", "Dòng hoàn hảo: {0}"), string.Join(", ", options)));
        }

        return string.Join(" · ", words);

        void Add(string name, int count)
        {
            if (count > 0)
            {
                words.Add($"{name}: {Amount(count)}");
            }
        }
    }

    private static string OptionName(HNMO.DataModel.Configuration.Items.IncreasableItemOption option) =>
        option.PowerUpDefinition?.TargetAttribute?.Designation is { Length: > 0 } name
            ? name
            : string.Format(CultureInfo.CurrentUICulture, EventText.L("Option {0}", "Dòng {0}"), option.Number);

    private static List<DropTestRow> CreateRows(DropTestResult result, GameWords words)
    {
        var rows = result.Items.Select(item =>
        {
            var name = words.ItemWithLevel(item.Definition.Group, item.Definition.Number, item.Level);
            if (item.IsExcellent)
            {
                name = string.Format(CultureInfo.CurrentUICulture, EventText.L("Excellent {0}", "{0} hoàn hảo"), name);
            }

            if (item.AncientSet is { } set)
            {
                name = string.Format(CultureInfo.CurrentUICulture, EventText.L("{0}, Ancient set {1}", "{0}, đồ Thần (Ancient) bộ {1}"), name, set.Name);
            }

            return new DropTestRow((item.Definition.Group, item.Definition.Number), name, Words(item), item.Count, Share(item.Count, result.Kills));
        }).ToList();
        if (result.KillsWithZen > 0)
        {
            var total = string.Format(CultureInfo.CurrentUICulture, EventText.L("{0} Zen in total", "Tổng cộng {0} Zen"), Amount(result.TotalZen));
            rows.Add(new DropTestRow((ZenItemGroup, ZenItemNumber), "Zen", total, result.KillsWithZen, Share(result.KillsWithZen, result.Kills)));
        }

        if (result.KillsWithNothing > 0)
        {
            rows.Add(new DropTestRow(null, EventText.L("Nothing", "Không rơi gì"), string.Empty, result.KillsWithNothing, Share(result.KillsWithNothing, result.Kills)));
        }

        return rows.OrderByDescending(row => row.Count).ToList();
    }

    private string Summary(DropTestResult result)
    {
        var monster = GameObjectChoice.Find(this.Server!.Configuration, GamePictureKind.Monster, 0, this._monsterNumber)?.DisplayName;
        return string.Format(
            CultureInfo.CurrentUICulture,
            EventText.L("{0} kills of {1}: {2} items, {3} Zen in total, {4} kills with nothing.", "{0} lần hạ {1}: {2} vật phẩm, tổng cộng {3} Zen, {4} lần không rơi gì."),
            Amount(result.Kills),
            monster,
            Amount(result.Items.Sum(item => item.Count)),
            Amount(result.TotalZen),
            Amount(result.KillsWithNothing));
    }

    private MonsterDefinition? FindMonster() =>
        this.Server?.Configuration.Monsters.FirstOrDefault(monster => monster.Number == this._monsterNumber && monster.ObjectKind == NpcObjectKind.Monster);

    private void ChooseMonster(int number)
    {
        this._monsterNumber = number;
        var level = this.FindMonster()?.Attributes.FirstOrDefault(attribute => attribute.AttributeDefinition == Stats.Level)?.Value ?? 1;
        this._level = Math.Clamp((int)level, 1, this.MaximumLevel);
        this.UpdateMaps();
    }

    private void ChooseLevel(int level)
    {
        this._level = level;
        this.Forget();
    }

    private void UpdateMaps()
    {
        this._maps = this.Server is { } server && this.FindMonster() is { } monster ? DropTester.GetMaps(server.Configuration, monster) : [];
        this._mapIndex = 0;
        this._level = Math.Clamp(this._level, 1, this.MaximumLevel);
        this.Forget();
    }

    /// <summary>A result belongs to its choices, so another choice takes it away.</summary>
    private void Forget()
    {
        this._result = null;
        this._rows = [];
        this._error = null;
        this._hadUnsavedChanges = false;
    }

    private async Task RunAsync()
    {
        if (this._isRunning || this.Server is not { } server)
        {
            return;
        }

        this.Forget();
        if (this.FindMonster() is not { } monster || this._mapIndex < 0 || this._mapIndex >= this._maps.Count)
        {
            this._error = EventText.L("The running server doesn’t know this monster yet. Save it and restart the server, or choose another one.", "Máy chủ đang chạy chưa có con quái này. Hãy lưu rồi khởi động lại máy chủ, hoặc chọn con khác.");
            return;
        }

        var map = this._maps[this._mapIndex];
        if (!DropTester.IsSupported(server.Configuration, map))
        {
            this._error = EventText.L("This can’t be tried for Chaos Castle: a round there gives a fixed number of jewels, not drops per kill.", "Không thử được với Chaos Castle: mỗi trận ở đó cho số ngọc cố định, không tính theo từng con quái.");
            return;
        }

        this._isRunning = true;
        try
        {
            this._hadUnsavedChanges = this.HasUnsavedChanges?.Invoke() is true;
            var tester = new DropTester(server, this.ServiceProvider.GetService<IRandomizer>());
            var level = this._level;
            var token = this._disposed.Token;
            var result = await Task.Run(() => tester.RunAsync(monster, map, level, DropTester.MaximumKills, token).AsTask(), token).ConfigureAwait(true);
            this._rows = CreateRows(result, new GameWords(server.Configuration));
            this._result = result;
        }
        catch (OperationCanceledException)
        {
            // The page was closed.
        }
        catch (Exception ex)
        {
            this.ServiceProvider.GetService<ILogger<DropTestCard>>()?.LogError(ex, "The drop test failed for the monster {Monster}.", this._monsterNumber);
            this._error = EventText.L("The test didn’t work. Nothing was changed. Try again, and look into the server’s log if it happens again.", "Lần thử không thành công. Không có gì bị thay đổi. Hãy thử lại; nếu vẫn lỗi, xem nhật ký của máy chủ.");
        }
        finally
        {
            this._isRunning = false;
        }
    }
}
