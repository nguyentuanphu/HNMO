// <copyright file="WorldEditor.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.TerrainEditor;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

/// <summary>
/// Interactive Three.js 3D World Editor in the Admin Panel (ROADMAP 14.24 Part A):
/// inspect maps as players see them, paint terrain attributes, place/edit monster spawns and gates,
/// and persist simultaneously to the server database and web client data directory.
/// </summary>
public partial class WorldEditor : IAsyncDisposable
{
    private const string EditorScriptPath = "./_content/HNMO.Web.AdminPanel/js/world-editor.js";

    private ElementReference _viewportRef;
    private IContext? _context;
    private GameConfiguration? _config;
    private List<GameMapDefinition> _maps = new();
    private List<MonsterDefinition> _monsters = new();
    private List<ExitGate> _allExitGates = new();
    private GameMapDefinition? _selectedMap;

    private IJSObjectReference? _jsModule;
    private IJSObjectReference? _editorHandle;
    private DotNetObjectReference<WorldEditor>? _dotNetRef;
    private CancellationTokenSource? _disposeCts;

    private bool _isLoading = true;
    private bool _isSaving;
    private bool _needsMapPush = true;
    private bool _canUndo;
    private bool _canRedo;
    private bool _showOverlay = true;
    private bool _showSpawns = true;
    private bool _showGates = true;
    private bool _statusError;

    private string _activeTool = "inspect";
    private string _cameraMode = "orbit";
    private string _activeTab = "spawns";
    private string _renderModeLabel = "Three.js";
    private string? _statusMessage;
    private IReadOnlyList<string> _statusDetails = [];

    private int _brushRadius = 2;
    private int _cursorX;
    private int _cursorY;
    private int _cursorHeight;
    private int _cursorFlags;
    private int _jumpX = 128;
    private int _jumpY = 128;
    private short _defaultMonsterNumber;
    private int _newObjectType;
    private double _newObjectScale = 1.0;
    private string _lightBrushColor = "#ffd98c";
    private double _lightBrushIntensity = 0.45;
    private string _ambientColor = "#ffffff";
    private double _ambientIntensity = 0.85;
    private int _totalWorldObjects;
    private List<WorldObjectRow> _worldObjects = new();
    private string? _minimapPreviewUrl;

    /// <summary>Gets or sets the optionally routed map identifier.</summary>
    [Parameter]
    public Guid SelectedMapId { get; set; }

    [Inject]
    private IDataSource<GameConfiguration> GameConfigurationSource { get; set; } = null!;

    [Inject]
    private WorldEditorDataService DataService { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private IJSRuntime JavaScript { get; set; } = null!;

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [Inject]
    private ILogger<WorldEditor> Logger { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private bool IsHostComputer =>
        this.ServiceProvider.GetService<IHttpContextAccessor>()?.HttpContext is { } http
        && HostComputerRequest.IsFromHostComputer(http);

    /// <summary>Receives cursor coordinates and tile flags from the Three.js viewport.</summary>
    /// <param name="x">Tile X (0-255).</param>
    /// <param name="y">Tile Y (0-255).</param>
    /// <param name="flags">Terrain attribute mask.</param>
    /// <param name="height">Terrain height value.</param>
    /// <returns>Completed task.</returns>
    [JSInvokable]
    public Task OnCursorMovedAsync(int x, int y, int flags, int height)
    {
        this._cursorX = x;
        this._cursorY = y;
        this._cursorFlags = flags;
        this._cursorHeight = height;
        this.StateHasChanged();
        return Task.CompletedTask;
    }

    /// <summary>Updates undo/redo button availability from the JS editor history stack.</summary>
    /// <param name="canUndo">Whether undo is available.</param>
    /// <param name="canRedo">Whether redo is available.</param>
    /// <returns>Completed task.</returns>
    [JSInvokable]
    public Task OnHistoryChangedAsync(bool canUndo, bool canRedo)
    {
        this._canUndo = canUndo;
        this._canRedo = canRedo;
        this.StateHasChanged();
        return Task.CompletedTask;
    }

    /// <summary>Handles clicking on the 3D terrain to place a spawn, enter gate, or exit gate.</summary>
    /// <param name="x">Tile X (0-255).</param>
    /// <param name="y">Tile Y (0-255).</param>
    /// <param name="tool">Active placement tool identifier.</param>
    /// <returns>Asynchronous task.</returns>
    [JSInvokable]
    public async Task OnTerrainPlaceRequestedAsync(int x, int y, string tool)
    {
        if (this._context is null || this._selectedMap is null)
        {
            return;
        }

        var bx = (byte)Math.Clamp(x, 0, 255);
        var by = (byte)Math.Clamp(y, 0, 255);
        if (tool == "spawn")
        {
            var monster = this._monsters.FirstOrDefault(m => m.Number == this._defaultMonsterNumber)
                ?? this._monsters.FirstOrDefault();
            if (monster is null)
            {
                return;
            }

            var area = this._context.CreateNew<MonsterSpawnArea>();
            area.GameMap = this._selectedMap;
            area.MonsterDefinition = monster;
            area.X1 = bx;
            area.Y1 = by;
            area.X2 = (byte)Math.Min(255, bx + 4);
            area.Y2 = (byte)Math.Min(255, by + 4);
            area.Quantity = 3;
            area.SpawnTrigger = SpawnTrigger.Automatic;
            this._selectedMap.MonsterSpawns.Add(area);
            this._activeTab = "spawns";
        }
        else if (tool == "enterGate")
        {
            var gate = this._context.CreateNew<EnterGate>();
            gate.X1 = bx;
            gate.Y1 = by;
            gate.X2 = (byte)Math.Min(255, bx + 2);
            gate.Y2 = (byte)Math.Min(255, by + 2);
            gate.Number = HNMO.Web.Shared.Components.MapEditor.EnterGateNumbers.Next(this._selectedMap);
            gate.LevelRequirement = 1;
            gate.TargetGate = this._allExitGates.FirstOrDefault();
            this._selectedMap.EnterGates.Add(gate);
            this._activeTab = "enterGates";
        }
        else if (tool == "exitGate")
        {
            var gate = this._context.CreateNew<ExitGate>();
            gate.Map = this._selectedMap;
            gate.X1 = bx;
            gate.Y1 = by;
            gate.X2 = (byte)Math.Min(255, bx + 2);
            gate.Y2 = (byte)Math.Min(255, by + 2);
            gate.Direction = Direction.South;
            this._selectedMap.ExitGates.Add(gate);
            this._allExitGates.Add(gate);
            this._activeTab = "exitGates";
        }
        else if (tool == "addObject" && this._editorHandle is not null)
        {
            await this._editorHandle.InvokeAsync<int>("addObject", this._newObjectType, x, y, this._newObjectScale).ConfigureAwait(true);
            this._activeTab = "objects";
            await this.RefreshObjectsListAsync().ConfigureAwait(true);
        }

        await this.PushEntitiesToViewportAsync().ConfigureAwait(true);
        this.StateHasChanged();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (this._disposeCts is not null)
        {
            await this._disposeCts.CancelAsync().ConfigureAwait(false);
            this._disposeCts.Dispose();
            this._disposeCts = null;
        }

        if (this._editorHandle is not null)
        {
            try
            {
                await this._editorHandle.InvokeVoidAsync("dispose").ConfigureAwait(false);
                await this._editorHandle.DisposeAsync().ConfigureAwait(false);
            }
            catch (JSDisconnectedException)
            {
                // Circuit closed before cleanup.
            }
        }

        if (this._jsModule is not null)
        {
            try
            {
                await this._jsModule.DisposeAsync().ConfigureAwait(false);
            }
            catch (JSDisconnectedException)
            {
                // Ignore disconnect on teardown.
            }
        }

        this._dotNetRef?.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this._disposeCts = new CancellationTokenSource();
        this._context = await this.GameConfigurationSource.GetContextAsync(this._disposeCts.Token).ConfigureAwait(true);
        this._config = await this.GameConfigurationSource.GetOwnerAsync(Guid.Empty, this._disposeCts.Token).ConfigureAwait(true);
        this._maps = this._config.Maps.OrderBy(m => m.Number).ThenBy(m => m.Discriminator).ToList();
        this._monsters = this._config.Monsters.OrderBy(m => m.Number).ToList();
        this._defaultMonsterNumber = this._monsters.FirstOrDefault()?.Number ?? 0;
        this._allExitGates = this._maps.SelectMany(m => m.ExitGates).ToList();
        this._selectedMap = (this.SelectedMapId != Guid.Empty ? this._maps.FirstOrDefault(m => m.GetId() == this.SelectedMapId) : null)
            ?? this._maps.FirstOrDefault();
        this._isLoading = false;
        this._needsMapPush = true;
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (this._selectedMap is null || this._isLoading)
        {
            return;
        }

        if (this._jsModule is null)
        {
            this._jsModule = await this.JavaScript.InvokeAsync<IJSObjectReference>("import", EditorScriptPath).ConfigureAwait(true);
            this._dotNetRef = DotNetObjectReference.Create(this);
            var apiBase = this.NavigationManager.BaseUri.TrimEnd('/') + "/api/world-editor";
            this._editorHandle = await this._jsModule.InvokeAsync<IJSObjectReference>(
                "createWorldEditor",
                this._viewportRef,
                this._dotNetRef,
                new { dataBaseUrl = apiBase }).ConfigureAwait(true);
            this._needsMapPush = true;
        }

        if (this._needsMapPush && this._editorHandle is not null)
        {
            this._needsMapPush = false;
            await this.LoadSelectedMapIntoViewportAsync().ConfigureAwait(true);
        }
    }

    private static string L(string en, string vi, CultureInfo? culture = null) =>
        (culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    /// <summary>Returns the localized display name of a map for the active UI culture.</summary>
    internal static string FormatMapDisplayName(GameMapDefinition map, CultureInfo? culture = null)
    {
        var effectiveCulture = culture ?? CultureInfo.CurrentUICulture;
        var name = map.Name.GetTranslation(effectiveCulture)?.Trim();
        return string.IsNullOrWhiteSpace(name)
            ? L("Unnamed map", "Bản đồ chưa đặt tên", effectiveCulture)
            : name;
    }

    /// <summary>Builds unique, number-free option labels for all maps in the selector.</summary>
    internal static Dictionary<GameMapDefinition, string> BuildMapOptionLabels(
        IReadOnlyList<GameMapDefinition> maps,
        CultureInfo? culture = null)
    {
        var effectiveCulture = culture ?? CultureInfo.CurrentUICulture;
        return DisambiguateLabels(
            maps,
            m => FormatMapDisplayName(m, effectiveCulture),
            m => m.IsActive ? null : L("disabled", "đang tắt", effectiveCulture),
            effectiveCulture,
            (m, c) =>
            {
                if (m.SafezoneMap is null || ReferenceEquals(m.SafezoneMap, m) || (m.SafezoneMap.GetId() != Guid.Empty && m.SafezoneMap.GetId() == m.GetId()))
                {
                    return L("safe town", "thành chính", c);
                }

                return $"{L("via", "qua", c)} {FormatMapDisplayName(m.SafezoneMap, c)}";
            },
            (m, c) => m.BattleZone is not null ? L("battle zone", "khu chiến đấu", c) : L("standard", "bình thường", c));
    }

    /// <summary>Formats a single map option label, adding descriptive words if multiple maps share the same name.</summary>
    internal static string FormatMapOptionLabel(
        GameMapDefinition map,
        IReadOnlyList<GameMapDefinition> allMaps,
        CultureInfo? culture = null)
    {
        var labels = BuildMapOptionLabels(allMaps, culture);
        if (labels.TryGetValue(map, out var existing))
        {
            return existing;
        }

        return BuildMapOptionLabels([map], culture)[map];
    }

    /// <summary>Builds unique labels for destination exit gates, preserving coordinates and telling colliding gates apart with words.</summary>
    internal static Dictionary<ExitGate, string> BuildExitGateOptionLabels(
        IReadOnlyList<ExitGate> gates,
        IReadOnlyDictionary<GameMapDefinition, string> mapLabels,
        CultureInfo? culture = null)
    {
        var effectiveCulture = culture ?? CultureInfo.CurrentUICulture;

        string MapTextOf(ExitGate gate) =>
            gate.Map is { } map
                ? (mapLabels.TryGetValue(map, out var cached) ? cached : FormatMapOptionLabel(map, [], effectiveCulture))
                : L("Unknown map", "Bản đồ chưa rõ", effectiveCulture);

        string BaseCoordLabel(ExitGate gate) => $"{MapTextOf(gate)}: ({gate.X1},{gate.Y1})";

        var baseGroups = gates
            .GroupBy(BaseCoordLabel, StringComparer.Create(effectiveCulture, ignoreCase: true))
            .Where(g => g.Count() > 1)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Create(effectiveCulture, ignoreCase: true));

        var boundsAdjustedBases = new Dictionary<ExitGate, string>(ReferenceComparer<ExitGate>.Instance);
        foreach (var gate in gates)
        {
            var coordBase = BaseCoordLabel(gate);
            if (baseGroups.TryGetValue(coordBase, out var colliding)
                && colliding.Select(g => (g.X1, g.Y1, g.X2, g.Y2)).Distinct().Count() > 1
                && (gate.X2 != gate.X1 || gate.Y2 != gate.Y1))
            {
                boundsAdjustedBases[gate] = $"{coordBase}–({gate.X2},{gate.Y2})";
            }
            else
            {
                boundsAdjustedBases[gate] = coordBase;
            }
        }

        return DisambiguateLabels(
            gates,
            g => boundsAdjustedBases[g],
            _ => null,
            effectiveCulture,
            (g, c) => g.IsSpawnGate ? L("spawn", "hồi sinh", c) : L("destination", "cổng đến", c),
            (g, c) => FormatDirection(g.Direction, c));
    }

    private static Dictionary<T, string> DisambiguateLabels<T>(
        IReadOnlyList<T> items,
        Func<T, string> baseSelector,
        Func<T, string?> initialTagSelector,
        CultureInfo culture,
        params Func<T, CultureInfo, string?>[] hintSelectors)
        where T : class
    {
        var entries = new List<(T Item, string Base, List<string> Tags)>(items.Count);
        var uniqueItems = new Dictionary<T, int>(ReferenceComparer<T>.Instance);
        foreach (var item in items)
        {
            if (uniqueItems.ContainsKey(item))
            {
                continue;
            }

            uniqueItems[item] = entries.Count;
            var tags = new List<string>();
            var initialTag = initialTagSelector(item);
            if (!string.IsNullOrWhiteSpace(initialTag))
            {
                tags.Add(initialTag);
            }

            entries.Add((item, baseSelector(item), tags));
        }

        static string Render(string baseLabel, List<string> tags) =>
            tags.Count == 0 ? baseLabel : $"{baseLabel} ({string.Join(", ", tags)})";

        var comparer = StringComparer.Create(culture, ignoreCase: true);

        foreach (var hintSelector in hintSelectors)
        {
            var collidingGroups = entries
                .GroupBy(e => Render(e.Base, e.Tags), comparer)
                .Where(g => g.Count() > 1)
                .ToList();
            if (collidingGroups.Count == 0)
            {
                break;
            }

            foreach (var group in collidingGroups)
            {
                var hints = group.Select(e => hintSelector(e.Item, culture) ?? string.Empty).ToList();
                if (hints.Distinct(comparer).Count() <= 1)
                {
                    continue;
                }

                foreach (var entry in group)
                {
                    var hint = hintSelector(entry.Item, culture);
                    if (!string.IsNullOrWhiteSpace(hint))
                    {
                        entry.Tags.Add(hint);
                    }
                }
            }
        }

        var usedLabels = new HashSet<string>(comparer);
        foreach (var group in entries.GroupBy(e => Render(e.Base, e.Tags), comparer).Where(g => g.Count() == 1))
        {
            usedLabels.Add(group.Key);
        }

        foreach (var group in entries.GroupBy(e => Render(e.Base, e.Tags), comparer).Where(g => g.Count() > 1))
        {
            var variantIndex = 0;
            foreach (var entry in group)
            {
                string candidateTag;
                string candidateLabel;
                do
                {
                    var code = ToAlphabetCode(variantIndex++);
                    candidateTag = L($"variant {code}", $"bản {code}", culture);
                    var nextTags = new List<string>(entry.Tags) { candidateTag };
                    candidateLabel = Render(entry.Base, nextTags);
                }
                while (!usedLabels.Add(candidateLabel));

                entry.Tags.Add(candidateTag);
            }
        }

        var result = new Dictionary<T, string>(ReferenceComparer<T>.Instance);
        foreach (var entry in entries)
        {
            result[entry.Item] = Render(entry.Base, entry.Tags);
        }

        return result;
    }

    private static string ToAlphabetCode(int index)
    {
        var remaining = index;
        var chars = new Stack<char>();
        do
        {
            chars.Push((char)('A' + (remaining % 26)));
            remaining = (remaining / 26) - 1;
        }
        while (remaining >= 0);

        return new string(chars.ToArray());
    }

    private static string FormatFlags(int flags)
    {
        if (flags == 0)
        {
            return L("Walkable", "Đi được");
        }

        var parts = new List<string>(4);
        if ((flags & 0x01) != 0)
        {
            parts.Add(L("Safe", "An toàn"));
        }

        if ((flags & 0x04) != 0)
        {
            parts.Add(L("Blocked", "Cấm đi"));
        }

        if ((flags & 0x08) != 0)
        {
            parts.Add(L("NoGround", "Vực"));
        }

        if ((flags & 0x10) != 0)
        {
            parts.Add(L("Water", "Nước"));
        }

        return parts.Count > 0 ? string.Join("+", parts) : $"0x{flags:X2}";
    }

    private static List<object> ProjectSpawns(GameMapDefinition map) =>
        map.MonsterSpawns.Select(s => (object)new
        {
            id = s.GetId().ToString(),
            monsterNumber = s.MonsterDefinition?.Number ?? 0,
            monsterName = s.MonsterDefinition?.Designation.ToString() ?? string.Empty,
            x1 = (int)s.X1,
            y1 = (int)s.Y1,
            x2 = (int)s.X2,
            y2 = (int)s.Y2,
            quantity = (int)s.Quantity,
            direction = (int)s.Direction,
            spawnTrigger = (int)s.SpawnTrigger,
        }).ToList();

    private static List<object> ProjectEnterGates(GameMapDefinition map) =>
        map.EnterGates.Select(g => (object)new
        {
            id = g.GetId().ToString(),
            number = (int)g.Number,
            levelRequirement = (int)g.LevelRequirement,
            x1 = (int)g.X1,
            y1 = (int)g.Y1,
            x2 = (int)g.X2,
            y2 = (int)g.Y2,
            targetGateId = g.TargetGate?.GetId().ToString(),
            targetGateLabel = g.TargetGate?.ToString() ?? string.Empty,
        }).ToList();

    private static List<object> ProjectExitGates(GameMapDefinition map) =>
        map.ExitGates.Select(g => (object)new
        {
            id = g.GetId().ToString(),
            x1 = (int)g.X1,
            y1 = (int)g.Y1,
            x2 = (int)g.X2,
            y2 = (int)g.Y2,
            direction = (int)g.Direction,
            isSpawnGate = g.IsSpawnGate,
        }).ToList();

    private async Task LoadSelectedMapIntoViewportAsync()
    {
        if (this._selectedMap is null || this._editorHandle is null)
        {
            return;
        }

        var attributes = TerrainFileConverter.GetTileAttributes(this._selectedMap.TerrainData);
        var b64 = Convert.ToBase64String(attributes);
        var spawns = ProjectSpawns(this._selectedMap);
        var enterGates = ProjectEnterGates(this._selectedMap);
        var exitGates = ProjectExitGates(this._selectedMap);

        var info = await this._editorHandle.InvokeAsync<ViewportLoadInfo>(
            "setMap",
            this._selectedMap.Number,
            b64,
            spawns,
            enterGates,
            exitGates).ConfigureAwait(true);

        this._renderModeLabel = info?.Mode == "full-3d-world"
            ? $"{L("Full 3D World", "Thế giới 3D đầy đủ")} ({info.ObjectCount})"
            : L("3D Terrain Grid", "Lưới địa hình 3D");
        this._totalWorldObjects = info?.ObjectCount ?? 0;
        if (info is { Mode: not "full-3d-world" })
        {
            this._statusMessage = L(
                "The 3D files of this map could not be loaded, so only its grid is shown. Wait one minute, then choose the map again.",
                "Không tải được dữ liệu 3D của bản đồ này nên chỉ hiện lưới. Hãy chờ một phút rồi chọn lại bản đồ.");
            this._statusError = true;
            this._statusDetails = [];
        }

        await this.RefreshObjectsListAsync().ConfigureAwait(true);
        this.StateHasChanged();
    }

    private async Task PushEntitiesToViewportAsync()
    {
        if (this._selectedMap is null || this._editorHandle is null)
        {
            return;
        }

        await this._editorHandle.InvokeVoidAsync(
            "updateEntities",
            ProjectSpawns(this._selectedMap),
            ProjectEnterGates(this._selectedMap),
            ProjectExitGates(this._selectedMap)).ConfigureAwait(true);
    }

    private async Task OnMapChangedAsync(ChangeEventArgs args)
    {
        if (Guid.TryParse(args.Value?.ToString(), out var id))
        {
            this._selectedMap = this._maps.FirstOrDefault(m => m.GetId() == id) ?? this._selectedMap;
            this._statusMessage = null;
            await this.LoadSelectedMapIntoViewportAsync().ConfigureAwait(true);
        }
    }

    private async Task SetToolAsync(string tool)
    {
        this._activeTool = tool;
        if (this._editorHandle is not null)
        {
            await this._editorHandle.InvokeVoidAsync("setTool", tool, this._brushRadius).ConfigureAwait(true);
        }
    }

    private async Task OnBrushRadiusChangedAsync(ChangeEventArgs args)
    {
        if (int.TryParse(args.Value?.ToString(), out var val))
        {
            this._brushRadius = Math.Clamp(val, 1, 12);
            if (this._editorHandle is not null)
            {
                await this._editorHandle.InvokeVoidAsync("setTool", this._activeTool, this._brushRadius).ConfigureAwait(true);
            }
        }
    }

    private async Task SetCameraModeAsync(string mode)
    {
        this._cameraMode = mode;
        if (this._editorHandle is not null)
        {
            await this._editorHandle.InvokeVoidAsync("setCameraMode", mode, this._jumpX, this._jumpY).ConfigureAwait(true);
        }
    }

    private async Task FocusCoordinatesAsync()
    {
        if (this._editorHandle is not null)
        {
            await this._editorHandle.InvokeVoidAsync("focusTile", this._jumpX, this._jumpY).ConfigureAwait(true);
        }
    }

    private async Task FocusTileAsync(int x, int y)
    {
        this._jumpX = x;
        this._jumpY = y;
        await this.FocusCoordinatesAsync().ConfigureAwait(true);
    }

    private async Task ToggleOverlayAsync(ChangeEventArgs args)
    {
        this._showOverlay = args.Value is bool b ? b : string.Equals(args.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        await this.SyncOverlayOptionsAsync().ConfigureAwait(true);
    }

    private async Task ToggleSpawnsAsync(ChangeEventArgs args)
    {
        this._showSpawns = args.Value is bool b ? b : string.Equals(args.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        await this.SyncOverlayOptionsAsync().ConfigureAwait(true);
    }

    private async Task ToggleGatesAsync(ChangeEventArgs args)
    {
        this._showGates = args.Value is bool b ? b : string.Equals(args.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        await this.SyncOverlayOptionsAsync().ConfigureAwait(true);
    }

    private async Task SyncOverlayOptionsAsync()
    {
        if (this._editorHandle is not null)
        {
            await this._editorHandle.InvokeVoidAsync("setOverlayOptions", this._showOverlay, 0.52, this._showSpawns, this._showGates).ConfigureAwait(true);
        }
    }

    private async Task UndoAsync()
    {
        if (this._editorHandle is not null)
        {
            await this._editorHandle.InvokeAsync<bool>("undo").ConfigureAwait(true);
        }
    }

    private async Task RedoAsync()
    {
        if (this._editorHandle is not null)
        {
            await this._editorHandle.InvokeAsync<bool>("redo").ConfigureAwait(true);
        }
    }

    private async Task RemoveSpawnAsync(MonsterSpawnArea spawn)
    {
        if (this._selectedMap is null)
        {
            return;
        }

        this._selectedMap.MonsterSpawns.Remove(spawn);
        await this.PushEntitiesToViewportAsync().ConfigureAwait(true);
    }

    private async Task UpdateSpawnCoordAsync(MonsterSpawnArea spawn, int field, ChangeEventArgs args)
    {
        if (!byte.TryParse(args.Value?.ToString(), out var v))
        {
            return;
        }

        switch (field)
        {
            case 1:
                spawn.X1 = v;
                break;
            case 2:
                spawn.Y1 = v;
                break;
            case 3:
                spawn.X2 = v;
                break;
            case 4:
                spawn.Y2 = v;
                break;
        }

        await this.PushEntitiesToViewportAsync().ConfigureAwait(true);
    }

    private void UpdateEnterGateTarget(EnterGate gate, ChangeEventArgs args)
    {
        if (Guid.TryParse(args.Value?.ToString(), out var id))
        {
            gate.TargetGate = this._allExitGates.FirstOrDefault(g => g.GetId() == id);
        }
    }

    private async Task RemoveEnterGateAsync(EnterGate gate)
    {
        this._selectedMap?.EnterGates.Remove(gate);
        await this.PushEntitiesToViewportAsync().ConfigureAwait(true);
    }

    private async Task RemoveExitGateAsync(ExitGate gate)
    {
        this._selectedMap?.ExitGates.Remove(gate);
        this._allExitGates.Remove(gate);
        await this.PushEntitiesToViewportAsync().ConfigureAwait(true);
    }

    private async Task SaveAllAsync()
    {
        if (this._isSaving || this._selectedMap is null || this._context is null || this._editorHandle is null)
        {
            return;
        }

        this._isSaving = true;
        this._statusMessage = null;
        this._statusDetails = [];
        this._statusError = false;
        try
        {
            var b64 = await this._editorHandle.InvokeAsync<string>("getTileFlagsBase64").ConfigureAwait(true);
            var attributes = Convert.FromBase64String(b64);
            this._selectedMap.TerrainData = TerrainFileConverter.ToServerFile(attributes);
            if (!await this._context.SaveChangesAsync().ConfigureAwait(true))
            {
                var selectedId = this._selectedMap.GetId();
                var selectedNumber = this._selectedMap.Number;
                var selectedDiscriminator = this._selectedMap.Discriminator;
                await this.GameConfigurationSource.DiscardChangesAsync().ConfigureAwait(true);
                this._context = await this.GameConfigurationSource.GetContextAsync(this._disposeCts?.Token ?? default).ConfigureAwait(true);
                this._config = await this.GameConfigurationSource.GetOwnerAsync(Guid.Empty, this._disposeCts?.Token ?? default).ConfigureAwait(true);
                this._maps = this._config.Maps.OrderBy(m => m.Number).ThenBy(m => m.Discriminator).ToList();
                this._allExitGates = this._maps.SelectMany(m => m.ExitGates).ToList();
                this._selectedMap = (selectedId != Guid.Empty ? this._maps.FirstOrDefault(m => m.GetId() == selectedId) : null)
                    ?? this._maps.FirstOrDefault(m => m.Number == selectedNumber && m.Discriminator == selectedDiscriminator)
                    ?? this._maps.FirstOrDefault();
                this._statusError = true;
                this._statusMessage = L("Could not save changes to the database.", "Không thể lưu thay đổi vào cơ sở dữ liệu.");
                this.ToastService.ShowError(this._statusMessage);
                return;
            }
            var activeSeason = HNMO.Interfaces.HnmoSeasonInstance.Current;
            var written = new List<string>(this.DataService.WriteClientAttributes(this._selectedMap.Number, attributes, activeSeason));

            var rawObjB64 = await this._editorHandle.InvokeAsync<string?>("getRawObjectsBase64").ConfigureAwait(true);
            if (!string.IsNullOrEmpty(rawObjB64))
            {
                written.AddRange(this.DataService.WriteClientObjects(this._selectedMap.Number, Convert.FromBase64String(rawObjB64), activeSeason));
            }

            var lightJpgB64 = await this._editorHandle.InvokeAsync<string?>("getLightMapJpegBase64", false).ConfigureAwait(true);
            if (!string.IsNullOrEmpty(lightJpgB64))
            {
                written.AddRange(this.DataService.WriteClientLightMap(this._selectedMap.Number, Convert.FromBase64String(lightJpgB64), activeSeason));
            }

            var targetSummary = written.Count > 0
                ? string.Join(", ", written.Select(FolderSeatStatus.DisplayNameOf))
                : L("database only (data directory not present)", "chỉ cơ sở dữ liệu (chưa có thư mục Data)");
            this._statusDetails = this.IsHostComputer && written.Any(FolderSeatStatus.LooksLikeFullPath) ? written : [];
            var mapDisplayName = FormatMapDisplayName(this._selectedMap);
            this._statusMessage = L(
                $"Saved terrain, objects, lights, spawns, and gates for {mapDisplayName} ({targetSummary}).",
                $"Đã lưu địa hình, vật thể 3D, ánh sáng, bãi quái và cổng cho {mapDisplayName} ({targetSummary}).");
            this.ToastService.ShowSuccess(this._statusMessage);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to save map {MapNumber} in WorldEditor", this._selectedMap?.Number);
            this._statusError = true;
            var safe = this.ScrubEditorError(ex.Message);
            this._statusDetails = this.IsHostComputer && !string.Equals(safe, ex.Message, StringComparison.Ordinal) ? [ex.Message] : [];
            this._statusMessage = safe;
            this.ToastService.ShowError(safe);
        }
        finally
        {
            this._isSaving = false;
            this.StateHasChanged();
        }
    }

    private async Task OpenObjectsTabAsync()
    {
        this._activeTab = "objects";
        await this.RefreshObjectsListAsync().ConfigureAwait(true);
    }

    private async Task RefreshObjectsListAsync()
    {
        if (this._editorHandle is null)
        {
            return;
        }

        var page = await this._editorHandle.InvokeAsync<WorldObjectPage?>("getObjects", 0, 60).ConfigureAwait(true);
        if (page is null)
        {
            return;
        }

        this._totalWorldObjects = page.Total;
        this._worldObjects = page.Items;
        this.StateHasChanged();
    }

    private async Task SelectWorldObjectAsync(int index)
    {
        if (this._editorHandle is not null)
        {
            await this._editorHandle.InvokeVoidAsync("selectObject", index).ConfigureAwait(true);
        }
    }

    private async Task ApplyObjectTransformAsync(WorldObjectRow obj)
    {
        if (this._editorHandle is not null)
        {
            await this._editorHandle.InvokeAsync<bool>(
                "updateObjectTransform",
                obj.Index,
                obj.X,
                obj.Y,
                obj.Z,
                obj.AngleX,
                obj.AngleY,
                obj.AngleZ,
                obj.Scale).ConfigureAwait(true);
        }
    }

    private async Task RemoveWorldObjectAsync(int index)
    {
        if (this._editorHandle is null)
        {
            return;
        }

        await this._editorHandle.InvokeAsync<bool>("removeObject", index).ConfigureAwait(true);
        await this.RefreshObjectsListAsync().ConfigureAwait(true);
    }

    private async Task OnLightBrushChangedAsync(ChangeEventArgs args)
    {
        this._lightBrushColor = args.Value?.ToString() ?? "#ffd98c";
        if (this._editorHandle is not null)
        {
            await this._editorHandle.InvokeVoidAsync("setLightBrush", this._lightBrushColor, this._lightBrushIntensity).ConfigureAwait(true);
        }
    }

    private async Task OnLightIntensityChangedAsync(ChangeEventArgs args)
    {
        if (double.TryParse(args.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
        {
            this._lightBrushIntensity = Math.Clamp(val, 0.05, 1.0);
            if (this._editorHandle is not null)
            {
                await this._editorHandle.InvokeVoidAsync("setLightBrush", this._lightBrushColor, this._lightBrushIntensity).ConfigureAwait(true);
            }
        }
    }

    private async Task OnAmbientColorChangedAsync(ChangeEventArgs args)
    {
        this._ambientColor = args.Value?.ToString() ?? "#ffffff";
        if (this._editorHandle is not null)
        {
            await this._editorHandle.InvokeVoidAsync("setAmbientLight", this._ambientColor, this._ambientIntensity).ConfigureAwait(true);
        }
    }

    private async Task OnAmbientIntensityChangedAsync(ChangeEventArgs args)
    {
        if (double.TryParse(args.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
        {
            this._ambientIntensity = Math.Clamp(val, 0.2, 2.5);
            if (this._editorHandle is not null)
            {
                await this._editorHandle.InvokeVoidAsync("setAmbientLight", this._ambientColor, this._ambientIntensity).ConfigureAwait(true);
            }
        }
    }

    private async Task RegenerateMinimapAsync()
    {
        if (this._isSaving || this._selectedMap is null || this._editorHandle is null)
        {
            return;
        }

        this._isSaving = true;
        this._statusError = false;
        this._statusDetails = [];
        try
        {
            var capture = await this._editorHandle.InvokeAsync<MinimapCaptureResult>("captureMinimapRgba", 256).ConfigureAwait(true);
            var rgba = Convert.FromBase64String(capture.RgbaBase64);
            var written = this.DataService.WriteClientMinimap(this._selectedMap.Number, rgba, capture.Width, capture.Height);
            this._minimapPreviewUrl = capture.PreviewDataUrl;
            this._activeTab = "lights";
            this._statusDetails = this.IsHostComputer && written.Any(FolderSeatStatus.LooksLikeFullPath) ? written : [];
            var names = string.Join(", ", written.Select(FolderSeatStatus.DisplayNameOf));
            this._statusMessage = L(
                $"Regenerated minimap ({capture.Width}x{capture.Height}): {names}",
                $"Đã tạo lại minimap ({capture.Width}x{capture.Height}): {names}");
            this.ToastService.ShowSuccess(this._statusMessage);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to regenerate minimap");
            this._statusError = true;
            var safe = this.ScrubEditorError(ex.Message);
            this._statusDetails = this.IsHostComputer && !string.Equals(safe, ex.Message, StringComparison.Ordinal) ? [ex.Message] : [];
            this._statusMessage = safe;
            this.ToastService.ShowError(safe);
        }
        finally
        {
            this._isSaving = false;
            this.StateHasChanged();
        }
    }

    private Task RebuildPackAsync()
    {
        if (this._selectedMap is null)
        {
            return Task.CompletedTask;
        }

        this._statusError = false;
        this._statusDetails = [];
        try
        {
            var (packPath, entryCount) = this.DataService.RebuildWorldPack(this._selectedMap.Number, HNMO.Interfaces.HnmoSeasonInstance.Current);
            var isOverlay = packPath.Contains("editor-overlay", StringComparison.OrdinalIgnoreCase);
            var packName = FolderSeatStatus.DisplayNameOf(packPath);
            this._statusDetails = this.IsHostComputer && FolderSeatStatus.LooksLikeFullPath(packPath) ? [packPath] : [];
            this._statusMessage = isOverlay
                ? L(
                    $"Saved {entryCount} files to the live web overlay — the web game shows it now; the installed desktop game does not yet.",
                    $"Đã lưu {entryCount} tệp vào lớp phủ web trực tiếp — game trên web hiển thị ngay; bản cài đặt trên máy tính chưa hiển thị.")
                : L(
                    $"Rebuilt .hpk map pack: {packName} ({entryCount} entries).",
                    $"Đã đóng gói lại .hpk bản đồ: {packName} ({entryCount} tệp).");
            this.ToastService.ShowSuccess(this._statusMessage);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to rebuild world pack");
            this._statusError = true;
            var safe = this.ScrubEditorError(ex.Message);
            this._statusDetails = this.IsHostComputer && !string.Equals(safe, ex.Message, StringComparison.Ordinal) ? [ex.Message] : [];
            this._statusMessage = safe;
            this.ToastService.ShowError(safe);
        }

        this.StateHasChanged();
        return Task.CompletedTask;
    }

    private string ScrubEditorError(string message)
    {
        var (serverDir, webDir) = this.DataService.GetResolvedDirectories();
        return FolderSeatStatus.ScrubPaths(message, serverDir, webDir);
    }

    private sealed class ReferenceComparer<T> : IEqualityComparer<T>
        where T : class
    {
        public static ReferenceComparer<T> Instance { get; } = new();

        public bool Equals(T? x, T? y) => ReferenceEquals(x, y);

        public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
    }

    internal sealed class ViewportLoadInfo
    {
        public string Mode { get; set; } = string.Empty;

        public int ObjectCount { get; set; }
    }

    private sealed class WorldObjectPage
    {
        public int Total { get; set; }

        public List<WorldObjectRow> Items { get; set; } = new();
    }

    private sealed class WorldObjectRow
    {
        public int Index { get; set; }

        public int Type { get; set; }

        public double X { get; set; }

        public double Y { get; set; }

        public double Z { get; set; }

        public double AngleX { get; set; }

        public double AngleY { get; set; }

        public double AngleZ { get; set; }

        public double Scale { get; set; }
    }

    private sealed class MinimapCaptureResult
    {
        public int Width { get; set; }

        public int Height { get; set; }

        public string RgbaBase64 { get; set; } = string.Empty;

        public string PreviewDataUrl { get; set; } = string.Empty;
    }

    internal static string FormatSpawnTrigger(SpawnTrigger trigger, CultureInfo? culture = null)
    {
        var vi = (culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        return trigger switch
        {
            SpawnTrigger.Automatic => vi ? "Tự động hồi sinh" : "Automatic respawn",
            SpawnTrigger.AutomaticDuringEvent => vi ? "Tự động trong sự kiện" : "Automatic during event",
            SpawnTrigger.OnceAtEventStart => vi ? "Một lần khi mở sự kiện" : "Once at event start",
            SpawnTrigger.AutomaticDuringWave => vi ? "Tự động theo đợt" : "Automatic during wave",
            SpawnTrigger.OnceAtWaveStart => vi ? "Một lần khi mở đợt" : "Once at wave start",
            SpawnTrigger.ManuallyForEvent => vi ? "Điều khiển bởi sự kiện" : "Controlled by event",
            SpawnTrigger.Wandering => vi ? "Di chuyển giữa các bản đồ" : "Wandering between maps",
            _ => trigger.ToString(),
        };
    }

    internal static string FormatDirection(Direction direction, CultureInfo? culture = null)
    {
        var vi = (culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        return direction switch
        {
            Direction.Undefined => vi ? "Chưa xác định" : "Undefined",
            Direction.West => vi ? "Tây" : "West",
            Direction.SouthWest => vi ? "Tây Nam" : "South-West",
            Direction.South => vi ? "Nam" : "South",
            Direction.SouthEast => vi ? "Đông Nam" : "South-East",
            Direction.East => vi ? "Đông" : "East",
            Direction.NorthEast => vi ? "Đông Bắc" : "North-East",
            Direction.North => vi ? "Bắc" : "North",
            Direction.NorthWest => vi ? "Tây Bắc" : "North-West",
            _ => direction.ToString(),
        };
    }
}
