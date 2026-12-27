// <copyright file="MapPlaceField.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.EasyForm;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

/// <summary>
/// The field for a place on a map. The host sees the place in words with a small part of the map and chooses it on the
/// picture of the map, which is made of the game's own terrain. Places where nobody can stand can't be chosen. A stored
/// place which is blocked, or on a map this season doesn't have, stays as it is until the host chooses another.
/// </summary>
public partial class MapPlaceField : IAsyncDisposable
{
    private const int MapSize = 256;
    private const int MaximumZoom = 4;
    private const int PartSize = 56;
    private const double PartScale = 1.75;
    private const int NearSteps = 5;

    private static readonly string ModulePath =
        $"./_content/{typeof(MapPlaceField).Assembly.GetName().Name}/Components/EasyForm/{nameof(MapPlaceField)}.razor.js";

    private readonly string _id = "map-place-" + Guid.NewGuid().ToString("N");
    private readonly List<(GameMapDefinition Map, MapPlaceTerrain Terrain)> _terrains = [];
    private GameMapDefinition? _map;
    private MapPlaceTerrain? _terrain;
    private List<MapPlaceMark> _marks = [];
    private IJSObjectReference? _module;
    private ElementReference _button;
    private ElementReference _dialog;
    private ElementReference _mapElement;
    private ElementReference _markElement;
    private (byte X, byte Y) _first;
    private (byte X, byte Y) _second;
    private bool _isSecond;
    private string? _note;
    private int _zoom = 1;
    private bool _isLoaded;
    private bool _isOpen;
    private bool _hasOpened;
    private bool _hasClosed;
    private bool _showMark;

    /// <summary>Gets or sets the id. The number fields in the map's window have it as prefix ("-x", "-y", and "-x2", "-y2" for an area).</summary>
    [Parameter]
    public string? Id { get; set; }

    /// <summary>Gets or sets the label.</summary>
    [Parameter]
    public string? Label { get; set; }

    /// <summary>Gets or sets the explanation.</summary>
    [Parameter]
    public string? Hint { get; set; }

    /// <summary>Gets or sets the number of the map; below 0 for any map.</summary>
    [Parameter]
    public int MapNumber { get; set; }

    /// <summary>Gets or sets the numbers of further maps on which the same place is used. It must be free there, too.</summary>
    [Parameter]
    public IReadOnlyList<int>? OtherMapNumbers { get; set; }

    /// <summary>Gets or sets the first number of the stored place.</summary>
    [Parameter]
    public byte X { get; set; }

    /// <summary>Gets or sets the second number of the stored place.</summary>
    [Parameter]
    public byte Y { get; set; }

    /// <summary>Gets or sets the first number of the area's other corner.</summary>
    [Parameter]
    public byte X2 { get; set; }

    /// <summary>Gets or sets the second number of the area's other corner.</summary>
    [Parameter]
    public byte Y2 { get; set; }

    /// <summary>Gets or sets a value indicating whether an area is chosen instead of a single place.</summary>
    [Parameter]
    public bool IsArea { get; set; }

    /// <summary>Gets or sets a value indicating whether a place in the safe zone can be chosen.</summary>
    [Parameter]
    public bool AllowSafeZone { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether blocked fields can be chosen, for a place where nobody has to stand, such as the middle of a zone.</summary>
    [Parameter]
    public bool AllowBlocked { get; set; }

    /// <summary>Gets or sets the words for no certain place; without them a place is always needed.</summary>
    [Parameter]
    public string? EmptyText { get; set; }

    /// <summary>Gets or sets a value indicating whether no certain place is stored.</summary>
    [Parameter]
    public bool IsEmpty { get; set; }

    /// <summary>Gets or sets the text of a button which only opens the map, to add a place to a list.</summary>
    [Parameter]
    public string? ButtonText { get; set; }

    /// <summary>Gets or sets the callback for a chosen place. The corners of an area come with the smaller numbers first.</summary>
    [Parameter]
    public EventCallback<MapPlace> Chosen { get; set; }

    /// <summary>Gets or sets the callback for the choice of no certain place.</summary>
    [Parameter]
    public EventCallback Cleared { get; set; }

    [Inject]
    private IDataSource<GameConfiguration> ConfigurationSource { get; set; } = null!;

    [Inject]
    private IJSRuntime JsRuntime { get; set; } = null!;

    private bool IsAdding => !string.IsNullOrEmpty(this.ButtonText);

    private MapPlace Stored => this.IsArea ? new MapPlace(this.X, this.Y, this.X2, this.Y2).Sorted : new MapPlace(this.X, this.Y);

    private MapPlace Draft => this.IsArea ? new MapPlace(this._first.X, this._first.Y, this._second.X, this._second.Y).Sorted : new MapPlace(this._first.X, this._first.Y);

    private (byte X, byte Y) Current => this._isSecond ? this._second : this._first;

    private string DialogTitle => this.IsArea ? L("Choose an area on the map", "Chọn vùng trên bản đồ") : L("Choose a place on the map", "Chọn vị trí trên bản đồ");

    private string MapHelp => L("Map. Arrow keys move the mark by one field, with Shift by ten. Enter chooses, Escape closes.", "Bản đồ. Phím mũi tên dời dấu một ô, giữ Shift dời mười ô. Enter để chọn, Escape để đóng.");

    private string MapName => this._map is { } map
        ? MapPlaceMark.Text(map.Name)
        : !this._isLoaded
            ? L("Loading...", "Đang tải...")
            : this.MapNumber < 0 ? L("Any map", "Bản đồ bất kỳ") : L("Unknown in this season", "Không có trong season này");

    private string ValueText => this.IsEmpty ? this.EmptyText ?? string.Empty : $"{this.MapName}, {Words(this.Stored)}";

    private string? Warning
    {
        get
        {
            if (!this._isLoaded || this.IsEmpty)
            {
                return null;
            }

            var reason = this._map is null && this.MapNumber >= 0
                ? L("This season doesn't have this map.", "Season này không có bản đồ này.")
                : this.Problem(this.Stored);
            return reason is null ? null : $"{reason} {L("The saved place stays until you choose another.", "Vị trí đã lưu được giữ đến khi bạn chọn vị trí khác.")}";
        }
    }

    private string StatusText
    {
        get
        {
            var (x, y) = this.Current;
            var parts = new List<string> { $"{this.MapName}, {Words(this.Draft)}." };
            if (this._terrain is { } terrain)
            {
                parts.Add(terrain.GetState(x, y) switch
                {
                    MapFieldState.Free => L("Free.", "Trống."),
                    MapFieldState.SafeZone => L("Safe zone.", "Vùng an toàn."),
                    _ => L("Blocked.", "Bị chặn."),
                });
            }

            if (this._marks.Select(mark => (mark.Name, Steps: mark.Place.StepsFrom(x, y))).Where(near => near.Steps <= NearSteps).OrderBy(near => near.Steps).FirstOrDefault().Name is { } name)
            {
                parts.Add(string.Format(L("Near: {0}.", "Gần: {0}."), name));
            }

            return string.Join(' ', parts);
        }
    }

    private string PartStyle => this.IsArea
        ? $"width:{PartSize}px;top:0;left:0"
        : string.Create(CultureInfo.InvariantCulture, $"width:{MapSize * PartScale}px;top:{(PartSize / 2) - ((this.X + 0.5) * PartScale)}px;left:{(PartSize / 2) - ((this.Y + 0.5) * PartScale)}px");

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (this._module is { } module)
        {
            this._module = null;
            try
            {
                await module.DisposeAsync().ConfigureAwait(false);
            }
            catch (JSDisconnectedException)
            {
                // The page is closed already.
            }
        }
    }

    /// <inheritdoc />
    protected override Task OnParametersSetAsync() => this.LoadMapAsync();

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try
        {
            if (this._hasOpened)
            {
                this._hasOpened = false;
                this._module ??= await this.JsRuntime.InvokeAsync<IJSObjectReference>("import", ModulePath).ConfigureAwait(true);
                if (this._isOpen)
                {
                    await this._module.InvokeVoidAsync("keepKeys", this._dialog).ConfigureAwait(true);
                    await (this._terrain is null ? this._dialog : this._mapElement).FocusAsync(true).ConfigureAwait(true);
                }
            }

            if (this._showMark)
            {
                this._showMark = false;
                if (this._isOpen && this._terrain is not null && this._module is { } module)
                {
                    await module.InvokeVoidAsync("showMark", this._markElement).ConfigureAwait(true);
                }
            }

            if (this._hasClosed)
            {
                this._hasClosed = false;
                await this._button.FocusAsync(true).ConfigureAwait(true);
            }
        }
        catch (JSDisconnectedException)
        {
            // The page is closed already.
        }
    }

    private static string L(string en, string vi) => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi" ? vi : en;

    private static bool IsPoint(MapPlace place) => place.X == place.X2 && place.Y == place.Y2;

    private static string Words(MapPlace place) => place == MapPlace.WholeMap
        ? L("the whole map", "cả bản đồ")
        : IsPoint(place)
            ? string.Create(CultureInfo.InvariantCulture, $"{place.X} / {place.Y}")
            : string.Create(CultureInfo.InvariantCulture, $"{place.X} / {place.Y} – {place.X2} / {place.Y2}");

    private static string Percent(double fields) => string.Create(CultureInfo.InvariantCulture, $"{fields * 100 / MapSize:0.###}%");

    private static string PointStyle(byte x, byte y) => $"top:{Percent(x + 0.5)};left:{Percent(y + 0.5)}";

    private static string AreaStyle(MapPlace place) => $"top:{Percent(place.X)};left:{Percent(place.Y)};height:{Percent(place.X2 - place.X + 1)};width:{Percent(place.Y2 - place.Y + 1)}";

    private static string MarkStyle(MapPlace place) => IsPoint(place) ? PointStyle(place.X, place.Y) : AreaStyle(place);

    private static string Reason(MapFieldState state) => state switch
    {
        MapFieldState.Water => L("There is water here, nobody can stand on it.", "Chỗ này là nước, không ai đứng được."),
        MapFieldState.NoGround => L("There is no ground here, nobody can stand on it.", "Chỗ này không có mặt đất, không ai đứng được."),
        MapFieldState.SafeZone => L("This is the safe zone, where nobody can fight.", "Đây là vùng an toàn, không ai đánh nhau được."),
        _ => L("There is a wall here, nobody can stand on it.", "Chỗ này là tường, không ai đứng được."),
    };

    private async Task LoadMapAsync()
    {
        var configuration = await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true);
        this._isLoaded = true;
        this._map = FindMap(this.MapNumber);
        this._terrain = MapPlaceTerrain.Of(this._map);
        this._terrains.Clear();
        foreach (var number in (this.OtherMapNumbers ?? []).Prepend(this.MapNumber).Distinct())
        {
            if (FindMap(number) is { } map && MapPlaceTerrain.Of(map) is { } terrain)
            {
                this._terrains.Add((map, terrain));
            }
        }

        // The same map as the game takes when a number is there several times.
        GameMapDefinition? FindMap(int number) => configuration.Maps.Where(map => map.Number == number).OrderBy(map => map.Discriminator).FirstOrDefault();
    }

    /// <summary>Says why a place can't be used.</summary>
    /// <param name="place">The place.</param>
    /// <returns>The reason; <see langword="null"/> when it can be used, or when the terrain isn't known.</returns>
    private string? Problem(MapPlace place)
    {
        if (this.AllowBlocked)
        {
            return null;
        }

        foreach (var (map, terrain) in this._terrains)
        {
            string? reason = null;
            if (this.IsArea)
            {
                if (!terrain.HasAllowedField(place, this.AllowSafeZone))
                {
                    reason = this.AllowSafeZone
                        ? L("Nobody can stand anywhere in this area.", "Không ai đứng được ở bất kỳ đâu trong vùng này.")
                        : L("This area has no free place outside the safe zone.", "Vùng này không có chỗ trống nào ngoài vùng an toàn.");
                }
            }
            else if (!terrain.IsAllowed(place.X, place.Y, this.AllowSafeZone))
            {
                reason = Reason(terrain.GetState(place.X, place.Y));
            }

            if (reason is not null)
            {
                return this._terrains.Count > 1 ? $"{MapPlaceMark.Text(map.Name)}: {reason}" : reason;
            }
        }

        return null;
    }

    private string NumberId(string axis, bool isSecond) => $"{this.Id ?? this._id}-{axis}{(isSecond ? "2" : null)}";

    private string NumberLabel(string axis, bool isSecond) => this.IsArea ? $"{axis} {(isSecond ? 2 : 1)}" : axis;

    private async Task OpenAsync()
    {
        await this.LoadMapAsync().ConfigureAwait(true);
        this._marks = this._map is { } map ? MapPlaceMark.GetAll(map) : [];
        this._first = this.IsEmpty || this.IsAdding ? ((byte)128, (byte)128) : (this.X, this.Y);
        this._second = this.IsArea ? (this.X2, this.Y2) : this._first;
        this._isSecond = false;
        this._note = null;
        this._zoom = 1;
        this._isOpen = true;
        this._hasOpened = true;
    }

    private void Close()
    {
        this._isOpen = false;
        this._hasClosed = true;
    }

    private void DialogKeyDown(KeyboardEventArgs args)
    {
        if (args.Key == "Escape")
        {
            this.Close();
        }
    }

    private async Task MapKeyDownAsync(KeyboardEventArgs args)
    {
        var step = args.ShiftKey ? 10 : 1;
        switch (args.Key)
        {
            case "ArrowUp":
                this.MoveMark(-step, 0);
                break;
            case "ArrowDown":
                this.MoveMark(step, 0);
                break;
            case "ArrowLeft":
                this.MoveMark(0, -step);
                break;
            case "ArrowRight":
                this.MoveMark(0, step);
                break;
            case "Enter" or " ":
                await this.TakeAsync().ConfigureAwait(true);
                break;
            default:
                // Other keys do nothing.
                break;
        }
    }

    private void MoveMark(int x, int y)
    {
        var (currentX, currentY) = this.Current;
        this.SetCorner(this._isSecond, (byte)Math.Clamp(currentX + x, 0, MapSize - 1), (byte)Math.Clamp(currentY + y, 0, MapSize - 1));
        this._note = null;
    }

    private void SetCorner(bool isSecond, byte x, byte y)
    {
        if (isSecond)
        {
            this._second = (x, y);
        }
        else
        {
            this._first = (x, y);
        }

        this._showMark = true;
    }

    private async Task MapClickedAsync(MouseEventArgs args)
    {
        if (this._module is not { } module
            || await module.InvokeAsync<int[]?>("fieldAt", this._mapElement, args.ClientX, args.ClientY).ConfigureAwait(true) is not { Length: 2 } field)
        {
            return;
        }

        var (x, y) = ((byte)Math.Clamp(field[0], 0, MapSize - 1), (byte)Math.Clamp(field[1], 0, MapSize - 1));
        if (this.IsArea)
        {
            // A corner itself can be blocked: only the area needs a free place.
            this.SetCorner(this._isSecond, x, y);
            this._isSecond = !this._isSecond;
            await this.StoreAsync(this.Draft).ConfigureAwait(true);
            return;
        }

        var place = new MapPlace(x, y);
        if (this.Problem(place) is { } problem)
        {
            this._note = string.Format(L("{0} can't be chosen. {1}", "Không chọn được {0}. {1}"), Words(place), problem);
            return;
        }

        this.SetCorner(false, x, y);
        if (await this.StoreAsync(place).ConfigureAwait(true) && this.IsAdding)
        {
            this.Close();
        }
    }

    private async Task NumberChangedAsync(ChangeEventArgs args, bool isSecond, bool isX)
    {
        if (!int.TryParse(args.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            return;
        }

        var value = (byte)Math.Clamp(number, 0, MapSize - 1);
        var (x, y) = isSecond ? this._second : this._first;
        this._isSecond = isSecond;
        this.SetCorner(isSecond, isX ? value : x, isX ? y : value);
        if (this.IsAdding)
        {
            // A new place is only added when both numbers are there and the host takes it.
            this._note = null;
            return;
        }

        await this.StoreAsync(this.Draft).ConfigureAwait(true);
    }

    private async Task TakeAsync()
    {
        var isUnchanged = !this.IsAdding && !this.IsEmpty && this.Draft == this.Stored;
        if (isUnchanged || await this.StoreAsync(this.Draft).ConfigureAwait(true))
        {
            this.Close();
        }
    }

    private async Task TakeWholeMapAsync()
    {
        this._first = (MapPlace.WholeMap.X, MapPlace.WholeMap.Y);
        this._second = (MapPlace.WholeMap.X2, MapPlace.WholeMap.Y2);
        await this.TakeAsync().ConfigureAwait(true);
    }

    private async Task TakeNoPlaceAsync()
    {
        await this.Cleared.InvokeAsync().ConfigureAwait(true);
        this.Close();
    }

    private async Task<bool> StoreAsync(MapPlace place)
    {
        this._note = this.Problem(place);
        if (this._note is not null)
        {
            return false;
        }

        await this.Chosen.InvokeAsync(place).ConfigureAwait(true);
        return true;
    }

    private void Zoom(int zoom)
    {
        this._zoom = Math.Clamp(zoom, 1, MaximumZoom);
        this._showMark = true;
    }
}
