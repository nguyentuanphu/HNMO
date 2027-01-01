// <copyright file="CharacterTools.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using Microsoft.Extensions.Logging;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Components;

/// <summary>Code-behind for <see cref="CharacterTools"/> (ROADMAP 14.15).</summary>
public partial class CharacterTools
{
    [Inject]
    private ILogger<CharacterTools> Logger { get; set; } = null!;

    private readonly List<GameMapDefinition> _towns = new();
    private readonly List<CharacterClass> _classes = new();
    private readonly List<MagicEffectDefinition> _buffs = new();

    private string _characterName = string.Empty;
    private string _selectedTownMap = string.Empty;
    private string _moveReason = string.Empty;
    private short _selectedBuffNumber;
    private int _buffDurationSeconds = 1800;
    private string _buffReason = string.Empty;
    private string _selectedClassIdText = string.Empty;
    private CharacterEditRequest _edit = new();
    private CharacterToolSnapshot? _snapshot;
    private bool _busy;
    private bool _isLoading = true;
    private bool _accessDenied;
    private bool _loadError;
    private bool _disposed;
    private string _error = string.Empty;
    private string _status = string.Empty;

    [Inject]
    private CharacterToolsOperations Operations { get; set; } = null!;

    private static bool IsVi =>
        string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await this.LoadCatalogDataAsync().ConfigureAwait(true);
            if (!this._disposed)
            {
                this.StateHasChanged();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => this._disposed = true;

    private async Task LoadCatalogDataAsync()
    {
        if (this._disposed)
        {
            return;
        }

        this._isLoading = true;
        this._accessDenied = false;
        this._loadError = false;
        this._error = string.Empty;
        try
        {
            var (towns, classes, buffs) = await this.Operations.LoadCatalogAsync(CancellationToken.None).ConfigureAwait(true);
            if (this._disposed)
            {
                return;
            }

            this._towns.Clear();
            this._towns.AddRange(towns);
            this._classes.Clear();
            this._classes.AddRange(classes);
            this._buffs.Clear();
            this._buffs.AddRange(buffs);
            if (this._buffs.Count > 0)
            {
                this._selectedBuffNumber = this._buffs[0].Number;
            }
        }
        catch (HNMO.Web.AdminPanel.Operations.AdminOperationException ex) when (ex.Kind == HNMO.Web.AdminPanel.Operations.AdminOperationErrorKind.Forbidden)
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
            this._error = AdminHostError.ForHost(ex, this.Logger, "CharacterTools.LoadCatalogDataAsync failed");
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private string L(string en, string vi) => IsVi ? vi : en;

    private async Task LoadCharacterAsync()
    {
        this._error = string.Empty;
        this._status = string.Empty;
        this._busy = true;
        try
        {
            var loaded = await this.Operations.LoadCharacterAsync(this._characterName, CancellationToken.None).ConfigureAwait(true);
            this.BindSnapshot(loaded);
        }
        catch (Exception ex)
        {
            this._snapshot = null;
            this._error = AdminHostError.ForHost(ex, this.Logger, "CharacterTools.LoadCharacterAsync failed");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task MoveToTownAsync()
    {
        if (this._snapshot is null)
        {
            return;
        }

        this._error = string.Empty;
        this._status = string.Empty;
        this._busy = true;
        try
        {
            ushort? mapNum = ushort.TryParse(this._selectedTownMap, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null;
            var result = await this.Operations.MoveToTownAsync(this._snapshot.CharacterName, mapNum, this._moveReason, CancellationToken.None).ConfigureAwait(true);
            var reloaded = await this.Operations.LoadCharacterAsync(this._snapshot.CharacterName, CancellationToken.None).ConfigureAwait(true);
            this.BindSnapshot(reloaded);
            this._status = this.L(
                $"Moved {reloaded.CharacterName} to {result["mapName"]} ({result["x"]}, {result["y"]}).",
                $"Đã đưa {reloaded.CharacterName} về {result["mapName"]} ({result["x"]}, {result["y"]}).");
        }
        catch (Exception ex)
        {
            this._error = AdminHostError.ForHost(ex, this.Logger, "CharacterTools.MoveToTownAsync failed");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task ApplyBuffAsync()
    {
        if (this._snapshot is null)
        {
            return;
        }

        this._error = string.Empty;
        this._status = string.Empty;
        this._busy = true;
        try
        {
            var result = await this.Operations.ApplyBuffAsync(this._snapshot.CharacterName, this._selectedBuffNumber, this._buffDurationSeconds, this._buffReason, CancellationToken.None).ConfigureAwait(true);
            this._status = this.L(
                $"Applied buff {result["effectName"]} for {this._buffDurationSeconds}s.",
                $"Đã ban tặng bùa {result["effectName"]} trong {this._buffDurationSeconds} giây.");
        }
        catch (Exception ex)
        {
            this._error = AdminHostError.ForHost(ex, this.Logger, "CharacterTools.ApplyBuffAsync failed");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task ClearBuffsAsync()
    {
        if (this._snapshot is null)
        {
            return;
        }

        this._error = string.Empty;
        this._status = string.Empty;
        this._busy = true;
        try
        {
            await this.Operations.ClearBuffsAsync(this._snapshot.CharacterName, this._buffReason, CancellationToken.None).ConfigureAwait(true);
            this._status = this.L("Cleared active timed buffs.", "Đã xóa các bùa hỗ trợ đang có hiệu lực.");
        }
        catch (Exception ex)
        {
            this._error = AdminHostError.ForHost(ex, this.Logger, "CharacterTools.ClearBuffsAsync failed");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task SaveOfflineEditsAsync()
    {
        if (this._snapshot is null)
        {
            return;
        }

        this._error = string.Empty;
        this._status = string.Empty;
        this._busy = true;
        try
        {
            var result = await this.Operations.EditOfflineCharacterAsync(this._snapshot.CharacterName, this.CreateRequest(), CancellationToken.None).ConfigureAwait(true);
            var reloaded = await this.Operations.LoadCharacterAsync(this._snapshot.CharacterName, CancellationToken.None).ConfigureAwait(true);
            this.BindSnapshot(reloaded);
            var rewardNote = this.L(
                result["classQuestRewardsEn"]?.GetValue<string>() ?? string.Empty,
                result["classQuestRewardsVi"]?.GetValue<string>() ?? string.Empty);
            this._status = string.IsNullOrEmpty(rewardNote)
                ? this.L("Saved offline character changes and recorded audit log.", "Đã lưu chỉnh sửa ngoại tuyến và ghi nhật ký kiểm toán.")
                : this.L(
                    $"Saved offline character changes and recorded audit log. {rewardNote}",
                    $"Đã lưu chỉnh sửa ngoại tuyến và ghi nhật ký kiểm toán. {rewardNote}");
        }
        catch (Exception ex)
        {
            this._error = AdminHostError.ForHost(ex, this.Logger, "CharacterTools.SaveOfflineEditsAsync failed");
        }
        finally
        {
            this._busy = false;
        }
    }

    /// <summary>Tells whether the chosen class has the stat; without it, the field isn't shown and not sent.</summary>
    private bool HasStat(AttributeDefinition stat) =>
        this._classes.FirstOrDefault(c => c.GetId().ToString() == this._selectedClassIdText)?.StatAttributes.Any(a => a.Attribute?.Id == stat.Id) is true;

    private bool WillRemoveMasterProgress()
    {
        if (this._snapshot is not { } s)
        {
            return false;
        }

        if (!Guid.TryParse(this._selectedClassIdText, out var selectedId) || selectedId == Guid.Empty || selectedId == s.CharacterClassId)
        {
            return false;
        }

        var currentClass = this._classes.FirstOrDefault(c => c.GetId() == s.CharacterClassId);
        var targetClass = this._classes.FirstOrDefault(c => c.GetId() == selectedId);
        return currentClass?.IsMasterClass is true
            && targetClass is { IsMasterClass: false }
            && (s.MasterLevel > 0 || s.MasterSkillCount > 0);
    }

    private CharacterEditRequest CreateRequest() => new()
    {
        Level = this._edit.Level,
        MasterLevel = this.HasStat(Stats.MasterLevel) ? this._edit.MasterLevel : null,
        Resets = this._edit.Resets,
        Strength = this._edit.Strength,
        Agility = this._edit.Agility,
        Vitality = this._edit.Vitality,
        Energy = this._edit.Energy,
        Leadership = this.HasStat(Stats.BaseLeadership) ? this._edit.Leadership : null,
        Zen = this._edit.Zen,
        CharacterClassId = Guid.TryParse(this._selectedClassIdText, out var parsedClass) && parsedClass != Guid.Empty ? parsedClass : null,
        GivePointsForAddedLevels = this._edit.GivePointsForAddedLevels,
        Reason = this._edit.Reason,
    };

    private void BindSnapshot(CharacterToolSnapshot loaded)
    {
        this._snapshot = loaded;
        this._selectedClassIdText = loaded.CharacterClassId == Guid.Empty ? string.Empty : loaded.CharacterClassId.ToString();
        this._edit = new CharacterEditRequest
        {
            Level = loaded.Level,
            MasterLevel = this.HasStat(Stats.MasterLevel) ? loaded.MasterLevel : null,
            Resets = loaded.Resets,
            Strength = loaded.Strength,
            Agility = loaded.Agility,
            Vitality = loaded.Vitality,
            Energy = loaded.Energy,
            Leadership = this.HasStat(Stats.BaseLeadership) ? loaded.Leadership : null,
            Zen = loaded.Zen,
            CharacterClassId = loaded.CharacterClassId,
            Reason = this._edit.Reason,
        };
    }
}
