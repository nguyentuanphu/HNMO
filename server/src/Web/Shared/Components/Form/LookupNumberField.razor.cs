// <copyright file="LookupNumberField.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Properties;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

/// <summary>
/// The lookup for settings which store the number of an item, NPC, monster, map or skill. The host sees the picture and
/// the name and chooses from what this season has; the stored numbers keep their format. A number this season doesn't
/// know is shown as unknown and stays as it is until the host chooses something else.
/// </summary>
public partial class LookupNumberField
{
    private const int PageSize = 60;

    private readonly string _id = "lookup-number-" + Guid.NewGuid().ToString("N");
    private GameConfiguration? _configuration;
    private GameObjectChoice? _current;
    private (GamePictureKind Kind, int Group, int Number)? _currentKey;
    private List<GameObjectChoice> _all = [];
    private List<GameObjectChoice> _matches = [];
    private ElementReference _searchInput;
    private string _search = string.Empty;
    private int? _category;
    private int _shown = PageSize;
    private int _typedGroup;
    private int _typedNumber;
    private bool _isLoaded;
    private bool _isOpen;
    private bool _focusSearch;

    /// <summary>Gets or sets the kind of thing the number stands for.</summary>
    [Parameter]
    public GamePictureKind Kind { get; set; }

    /// <summary>Gets or sets the label.</summary>
    [Parameter]
    public string? Label { get; set; }

    /// <summary>Gets or sets the explanation of the label.</summary>
    [Parameter]
    public string? Hint { get; set; }

    /// <summary>Gets or sets the element id.</summary>
    [Parameter]
    public string? Id { get; set; }

    /// <summary>Gets or sets the stored number.</summary>
    [Parameter]
    public int Number { get; set; }

    /// <summary>Gets or sets the callback for a new number.</summary>
    [Parameter]
    public EventCallback<int> NumberChanged { get; set; }

    /// <summary>Gets or sets the stored item group; only for items.</summary>
    [Parameter]
    public int Group { get; set; }

    /// <summary>Gets or sets the callback for a new item group.</summary>
    [Parameter]
    public EventCallback<int> GroupChanged { get; set; }

    /// <summary>Gets or sets the number with a meaning of its own, such as 0 for "any monster".</summary>
    [Parameter]
    public int? SpecialNumber { get; set; }

    /// <summary>Gets or sets the words for <see cref="SpecialNumber"/>.</summary>
    [Parameter]
    public string SpecialText { get; set; } = string.Empty;

    /// <summary>Gets or sets the text of a button which only opens the choice, to add something to a list.</summary>
    [Parameter]
    public string? ButtonText { get; set; }

    /// <summary>Gets or sets a further filter, for example only what a character class can wear.</summary>
    [Parameter]
    public Func<GameObjectChoice, bool>? Filter { get; set; }

    /// <summary>Gets or sets the callback with everything about the choice, to add it to a list.</summary>
    [Parameter]
    public EventCallback<GameObjectChoice> Chosen { get; set; }

    /// <summary>Gets or sets the size of the picture.</summary>
    [Parameter]
    public int PictureSize { get; set; } = 48;

    /// <summary>Gets or sets a value indicating whether the value can't be changed.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Gets or sets a callback for after a choice.</summary>
    [Parameter]
    public EventCallback Changed { get; set; }

    [Inject]
    private IDataSource<GameConfiguration> ConfigurationSource { get; set; } = null!;

    private static bool IsVi => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";

    private bool IsSpecial => this.SpecialNumber is { } special && this.Number == special;

    private bool HasCategories => this.Kind == GamePictureKind.Item;

    /// <summary>Gets a value indicating whether there are only numbers: the Shared Host has no game data to take names from.</summary>
    private bool IsByNumber => this._isLoaded && this._configuration is null;

    private string? ValueHint => this.IsSpecial
        ? this.Hint ?? this.DialogTitle
        : this.Kind == GamePictureKind.Item
            ? string.Format(CultureInfo.InvariantCulture, L("Item group {0}, number {1}", "Nhóm {0}, số {1}"), this.Group, this.Number)
            : string.Format(CultureInfo.InvariantCulture, L("Number {0}", "Số {0}"), this.Number);

    private string DialogTitle => this.Kind switch
    {
        GamePictureKind.Item => L("Choose an item", "Chọn vật phẩm"),
        GamePictureKind.Npc => L("Choose an NPC", "Chọn NPC"),
        GamePictureKind.Monster => L("Choose a monster", "Chọn quái vật"),
        GamePictureKind.Map => L("Choose a map", "Chọn bản đồ"),
        _ => L("Choose a skill", "Chọn kỹ năng"),
    };

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        this._configuration ??= await this.ConfigurationSource.GetOwnerUnlessSharedHostAsync().ConfigureAwait(true);
        this._isLoaded = true;
        var key = (this.Kind, this.Group, this.Number);
        if (this._currentKey != key)
        {
            this._currentKey = key;
            this._current = this._configuration is null ? null : GameObjectChoice.Find(this._configuration, this.Kind, this.Group, this.Number);
        }
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (this._focusSearch)
        {
            this._focusSearch = false;
            await this._searchInput.FocusAsync().ConfigureAwait(true);
        }
    }

    private static string L(string en, string vi) => IsVi ? vi : en;

    /// <summary>Gets the name of an item group, for example "Potions".</summary>
    /// <param name="group">The group.</param>
    /// <returns>The name.</returns>
    public static string CategoryName(int group) =>
        Resources.ResourceManager.GetString("ItemPickerGroup" + group.ToString(CultureInfo.InvariantCulture), CultureInfo.CurrentUICulture) ?? group.ToString(CultureInfo.InvariantCulture);

    private string ChoiceHint(GameObjectChoice choice) => this.HasCategories
        ? $"{choice.DisplayName} ({choice.Group}:{choice.Number})"
        : $"{choice.DisplayName} ({choice.Number})";

    private bool IsCurrent(GameObjectChoice choice) => !this.IsSpecial && choice.Group == (this.HasCategories ? this.Group : 0) && choice.Number == this.Number;

    private async Task OpenAsync()
    {
        this._configuration = await this.ConfigurationSource.GetOwnerUnlessSharedHostAsync().ConfigureAwait(true);
        if (this._configuration is null)
        {
            (this._typedGroup, this._typedNumber) = (this.Group, Math.Max(0, this.Number));
            this._isOpen = true;
            return;
        }

        this._all = GameObjectChoice.GetAll(this._configuration, this.Kind);
        if (this.Filter is { } filter)
        {
            this._all = this._all.Where(filter).ToList();
        }

        this._search = string.Empty;
        this._category = null;
        this._isOpen = true;
        this._focusSearch = true;
        this.ApplyFilter();
    }

    private void Close() => this._isOpen = false;

    private void OnKeyDown(KeyboardEventArgs args)
    {
        if (args.Key == "Escape")
        {
            this.Close();
        }
    }

    private void SearchChanged(ChangeEventArgs args)
    {
        this._search = args.Value?.ToString() ?? string.Empty;
        this.ApplyFilter();
    }

    private void ShowCategory(int group)
    {
        this._category = group;
        this.ApplyFilter();
    }

    private void ShowCategories()
    {
        this._category = null;
        this.ApplyFilter();
    }

    private void ApplyFilter()
    {
        this._shown = PageSize;
        this._matches = this._all
            .Where(choice => this._category is null || choice.Group == this._category)
            .Where(choice => NameSearch.Matches(choice.Name, this._search))
            .ToList();
    }

    private Task ChooseTypedAsync() => this._typedGroup is < 0 or > 15 || this._typedNumber is < 0 or > 511
        ? Task.CompletedTask
        : this.ChooseAsync(new GameObjectChoice(this.Kind, this.HasCategories ? this._typedGroup : 0, this._typedNumber, default, string.Empty, true));

    private Task ChooseSpecialAsync() => this.StoreAsync(this.Group, this.SpecialNumber!.Value);

    private async Task ChooseAsync(GameObjectChoice choice)
    {
        await this.StoreAsync(choice.Group, choice.Number).ConfigureAwait(true);
        await this.Chosen.InvokeAsync(choice).ConfigureAwait(true);
    }

    private async Task StoreAsync(int group, int number)
    {
        this._isOpen = false;
        if (this.HasCategories && group != this.Group)
        {
            await this.GroupChanged.InvokeAsync(group).ConfigureAwait(true);
        }

        await this.NumberChanged.InvokeAsync(number).ConfigureAwait(true);
        await this.Changed.InvokeAsync().ConfigureAwait(true);
    }
}
