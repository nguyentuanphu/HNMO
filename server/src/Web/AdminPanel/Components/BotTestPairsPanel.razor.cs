// <copyright file="BotTestPairsPanel.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static HNMO.Web.AdminPanel.Components.BotTestTexts;

/// <summary>
/// Lets every class fight every other one with test bots, and shows who won how often.
/// </summary>
public partial class BotTestPairsPanel : ComponentBase, IDisposable
{
    private readonly HashSet<byte> _chosenClasses = [];
    private BotTestRunService? _service;
    private IReadOnlyList<CharacterClass> _classes = [];
    private Timer? _refresh;
    private int _maximumLevel = 400;
    private int _level = 220;
    private int _fights = 6;
    private int _count = 3;
    private bool _allowsHealingPotions;
    private bool _isStarting;
    private bool _wasRunning;
    private string? _message;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private ILogger<BotTestPairsPanel> Logger { get; set; } = null!;

    private bool IsPairRunOn => this._service?.Current is { IsRunning: true, Settings.IsPairRun: true };

    private bool IsLocked => this._isStarting || this._service is { Current.IsRunning: true } or { Plan.IsOver: false };

    /// <inheritdoc />
    public void Dispose() => this._refresh?.Dispose();

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this._service = this.Services.GetService<BotTestRunService>();
        if (this._service is not { IsAvailable: true } service)
        {
            return;
        }

        var configuration = await service.GetConfigurationAsync().ConfigureAwait(true);
        this._classes = BotTestSettings.GetClasses(configuration);
        this._maximumLevel = configuration.MaximumLevel;
        this._level = Math.Min(this._level, this._maximumLevel);
        this._chosenClasses.UnionWith(this._classes.Select(c => c.Number));
        if (service.Current is { Settings: { IsPairRun: true } settings })
        {
            // The boxes show what the run below them was started with, not the defaults of a new one.
            this._chosenClasses.IntersectWith(settings.ClassNumbers);
            this._level = settings.Level;
            this._fights = settings.FightsPerPair;
            this._count = settings.BotsPerClass;
            this._allowsHealingPotions = settings.AllowsHealingPotions;
        }

        this._refresh = new Timer(_ => this.Refresh(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    private static IEnumerable<(string Name, int Fights, int Wins)> GetClassResults(IReadOnlyList<BotTestFightReport> fights)
        => fights
            .SelectMany(pair => new[] { (Name: pair.FirstClass, pair.Fights, Wins: pair.FirstWins), (Name: pair.SecondClass, pair.Fights, Wins: pair.SecondWins) })
            .GroupBy(line => line.Name, StringComparer.Ordinal)
            .Select(group => (group.Key, Fights: group.Sum(line => line.Fights), Wins: group.Sum(line => line.Wins)))
            .OrderByDescending(line => (double)line.Wins / Math.Max(1, line.Fights));

    private void Choose(byte classNumber, bool isChosen)
    {
        if (isChosen)
        {
            this._chosenClasses.Add(classNumber);
        }
        else
        {
            this._chosenClasses.Remove(classNumber);
        }
    }

    private void Refresh()
    {
        // Once more after the end: the last look shows the finished report.
        var isRunning = this.IsLocked;
        if (isRunning || this._wasRunning)
        {
            this._wasRunning = isRunning;
            _ = this.InvokeAsync(this.StateHasChanged);
        }
    }

    private async Task StartAsync()
    {
        if (this._service is not { } service || this.IsLocked || this._chosenClasses.Count < 2)
        {
            return;
        }

        this._message = null;
        this._isStarting = true;
        try
        {
            var settings = new BotTestSettings([.. this._chosenClasses.Order()], this._count, this._level, null, BotTestSettings.MaximumDuration, BotTestParts.Pairs)
            {
                FightsPerPair = this._fights,
                AllowsHealingPotions = this._allowsHealingPotions,
            };

            // Always at normal speed: buffs, poison and waiting times of skills decide fights, and they keep normal time.
            if (!await service.TryStartAsync(settings, 1).ConfigureAwait(true))
            {
                this._message = L("Another test run goes on, here or in another season.", "Đang có một lượt thử khác, ở đây hoặc ở season khác.");
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "The fights couldn't start.");
            this._message = L("The test run couldn't start. The server's log says why.", "Không bắt đầu được lượt thử. Nhật ký server ghi lý do.");
        }
        finally
        {
            this._isStarting = false;
        }
    }

    private async Task StopAsync()
    {
        if (this._service is { } service)
        {
            await service.StopAsync().ConfigureAwait(true);
        }
    }
}
