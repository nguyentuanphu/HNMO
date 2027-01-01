// <copyright file="Worlds.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using Microsoft.Extensions.Logging;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using HNMO.Persistence.Worlds;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Components;

/// <summary>
/// Admin panel page for the worlds of this season: their names, rates, texts and game servers (ROADMAP 15.7).
/// </summary>
public partial class Worlds
{
    [Inject]
    private ILogger<Worlds> Logger { get; set; } = null!;

    private static readonly TimeZoneInfo SydneyZone = ResolveSydneyZone();

    private WorldTemplateCreateRequest _newWorld = new();
    private string _newWorldServerIds = string.Empty;
    private IReadOnlyList<WorldDefinition> _worlds = [];
    private double _baseExpRate = 1.0;
    private WorldDefinition? _editingWorld;
    private bool _expDirty;
    private bool _dropDirty;
    private bool _zenDirty;
    private string _editingOpeningSydney = string.Empty;
    private string _editingServerIds = string.Empty;
    private string _statusMessage = string.Empty;
    private bool _statusIsError;
    private bool _isLoading = true;
    private bool _accessDenied;
    private bool _loadError;
    private bool _disposed;

    /// <summary>Gets or sets the world operations service.</summary>
    [Inject]
    public WorldsOperations Operations { get; set; } = null!;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await this.LoadDataAsync().ConfigureAwait(true);
            if (!this._disposed)
            {
                this.StateHasChanged();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => this._disposed = true;

    private static List<int> ParseServerIds(string text)
    {
        var ids = new List<int>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return ids;
        }

        foreach (var part in text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                ids.Add(id);
            }
        }

        return ids.Distinct().OrderBy(id => id).ToList();
    }

    private static TimeZoneInfo ResolveSydneyZone() => HNMO.Interfaces.HostSettings.CurrentTimeZone();

    private WorldSeason ProgramSeason => HNMO.Interfaces.HnmoSeasonInstance.Current switch
    {
        HNMO.Interfaces.HnmoSeasonInstance.SeasonNine => WorldSeason.Season9,
        HNMO.Interfaces.HnmoSeasonInstance.Arena => WorldSeason.Arena,
        HNMO.Interfaces.HnmoSeasonInstance.Classic => WorldSeason.Classic,
        _ => WorldSeason.Season6,
    };

    private string ProgramSeasonLabel => this.ProgramSeason switch
    {
        WorldSeason.Season9 => "Season 9",
        WorldSeason.Arena => this.T("Arena", "Đấu trường"),
        WorldSeason.Classic => "Classic 0.97d",
        _ => "Season 6.3",
    };

    private string T(string en, string vi) => IsVi ? vi : en;

    private string FormatRateRange(double min, double? max)
    {
        if (max is { } maxVal && Math.Abs(maxVal - min) > 0.0001)
        {
            return IsVi ? $"{min:0.##}x đến {maxVal:0.##}x" : $"{min:0.##}x to {maxVal:0.##}x";
        }

        return $"{min:0.##}x";
    }

    private bool HasNonUnitBaseExpRate => Math.Abs(this._baseExpRate - 1.0) > 0.0001;

    private string FormatEffectiveExpRate(double min, double? max)
    {
        var serverPart = this.FormatRateRange(min, max);
        if (!this.HasNonUnitBaseExpRate)
        {
            return serverPart;
        }

        var hasRange = max is { } maxVal && Math.Abs(maxVal - min) > 0.0001;
        var effMin = min * this._baseExpRate;
        var effPart = hasRange
            ? IsVi
                ? $"×{effMin:0.##} đến ×{max!.Value * this._baseExpRate:0.##}"
                : $"×{effMin:0.##} to ×{max!.Value * this._baseExpRate:0.##}"
            : $"×{effMin:0.##}";
        return IsVi
            ? $"{serverPart} (tỷ lệ cơ bản ×{this._baseExpRate:0.##} = {effPart} trong game)"
            : $"{serverPart} (basic rate ×{this._baseExpRate:0.##} = {effPart} in the game)";
    }

    private async Task LoadDataAsync()
    {
        if (this._disposed)
        {
            return;
        }

        this._isLoading = true;
        this._accessDenied = false;
        this._loadError = false;
        try
        {
            var worlds = await this.Operations.GetWorldsAsync().ConfigureAwait(true);
            this._baseExpRate = await this.Operations.GetBaseExperienceRateAsync().ConfigureAwait(true);
            if (worlds.Count == 0)
            {
                // Otherwise the first world would only appear after somebody has opened the website.
                try
                {
                    await this.Operations.EnsureDefaultWorldAsync().ConfigureAwait(true);
                    worlds = await this.Operations.GetWorldsAsync().ConfigureAwait(true);
                }
                catch (AdminOperationException ex) when (ex.Kind == AdminOperationErrorKind.Forbidden)
                {
                    // Who may only look at the page sees that there is no world yet.
                }
            }

            var fixedSeasonLabels = 0;
            foreach (var w in worlds)
            {
                if (w.Season != this.ProgramSeason)
                {
                    w.Season = this.ProgramSeason;
                    fixedSeasonLabels++;
                    try
                    {
                        await this.Operations.SaveWorldAsync(w).ConfigureAwait(true);
                    }
                    catch (AdminOperationException ex) when (ex.Kind == AdminOperationErrorKind.Forbidden)
                    {
                        // Viewers cannot persist updates; display the corrected season label.
                    }
                }
            }

            if (fixedSeasonLabels > 0)
            {
                this._statusIsError = false;
                this._statusMessage = this.T(
                    $"Corrected {fixedSeasonLabels} world season label(s) to {this.ProgramSeasonLabel} to match this program.",
                    $"Đã tự sửa {fixedSeasonLabels} nhãn phiên bản thế giới về {this.ProgramSeasonLabel} cho đúng với chương trình này.");
            }

            this._worlds = worlds;
            if (worlds.Count > 0 && worlds.All(w => w.WorldId != this._newWorld.SourceWorldId))
            {
                this._newWorld.SourceWorldId = worlds[0].WorldId;
            }
        }
        catch (AdminOperationException ex) when (ex.Kind == AdminOperationErrorKind.Forbidden)
        {
            if (this._disposed)
            {
                return;
            }

            this._accessDenied = true;
        }
        catch (Exception ex)
        {
            if (this._disposed)
            {
                return;
            }

            this._loadError = true;
            this._statusIsError = true;
            this._statusMessage = AdminHostError.ForHost(ex, this.Logger, "Worlds.LoadDataAsync failed");
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private void BeginEditWorld(WorldDefinition world)
    {
        this._editingWorld = new WorldDefinition
        {
            WorldId = world.WorldId,
            NameEn = world.NameEn,
            NameVi = world.NameVi,
            Season = world.Season,
            DatabaseName = world.DatabaseName,
            DatabaseConnectionString = world.DatabaseConnectionString,
            ServerIds = [.. world.ServerIds],
            ExperienceMultiplier = world.ExperienceMultiplier,
            MasterExperienceMultiplier = world.MasterExperienceMultiplier,
            DropMultiplier = world.DropMultiplier,
            ZenMultiplier = world.ZenMultiplier,
            EventPresetEn = world.EventPresetEn,
            EventPresetVi = world.EventPresetVi,
            ServerChoiceTextEn = world.ServerChoiceTextEn,
            ServerChoiceTextVi = world.ServerChoiceTextVi,
            TemplateSourceWorldId = world.TemplateSourceWorldId,
            TemplateMode = world.TemplateMode,
            OpeningDateUtc = world.OpeningDateUtc,
            TransferEnabled = world.TransferEnabled,
            IsRunning = world.IsRunning,
            IsDefault = world.IsDefault,
        };
        this._editingOpeningSydney = world.OpeningDateUtc is { } utc
            ? TimeZoneInfo.ConvertTime(utc, SydneyZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : string.Empty;
        this._editingServerIds = string.Join(",", world.ServerIds);
        this._expDirty = false;
        this._dropDirty = false;
        this._zenDirty = false;
    }

    private async Task SaveEditedWorldAsync()
    {
        if (this._editingWorld is null)
        {
            return;
        }

        try
        {
            this._editingWorld.Season = this.ProgramSeason;
            this._editingWorld.OpeningDateUtc = WorldDefinition.ParseSydneyToUtc(this._editingOpeningSydney);
            this._editingWorld.ServerIds = ParseServerIds(this._editingServerIds);
            await this.Operations.SaveWorldAsync(this._editingWorld, this._expDirty, this._dropDirty, this._zenDirty).ConfigureAwait(false);
            this._editingWorld = null;
            this._statusIsError = false;
            this._statusMessage = this.T("Saved world settings.", "Đã lưu cấu hình thế giới.");
            await this.LoadDataAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this._statusIsError = true;
            this._statusMessage = AdminHostError.ForHost(ex, this.Logger, "Worlds.SaveEditedWorldAsync failed");
        }
    }

    private async Task ToggleWorldAsync(string worldId, bool start)
    {
        try
        {
            await this.Operations.SetWorldRunningAsync(worldId, start).ConfigureAwait(false);
            this._statusIsError = false;
            this._statusMessage = start
                ? this.T($"Started world '{worldId}'.", $"Đã khởi động thế giới '{worldId}'.")
                : this.T($"Stopped world '{worldId}'.", $"Đã dừng thế giới '{worldId}'.");
            await this.LoadDataAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this._statusIsError = true;
            this._statusMessage = AdminHostError.ForHost(ex, this.Logger, "Worlds.ToggleWorldAsync failed");
        }
    }
    private async Task CreateWorldAsync()
    {
        try
        {
            var serverIds = ParseServerIds(this._newWorldServerIds);
            var worlds = await this.Operations.GetWorldsAsync().ConfigureAwait(true);
            this._baseExpRate = await this.Operations.GetBaseExperienceRateAsync().ConfigureAwait(true);
            if (worlds.FirstOrDefault(w => w.ServerIds.Intersect(serverIds).Any()) is { } other)
            {
                // A server has one set of rates, so it can't belong to two worlds.
                var taken = string.Join(", ", other.ServerIds.Intersect(serverIds));
                this._statusIsError = true;
                this._statusMessage = this.T(
                    $"Game server {taken} belongs to the world '{other.NameEn}'. Edit that world and take it out first.",
                    $"Server game {taken} đang thuộc thế giới '{other.NameVi}'. Hãy sửa thế giới đó và bỏ server ra trước.");
                return;
            }

            this._newWorld.ServerIds = serverIds;
            await this.Operations.CreateFromTemplateAsync(this._newWorld).ConfigureAwait(true);
            this._statusIsError = false;
            this._statusMessage = this.T($"Created world '{this._newWorld.NewWorldId}'.", $"Đã tạo thế giới '{this._newWorld.NewWorldId}'.");
            this._newWorld = new() { SourceWorldId = this._newWorld.SourceWorldId };
            this._newWorldServerIds = string.Empty;
            await this.LoadDataAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this._statusIsError = true;
            this._statusMessage = AdminHostError.ForHost(ex, this.Logger, "Worlds.CreateWorldAsync failed");
        }
    }
}
