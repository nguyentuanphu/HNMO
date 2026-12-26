// <copyright file="ItemTable.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using HNMO.DataModel;
using HNMO.DataModel.Composition;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared;
using HNMO.Web.Shared.Components.Form.Modal;
using HNMO.Web.Shared.Components.Modal;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// A component that shows a collection of <typeparamref name="TItem"/> in a table.
/// </summary>
/// <typeparam name="TItem">The type of the item.</typeparam>
public partial class ItemTable<TItem>
    where TItem : class
{
    /// <summary>
    /// The properties of <typeparamref name="TItem"/> which are shown as additional columns,
    /// because their <see cref="DisplayAttribute"/> has <see cref="DisplayAttribute.AutoGenerateField"/> set to <c>true</c>.
    /// </summary>
    private static readonly PropertyInfo[] AdditionalColumns = typeof(TItem).GetProperties()
        .Select(p => (Property: p, Display: (DisplayAttribute?)Attribute.GetCustomAttribute(p, typeof(DisplayAttribute), true)))
        .Where(c => c.Display?.GetAutoGenerateField() == true)
        .OrderBy(c => c.Display!.GetOrder() ?? 0)
        .Select(c => c.Property)
        .ToArray();

    private readonly int _searchThreshold = 10;

    private bool _isEditable;

    private bool _isInlineEditable;

    private bool _isAddingSupported;

    private bool _isCreatingSupported;

    private bool _isStartingCollapsed;

    private bool _isCollapsed;

    private string? _searchTerm;

    private bool _showSearch;

    /// <summary>
    /// Gets or sets the label.
    /// </summary>
    [Parameter]
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the persistence context.
    /// </summary>
    [CascadingParameter]
    public IContext PersistenceContext { get; set; } = null!;

    /// <summary>
    /// Gets or sets a value indicating whether mutations are disallowed (e.g. Operator viewing an account read-only).
    /// </summary>
    [CascadingParameter(Name = "IsReadOnly")]
    public bool IsReadOnly { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether configuration items render direct raw-editor (<c>edit-config/</c>) links.
    /// Defaults to <see langword="false"/> so raw editor links stay hidden outside the gated advanced tools.
    /// </summary>
    [CascadingParameter(Name = "ShowRawEditorLinks")]
    public bool ShowRawEditorLinks { get; set; }

    /// <summary>
    /// Gets or sets the optional audited save callback supplied by the enclosing editor page.
    /// </summary>
    [CascadingParameter(Name = "SaveContextAsync")]
    public Func<IContext, ValueTask<bool>>? SaveContextAsync { get; set; }

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    private ILogger<ItemTable<TItem>> Logger =>
        this.Services.GetService<ILogger<ItemTable<TItem>>>() ?? NullLogger<ItemTable<TItem>>.Instance;

    /// <summary>
    /// Gets the filtered list of items based on the current search term.
    /// </summary>
    private IEnumerable<TItem> FilteredItems
    {
        get
        {
            var items = this.Value ?? Enumerable.Empty<TItem>();
            if (string.IsNullOrWhiteSpace(this._searchTerm))
            {
                return items;
            }

            return items.Where(i => (i.GetName()?.Contains(this._searchTerm, StringComparison.OrdinalIgnoreCase) ?? false));
        }
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        this._isEditable = typeof(TItem).Namespace
                              ?.StartsWith(nameof(HNMO), StringComparison.InvariantCulture)
                          ?? false;
        var isMemberOfAggregate = this.ValueExpression!.IsAccessToMemberOfAggregate();
        this._isInlineEditable = this._isEditable && isMemberOfAggregate && this.ValueExpression!.ScaffoldColumn();
        this._isAddingSupported = !isMemberOfAggregate;
        this._isCreatingSupported = isMemberOfAggregate;
        this._isStartingCollapsed = this.Value is not null && this.Value.Count > this._searchThreshold;
        this._isCollapsed = this._isStartingCollapsed;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        this._showSearch = this.Value is not null && this.Value.Count > this._searchThreshold;
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, [MaybeNullWhen(false)] out ICollection<TItem> result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        throw new NotImplementedException();
    }

    private static string GetColumnValue(PropertyInfo column, TItem item)
    {
        return column.GetValue(item) switch
        {
            null => string.Empty,
            IFormattable formattable => formattable.ToString(null, CultureInfo.CurrentCulture),
            string text => text,
            var value => value.GetName(),
        };
    }

    private void OnToggleCollapseClick()
    {
        this._isCollapsed = !this._isCollapsed;
    }

    private async Task OnAddClickAsync()
    {
        if (this.IsReadOnly)
        {
            return;
        }

        var parameters = new ModalParameters();
        parameters.Add(nameof(ModalCreateNew<TItem>.PersistenceContext), this.PersistenceContext);

        var modal = this._modal.Show<ModalObjectMultiSelection<TItem>>(string.Format(HNMO.Web.Shared.Properties.Resources.SelectType, typeof(TItem).GetTypeCaption()), parameters);
        var result = await modal.Result.ConfigureAwait(false);
        if (result.Cancelled || result.Data is not IList<TItem> items)
        {
            return;
        }

        this.Value ??= new List<TItem>();
        foreach (var item in items)
        {
            this.Value.Add(item);
        }

        await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates a new item: through the persistence context for types of the data model, directly for the plain settings
    /// classes of plug-ins (e.g. the announcements of Server announcements, the maps of Monster strength), which no
    /// context can create (the in-memory context claims to support every type, and failed with "Sequence contains no
    /// matching element").
    /// </summary>
    private TItem CreateItem() =>
        typeof(TItem).Assembly == typeof(HNMO.DataModel.Configuration.GameConfiguration).Assembly && this.PersistenceContext.IsSupporting(typeof(TItem))
            ? this.PersistenceContext.CreateNew<TItem>()
            : Activator.CreateInstance<TItem>();

    private async Task OnCreateClickAsync()
    {
        if (this.IsReadOnly)
        {
            return;
        }

        TItem? item = null;
        if (this._isInlineEditable)
        {
            item = this.CreateItem();
            this.Value ??= new List<TItem>();
            this.Value.Add(item);
            return;
        }

        item ??= this.CreateItem();

        var parameters = new ModalParameters();
        parameters.Add(nameof(ModalCreateNew<TItem>.Item), item);
        parameters.Add(nameof(ModalCreateNew<TItem>.PersistenceContext), this.PersistenceContext);
        var owner = this.GetOwnerFromValueExpression();
        if (owner is not null)
        {
            parameters.Add(nameof(ModalCreateNew<TItem>.Owner), owner);
        }

        var options = new ModalOptions
        {
            DisableBackgroundCancel = true,
        };

        var modal = this._modal.Show<ModalCreateNew<TItem>>(string.Format(HNMO.Web.Shared.Properties.Resources.CreateType, typeof(TItem).GetTypeCaption()), parameters, options);
        var result = await modal.Result.ConfigureAwait(false);
        if (result.Cancelled)
        {
            await this.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        }
        else
        {
            this.Value ??= new List<TItem>();
            this.Value.Add(item);
            if (!TryValidateOwner(owner, out var validationError))
            {
                this.Value.Remove(item);
                await this.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                await this.InvokeAsync(() => this._modal.ShowMessageAsync(HNMO.Web.Shared.Properties.Resources.ValidationError, validationError)).ConfigureAwait(false);
                return;
            }

            try
            {
                await this.SaveChangesAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this.Value.Remove(item);
                await this.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                var message = this.FormatHostError(ex, "ItemTable.OnCreateClickAsync failed");
                await this.InvokeAsync(() => this._modal.ShowMessageAsync(HNMO.Web.Shared.Properties.Resources.ValidationError, message)).ConfigureAwait(false);
                return;
            }

            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(false);
        }
    }

    private static bool TryValidateOwner(object? owner, out string errorMessage)
    {
        if (owner is null)
        {
            errorMessage = string.Empty;
            return true;
        }

        var results = new List<ValidationResult>();
        if (Validator.TryValidateObject(owner, new ValidationContext(owner), results, validateAllProperties: true))
        {
            errorMessage = string.Empty;
            return true;
        }

        errorMessage = string.Join(" ", results.Select(r => r.ErrorMessage).Where(m => !string.IsNullOrWhiteSpace(m)));
        if (string.IsNullOrWhiteSpace(errorMessage))
        {
            errorMessage = HNMO.Web.Shared.Properties.Resources.ValidationError;
        }

        return false;
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private string FormatHostError(Exception ex, string actionContext)
    {
        if (ex is AdminOperationException or ValidationException or IHostVisibleException)
        {
            this.Logger.LogWarning(ex, "{Action}: {Reason}", actionContext, ex.Message);
            return ex.Message;
        }

        this.Logger.LogError(ex, "{Action}", actionContext);
        return L(
            "That action could not be completed. Check the server logs and try again.",
            "Không thể thực hiện thao tác này. Vui lòng kiểm tra nhật ký server và thử lại.");
    }

    private async Task OnRemoveClickAsync(TItem item)
    {
        if (this.IsReadOnly)
        {
            return;
        }

        this.Value?.Remove(item);

        if (this.ValueExpression?.Body is MemberExpression { Member: PropertyInfo propertyInfo }
            && propertyInfo.GetCustomAttribute<MemberOfAggregateAttribute>() is not null
            && this.PersistenceContext.IsSupporting(typeof(TItem)))
        {
            await this.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            try
            {
                await this.SaveChangesAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this.PersistenceContext.RestoreDeleted(item);
                this.Value?.Add(item);
                var message = this.FormatHostError(ex, "ItemTable.OnRemoveClickAsync failed");
                await this.InvokeAsync(() => this._modal.ShowMessageAsync(HNMO.Web.Shared.Properties.Resources.ValidationError, message)).ConfigureAwait(false);
            }
        }
    }

    private async Task SaveChangesAsync()
    {
        if (this.SaveContextAsync is { } auditedSave)
        {
            await auditedSave(this.PersistenceContext).ConfigureAwait(false);
            return;
        }

        if (!await this.PersistenceContext.SaveChangesAsync().ConfigureAwait(false))
        {
            throw new HostVisibleException(L("Could not save changes to the database.", "Không thể lưu thay đổi vào cơ sở dữ liệu."));
        }
    }

    private object? GetOwnerFromValueExpression()
    {
        // This handles the common case where the expression is a simple member access on a captured constant,
        // e.g. () => character.LearnedSkills, as generated by CreatePropertyExpression.
        // More complex expression trees (e.g. nested properties) are not supported and will return null.
        if (this.ValueExpression?.Body is MemberExpression { Expression: ConstantExpression { Value: { } owner } })
        {
            return owner;
        }

        return null;
    }
}