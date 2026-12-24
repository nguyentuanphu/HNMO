// <copyright file="ItemViewModel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.ItemEdit;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Persistence;
using Nito.Disposables.Internals;

/// <summary>
/// The view model for an <see cref="Item"/>.
/// </summary>
public class ItemViewModel : INotifyPropertyChanged
{
    private readonly IContext _persistenceContext;

    /// <summary>
    /// Initializes a new instance of the <see cref="ItemViewModel"/> class.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="persistenceContext">The persistence context.</param>
    public ItemViewModel(Item item, IContext persistenceContext)
    {
        this._persistenceContext = persistenceContext ?? throw new ArgumentNullException(nameof(persistenceContext));
        this.Item = item ?? throw new ArgumentNullException(nameof(item));
        var excellentOptions = new ItemOptionList(ItemOptionTypes.Excellent, item, persistenceContext);
        var wingOptions = new ItemOptionList(ItemOptionTypes.Wing, item, persistenceContext);
        this.Sockets = new List<SocketViewModel>(
            Enumerable.Range(0, this.Definition?.MaximumSockets ?? 0)
                .Select(i =>
                {
                    var socket = new SocketViewModel(item, this._persistenceContext, i, this.PossibleSocketOptions);
                    socket.OptionChanged += this.OnSocketOptionChanged;
                    return socket;
                }));

        excellentOptions.ListChanged += (_, _) => this.OnPropertyChanged(nameof(this.ExcellentOptions));
        wingOptions.ListChanged += (_, _) => this.OnPropertyChanged(nameof(this.WingOptions));

        this.ExcellentOptions = excellentOptions;
        this.WingOptions = wingOptions;
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Gets the item.
    /// </summary>
    public Item Item { get; }

    /// <summary>
    /// Gets or sets the item slot.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_ItemSlot), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public byte ItemSlot
    {
        get => this.Item.ItemSlot;
        set
        {
            if (value == this.Item.ItemSlot)
            {
                return;
            }

            this.Item.ItemSlot = value;
            this.OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets the definition.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_Definition), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public ItemDefinition? Definition => this.Item.Definition;

    /// <summary>
    /// Gets or sets the level.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_Level), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public byte Level
    {
        get => this.Item.Level;
        set
        {
            if (this.Item.Level == value)
            {
                return;
            }

            if (value > this.Definition?.MaximumItemLevel)
            {
                return;
            }

            this.Item.Level = value;
            this.OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets the amount for items which are not wearable.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_Amount), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public byte Amount
    {
        get => (byte)this.Durability;
        set => this.Durability = value;
    }

    /// <summary>
    /// Gets or sets the durability.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_Durability), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public double Durability
    {
        get => this.Item.Durability;
        set
        {
            if (Math.Abs(this.Item.Durability - value) < 0.0001)
            {
                return;
            }

            var maxDurability = this.Item.IsStackable() ? this.Definition?.Durability ?? 0 : this.Item.GetMaximumDurabilityOfOnePiece();

            this.Item.Durability = Math.Min(value, maxDurability);
            this.OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether this item has skill.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_HasSkill), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public bool HasSkill
    {
        get => this.Item.HasSkill;
        set
        {
            if (this.Item.HasSkill == value)
            {
                return;
            }

            this.Item.HasSkill = value;
            this.OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets a value indicating whether this item has luck.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_HasLuck), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public bool HasLuck => this.Item.ItemOptions.Any(io => io.ItemOption?.OptionType == ItemOptionTypes.Luck);

    /// <summary>
    /// Gets a value indicating whether this item has guardian option.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_HasGuardianOption), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public bool HasGuardianOption => this.Item.ItemOptions.Any(io => io.ItemOption?.OptionType == ItemOptionTypes.GuardianOption);

    /// <summary>
    /// Gets the possible luck option.
    /// </summary>
    public IncreasableItemOption? PossibleLuckOption
    {
        get
        {
            return this.Definition?.PossibleItemOptions
                .SelectMany(p => p.PossibleOptions)
                .FirstOrDefault(o => o.OptionType == ItemOptionTypes.Luck);
        }
    }

    /// <summary>
    /// Gets the normal option link, if available.
    /// </summary>
    public ItemOptionLink? NormalOptionLink => this.Item.ItemOptions.FirstOrDefault(io => io.ItemOption?.OptionType == ItemOptionTypes.Option);

    /// <summary>
    /// Gets the normal option, if assigned.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_NormalOption), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public IncreasableItemOption? NormalOption => this.NormalOptionLink?.ItemOption;

    /// <summary>
    /// Gets the harmony option link, if available.
    /// </summary>
    public ItemOptionLink? HarmonyOptionLink => this.Item.ItemOptions.FirstOrDefault(io => io.ItemOption?.OptionType == ItemOptionTypes.HarmonyOption);

    /// <summary>
    /// Gets the harmony option, if assigned.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_HarmonyOption), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public IncreasableItemOption? HarmonyOption => this.HarmonyOptionLink?.ItemOption;

    /// <summary>
    /// Gets the socket bonus option.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_SocketBonusOption), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public IncreasableItemOption? SocketBonusOption => this.SocketBonusOptionLink?.ItemOption;

    /// <summary>
    /// Gets the fenrir option.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_FenrirOption), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public ItemOptionType? FenrirOption => this.FenrirOptionLinks.FirstOrDefault()?.ItemOption?.OptionType;

    /// <summary>
    /// Gets a value indicating whether this item has a "normal" option.
    /// It comes to action when there is just one possible option.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_HasOption), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public bool HasOption => this.NormalOption is { };

    /// <summary>
    /// Gets the socket count.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_SocketCount), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public int SocketCount => this.Item.SocketCount;

    /// <summary>
    /// Gets or sets the socket view items.
    /// </summary>
    public List<SocketViewModel> Sockets { get; set; }

    /// <summary>
    /// Gets or sets the pet experience.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_PetExperience), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public int PetExperience
    {
        get => this.Item.PetExperience;
        set
        {
            if (this.Item.PetExperience == value)
            {
                return;
            }

            this.Item.PetExperience = this.Item.IsTrainablePet() ? value : 0;
            this.OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets the excellent options.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_ExcellentOptions), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public IList<IncreasableItemOption> ExcellentOptions { get; set; }

    /// <summary>
    /// Gets or sets the wing options.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_WingOptions), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public IList<IncreasableItemOption> WingOptions { get; set; }

    /// <summary>
    /// Gets the ancient set.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Display(Name = nameof(HNMO.Web.Shared.Properties.Resources.ItemEdit_AncientSet), ResourceType = typeof(HNMO.Web.Shared.Properties.Resources))]
    public ItemSetGroup? AncientSet => this.ItemSetGroups.FirstOrDefault(io => io.AncientSetDiscriminator > 0)?.ItemSetGroup;

    /// <summary>
    /// Gets the ancient bonus.
    /// </summary>
    public ItemOptionLink? AncientBonus => this.ItemOptions.FirstOrDefault(io => io.ItemOption?.OptionType == ItemOptionTypes.AncientBonus);

    /// <summary>
    /// Gets the possible ancient sets for this item.
    /// </summary>
    [Browsable(false)]
    public IEnumerable<ItemSetGroup> PossibleAncientSets
    {
        get
        {
            return this.PossibleAncientSetItems
                .Select(isg => isg.ItemSetGroup)
                .WhereNotNull()
                .Where(isg => isg.Items.Any(it => it.ItemDefinition == this.Item.Definition));
        }
    }

    /// <summary>
    /// Gets the possible excellent options.
    /// </summary>
    public IEnumerable<ItemOptionDefinition> PossibleExcellentOptions
    {
        get
        {
            return this.Definition?.PossibleItemOptions
                .Where(iod => iod.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.Excellent))
                ?? Enumerable.Empty<ItemOptionDefinition>();
        }
    }

    /// <summary>
    /// Gets the possible wing options.
    /// </summary>
    public IEnumerable<ItemOptionDefinition> PossibleWingOptions
    {
        get
        {
            return this.Definition?.PossibleItemOptions
                       .Where(iod => iod.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.Wing))
                   ?? Enumerable.Empty<ItemOptionDefinition>();
        }
    }

    /// <summary>
    /// Gets the possible normal options.
    /// </summary>
    public IEnumerable<IncreasableItemOption> PossibleNormalOptions
    {
        get
        {
            return this.Definition?.PossibleItemOptions
                       .Where(iod => iod.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.Option))
                       .SelectMany(iod => iod.PossibleOptions)
                   ?? Enumerable.Empty<IncreasableItemOption>();
        }
    }

    /// <summary>
    /// Gets the possible socket options.
    /// </summary>
    public IEnumerable<SocketOptionViewModel> PossibleSocketOptions
    {
        get
        {
            return this.Definition?.PossibleItemOptions
                       .Where(iod => iod.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.SocketOption))
                       .SelectMany(iod => iod.PossibleOptions.Select(o => new SocketOptionViewModel(iod, o)))
                   ?? Enumerable.Empty<SocketOptionViewModel>();
        }
    }

    /// <summary>
    /// Gets the possible socket bonus options.
    /// </summary>
    public IEnumerable<IncreasableItemOption> PossibleSocketBonusOptions
    {
        get
        {
            return this.Definition?.PossibleItemOptions
                       .Where(iod => iod.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.SocketBonusOption))
                       .SelectMany(iod => iod.PossibleOptions)
                   ?? Enumerable.Empty<IncreasableItemOption>();
        }
    }

    /// <summary>
    /// Gets the possible fenrir options.
    /// </summary>
    public IEnumerable<IncreasableItemOption> PossibleFenrirOptions
    {
        get
        {
            return this.Definition?.PossibleItemOptions
                       .Where(iod => iod.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.BlackFenrir || po.OptionType == ItemOptionTypes.BlueFenrir || po.OptionType == ItemOptionTypes.GoldFenrir))
                       .SelectMany(iod => iod.PossibleOptions)
                   ?? Enumerable.Empty<IncreasableItemOption>();
        }
    }

    /// <summary>
    /// Gets the possible harmony bonus options.
    /// </summary>
    public IEnumerable<IncreasableItemOption> PossibleHarmonyOptions
    {
        get
        {
            return this.Definition?.PossibleItemOptions
                       .Where(iod => iod.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.HarmonyOption))
                       .SelectMany(iod => iod.PossibleOptions)
                   ?? Enumerable.Empty<IncreasableItemOption>();
        }
    }

    /// <summary>
    /// Gets the possible guardian bonus options.
    /// </summary>
    public ItemOptionDefinition? PossibleGuardianOption
    {
        get
        {
            return this.Definition?.PossibleItemOptions
                .FirstOrDefault(iod => iod.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.GuardianOption));
        }
    }

    /// <summary>
    /// Gets the item options.
    /// </summary>
    public ICollection<ItemOptionLink> ItemOptions => this.Item.ItemOptions;

    /// <summary>
    /// Gets the item set groups.
    /// </summary>
    public ICollection<ItemOfItemSet> ItemSetGroups => this.Item.ItemSetGroups;

    /// <summary>
    /// Gets the fenrir option types.
    /// </summary>
    internal static ItemOptionType[] FenrirOptions { get; } = { ItemOptionTypes.BlackFenrir, ItemOptionTypes.BlueFenrir, ItemOptionTypes.GoldFenrir };

    /// <summary>
    /// Gets the socket bonus option link, if available.
    /// </summary>
    private ItemOptionLink? SocketBonusOptionLink => this.Item.ItemOptions.FirstOrDefault(io => io.ItemOption?.OptionType == ItemOptionTypes.SocketBonusOption);

    /// <summary>
    /// Gets the socket bonus option link, if available.
    /// </summary>
    private IEnumerable<ItemOptionLink> FenrirOptionLinks => this.Item.ItemOptions.Where(io => io.ItemOption?.OptionType == ItemOptionTypes.BlackFenrir || io.ItemOption?.OptionType == ItemOptionTypes.BlueFenrir || io.ItemOption?.OptionType == ItemOptionTypes.GoldFenrir);

    /// <summary>
    /// Gets the possible ancient set items.
    /// </summary>
    private IEnumerable<ItemOfItemSet> PossibleAncientSetItems
    {
        get
        {
            return this.Definition?.PossibleItemSetGroups
                .SelectMany(isg => isg.Items)
                .Where(isi => isi.ItemDefinition == this.Definition)
                .Where(isi => isi.AncientSetDiscriminator > 0)
                ?? Enumerable.Empty<ItemOfItemSet>();
        }
    }

    /// <summary>
    /// Sets the item definition and removes incompatible options asynchronously.
    /// </summary>
    /// <param name="value">The new definition.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    public async Task SetDefinitionAsync(ItemDefinition? value)
    {
        if (this.Definition == value)
        {
            return;
        }

        this.Item.Definition = value;
        await this.OnDefinitionChangedAsync().ConfigureAwait(true);
        this.OnPropertyChanged(nameof(this.Definition));
    }

    /// <summary>
    /// Sets whether this item has luck asynchronously.
    /// </summary>
    /// <param name="value">True to enable luck; false to remove it.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    public async Task SetHasLuckAsync(bool value)
    {
        if (this.HasLuck == value)
        {
            return;
        }

        if (!value)
        {
            if (this.Item.ItemOptions.FirstOrDefault(io => io.ItemOption?.OptionType == ItemOptionTypes.Luck) is { } optionLink)
            {
                this.Item.ItemOptions.Remove(optionLink);
                await this._persistenceContext.DeleteAsync(optionLink).ConfigureAwait(true);
            }
        }
        else if (this.PossibleLuckOption is { } luckOption)
        {
            var optionLink = this._persistenceContext.CreateNew<ItemOptionLink>();
            optionLink.ItemOption = luckOption;
            this.Item.ItemOptions.Add(optionLink);
        }

        this.OnPropertyChanged(nameof(this.HasLuck));
    }

    /// <summary>
    /// Sets whether this item has guardian option asynchronously.
    /// </summary>
    /// <param name="value">True to enable guardian option; false to remove it.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    public async Task SetHasGuardianOptionAsync(bool value)
    {
        if (this.HasGuardianOption == value)
        {
            return;
        }

        foreach (var optionLink in this.Item.ItemOptions.Where(io => io.ItemOption?.OptionType == ItemOptionTypes.GuardianOption).ToList())
        {
            this.Item.ItemOptions.Remove(optionLink);
            await this._persistenceContext.DeleteAsync(optionLink).ConfigureAwait(true);
        }

        if (value && this.PossibleGuardianOption is { } guardianOption)
        {
            foreach (var option in guardianOption.PossibleOptions)
            {
                var optionLink = this._persistenceContext.CreateNew<ItemOptionLink>();
                optionLink.ItemOption = option;
                this.Item.ItemOptions.Add(optionLink);
            }
        }

        this.OnPropertyChanged(nameof(this.HasGuardianOption));
    }

    /// <summary>
    /// Sets the normal option asynchronously.
    /// </summary>
    /// <param name="value">The option to assign, or <c>null</c> to remove it.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    public async Task SetNormalOptionAsync(IncreasableItemOption? value)
    {
        if (this.NormalOption == value)
        {
            return;
        }

        if (value is null)
        {
            if (this.NormalOptionLink is { } optionLink)
            {
                this.Item.ItemOptions.Remove(optionLink);
                await this._persistenceContext.DeleteAsync(optionLink).ConfigureAwait(true);
            }
        }
        else
        {
            var optionLink = this.NormalOptionLink;
            if (optionLink is null)
            {
                optionLink = this._persistenceContext.CreateNew<ItemOptionLink>();
                this.Item.ItemOptions.Add(optionLink);
            }

            optionLink.ItemOption = value;
        }

        this.OnPropertyChanged(nameof(this.NormalOption));
    }

    /// <summary>
    /// Sets the harmony option asynchronously.
    /// </summary>
    /// <param name="value">The harmony option, or <c>null</c> to remove it.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    public async Task SetHarmonyOptionAsync(IncreasableItemOption? value)
    {
        if (this.HarmonyOption == value)
        {
            return;
        }

        if (value is null)
        {
            if (this.HarmonyOptionLink is { } optionLink)
            {
                this.Item.ItemOptions.Remove(optionLink);
                await this._persistenceContext.DeleteAsync(optionLink).ConfigureAwait(true);
            }
        }
        else
        {
            var optionLink = this.HarmonyOptionLink;
            if (optionLink is null)
            {
                optionLink = this._persistenceContext.CreateNew<ItemOptionLink>();
                this.Item.ItemOptions.Add(optionLink);
            }

            optionLink.ItemOption = value;
            optionLink.Level = value.LevelDependentOptions.Min(ldo => ldo.Level);
        }

        this.OnPropertyChanged(nameof(this.HarmonyOption));
    }

    /// <summary>
    /// Sets the socket bonus option asynchronously.
    /// </summary>
    /// <param name="value">The socket bonus option, or <c>null</c> to remove it.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    public async Task SetSocketBonusOptionAsync(IncreasableItemOption? value)
    {
        if (this.SocketBonusOption == value)
        {
            return;
        }

        if (value is null)
        {
            if (this.SocketBonusOptionLink is { } optionLink)
            {
                this.Item.ItemOptions.Remove(optionLink);
                await this._persistenceContext.DeleteAsync(optionLink).ConfigureAwait(true);
            }
        }
        else
        {
            var optionLink = this.SocketBonusOptionLink;
            if (optionLink is null)
            {
                optionLink = this._persistenceContext.CreateNew<ItemOptionLink>();
                this.Item.ItemOptions.Add(optionLink);
            }

            optionLink.ItemOption = value;
        }

        this.OnPropertyChanged(nameof(this.SocketBonusOption));
    }

    /// <summary>
    /// Sets the fenrir option asynchronously.
    /// </summary>
    /// <param name="value">The fenrir option type, or <c>null</c> to remove it.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    public async Task SetFenrirOptionAsync(ItemOptionType? value)
    {
        if (this.FenrirOption == value)
        {
            return;
        }

        foreach (var optionLink in this.FenrirOptionLinks.ToList())
        {
            this.Item.ItemOptions.Remove(optionLink);
            await this._persistenceContext.DeleteAsync(optionLink).ConfigureAwait(true);
        }

        foreach (var option in this.PossibleFenrirOptions.Where(o => o.OptionType == value))
        {
            var optionLink = this._persistenceContext.CreateNew<ItemOptionLink>();
            this.Item.ItemOptions.Add(optionLink);
            optionLink.ItemOption = option;
        }

        this.OnPropertyChanged(nameof(this.FenrirOption));
    }

    /// <summary>
    /// Sets whether this item has a single normal option asynchronously.
    /// </summary>
    /// <param name="value">True to enable the first possible normal option; false to remove it.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    public async Task SetHasOptionAsync(bool value)
    {
        if (this.HasOption == value)
        {
            return;
        }

        await this.SetNormalOptionAsync(value ? this.PossibleNormalOptions.FirstOrDefault() : null).ConfigureAwait(true);
        this.OnPropertyChanged(nameof(this.HasOption));
    }

    /// <summary>
    /// Sets the socket count and removes the options of the sockets which are gone.
    /// </summary>
    /// <param name="value">The desired socket count.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    public async Task SetSocketCountAsync(int value)
    {
        if (this.Item.SocketCount == value)
        {
            return;
        }

        var maximumSockets = this.Item.Definition?.MaximumSockets ?? 0;

        this.Item.SocketCount = Math.Clamp(value, 0, maximumSockets);

        // The game applies every socket option of an item, also one whose socket isn't there anymore.
        var goneOptions = this.Item.ItemOptions
            .Where(link => link.ItemOption?.OptionType == ItemOptionTypes.SocketOption && link.Index >= this.Item.SocketCount)
            .ToList();
        foreach (var optionLink in goneOptions)
        {
            this.Item.ItemOptions.Remove(optionLink);
            await this._persistenceContext.DeleteAsync(optionLink).ConfigureAwait(true);
        }

        if (goneOptions.Count > 0)
        {
            this.OnPropertyChanged(nameof(this.Sockets));
        }

        // Remove sockets above the max.
        while (this.Sockets.Count > maximumSockets)
        {
            var i = this.Sockets.Count - 1;
            await this.Sockets[i].SetOptionAsync(null).ConfigureAwait(true);
            this.Sockets[i].OptionChanged -= this.OnSocketOptionChanged;
            this.Sockets.RemoveAt(i);
        }

        // Add missing sockets.
        for (int i = this.Sockets.Count; i < maximumSockets; i++)
        {
            var socketViewModel = new SocketViewModel(this.Item, this._persistenceContext, i, this.PossibleSocketOptions);
            socketViewModel.OptionChanged += this.OnSocketOptionChanged;
            this.Sockets.Add(socketViewModel);
        }

        this.OnPropertyChanged(nameof(this.SocketCount));
    }

    /// <summary>
    /// Sets the ancient set and removes stale ancient bonus links asynchronously.
    /// </summary>
    /// <param name="value">The ancient set group, or <c>null</c> to remove it.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    public async Task SetAncientSetAsync(ItemSetGroup? value)
    {
        if (this.AncientSet == value)
        {
            return;
        }

        if (this.AncientSet is not null)
        {
            foreach (var isg in this.ItemSetGroups.Where(g => g.AncientSetDiscriminator > 0).ToList())
            {
                this.Item.ItemSetGroups.Remove(isg);
            }

            if (this.AncientBonus is { } optionLink)
            {
                this.ItemOptions.Remove(optionLink);
                await this._persistenceContext.DeleteAsync(optionLink).ConfigureAwait(true);
            }
        }

        if (value is not null)
        {
            var itemOfSet = value.Items.First(ios => ios.ItemDefinition == this.Definition);
            this.ItemSetGroups.Add(itemOfSet);

            if (itemOfSet.BonusOption is { } bonusOption)
            {
                var optionLink = this._persistenceContext.CreateNew<ItemOptionLink>();
                optionLink.ItemOption = bonusOption;
                optionLink.Level = 1;
                this.ItemOptions.Add(optionLink);
            }
        }

        this.OnPropertyChanged(nameof(this.AncientSet));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>
    /// Called when the <see cref="Definition"/> has been changed.
    /// </summary>
    private async Task OnDefinitionChangedAsync()
    {
        if (this.Definition is not { } definition)
        {
            return;
        }

        if (definition.MaximumItemLevel < this.Level)
        {
            this.Level = 0;
        }

        await this.SetAncientSetAsync(null).ConfigureAwait(true);

        // Reassigning the durability will limit it to the maximum value.
        this.Durability = this.Item.GetMaximumDurabilityOfOnePiece();

        var possibleOptions = this.Definition.PossibleItemOptions.SelectMany(pio => pio.PossibleOptions).ToHashSet();
        var impossibleOptions = this.ItemOptions.Where(iol => iol.ItemOption is null || !possibleOptions.Contains(iol.ItemOption)).ToList();
        foreach (var optionLink in impossibleOptions)
        {
            this.Item.ItemOptions.Remove(optionLink);
            await this._persistenceContext.DeleteAsync(optionLink).ConfigureAwait(true);
        }

        await this.SetSocketCountAsync(Math.Min(this.SocketCount, this.Definition.MaximumSockets)).ConfigureAwait(true);
        this.HasSkill &= this.Item.CanHaveSkill();
    }

    private void OnSocketOptionChanged(object? sender, EventArgs e)
    {
        this.OnPropertyChanged(nameof(this.Sockets));
    }
}