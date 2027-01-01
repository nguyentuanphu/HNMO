// <copyright file="EditBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;

/// <summary>
/// Abstract common base class for an edit page.
/// </summary>
public abstract class EditBase : ComponentBase, IAsyncDisposable
{

    private object? _model;
    private Type? _type;
    private bool _isOwningContext;
    private bool _canWrite;
    private IContext? _persistenceContext;
    private CancellationTokenSource? _disposeCts;
    private DataLoadingState _loadingState;
    private Task? _loadTask;
    private IDisposable? _modalDisposable;
    private IDisposable? _navigationLockDisposable;

    private enum DataLoadingState
    {
        NotLoadedYet,

        LoadingStarted,

        Loading,

        Loaded,

        NotFound,

        Error,

        Cancelled,
    }

    /// <summary>
    /// Gets or sets the identifier of the object which should be edited.
    /// </summary>
    [Parameter]
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="Type.FullName"/> of the object which should be edited.
    /// </summary>
    [Parameter]
    public string TypeString { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the persistence context provider which loads and saves the object.
    /// </summary>
    [Inject]
    public IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    /// <summary>
    /// Gets or sets the modal service.
    /// </summary>
    [Inject]
    public IModalService ModalService { get; set; } = null!;

    /// <summary>
    /// Gets or sets the toast service.
    /// </summary>
    [Inject]
    public IToastService ToastService { get; set; } = null!;

    /// <summary>
    /// Gets or sets the loading overlay service.
    /// </summary>
    [Inject]
    public LoadingOverlayService LoadingOverlay { get; set; } = null!;

    /// <summary>
    /// Gets or sets the configuration data source.
    /// </summary>
    [Inject]
    public IDataSource<GameConfiguration> ConfigDataSource { get; set; } = null!;

    /// <summary>
    /// Gets or sets the navigation manager.
    /// </summary>
    [Inject]
    public NavigationManager NavigationManager { get; set; } = null!;

    /// <summary>
    /// Gets or sets the navigation history.
    /// </summary>
    [Inject]
    public NavigationHistory NavigationHistory { get; set; } = null!;

    /// <summary>
    /// Gets or sets the java script runtime.
    /// </summary>
    [Inject]
    public IJSRuntime JavaScript { get; set; } = null!;

    /// <summary>
    /// Gets or sets the logger.
    /// </summary>
    [Inject]
    public ILogger<EditBase>? Logger { get; set; }

    /// <summary>
    /// Gets or sets the guard which checks the permission of the current user before saving.
    /// </summary>
    [Inject]
    public AdminPolicyGuard PolicyGuard { get; set; } = null!;

    /// <summary>
    /// Gets or sets the service provider used to resolve audit and realm services.
    /// </summary>
    [Inject]
    protected IServiceProvider ServiceProvider { get; set; } = null!;

    /// <summary>
    /// Gets a value indicating whether the current user satisfies <see cref="SavePolicy"/>.
    /// Defaults to <see langword="false"/> until evaluated.
    /// </summary>
    protected bool CanWrite => this._canWrite;

    /// <summary>
    /// Determines whether the resolved type may be loaded and saved on this editor page.
    /// </summary>
    /// <param name="type">The resolved CLR type, or <see langword="null"/> when unknown.</param>
    /// <returns><see langword="true"/> when allowed; otherwise, <see langword="false"/>.</returns>
    protected virtual bool IsTypeAllowed(Type? type) => type is not null;

    /// <summary>
    /// Gets the authorization policy which is required to save the changes.
    /// </summary>
    protected virtual string SavePolicy => AdminPolicies.Administrator;

    /// <summary>
    /// Gets a value indicating whether the page tells the user itself that the owner of the data doesn't exist.
    /// </summary>
    protected virtual bool ShowsMissingOwner => false;

    /// <summary>
    /// Gets the data source of the type which is edited.
    /// </summary>
    protected virtual IDataSource EditDataSource => this.ConfigDataSource;

    /// <summary>
    /// Gets the model which should be edited.
    /// </summary>
    protected object? Model => this._model;

    /// <summary>
    /// Gets the type.
    /// </summary>
    protected virtual Type? Type => this._type ??= this.DetermineTypeByTypeString();

    /// <summary>
    /// Gets the persistence context which provides the edited data.
    /// </summary>
    protected IContext? PersistenceContext => this._persistenceContext;

    /// <summary>
    /// Gets a value indicating whether this page owns its persistence context.
    /// </summary>
    protected bool IsOwningContext => this._isOwningContext;

    /// <summary>
    /// Gets the download markup for the current type, if supported.
    /// </summary>
    protected string? DownloadMarkup => this.GetDownloadMarkup();

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        this._navigationLockDisposable?.Dispose();
        this._navigationLockDisposable = null;

        await this.CancelPreviousLoadAsync().ConfigureAwait(false);

        if (await this.HasCurrentContextAsync().ConfigureAwait(false))
        {
            await this.EditDataSource.DiscardChangesAsync().ConfigureAwait(false);
        }

        if (this._isOwningContext)
        {
            this._persistenceContext?.Dispose();
        }

        this._persistenceContext = null;
    }

    /// <inheritdoc />
    public override async Task SetParametersAsync(ParameterView parameters)
    {
        this._model = null;
        await this.CancelPreviousLoadAsync().ConfigureAwait(true);
        await base.SetParametersAsync(parameters).ConfigureAwait(true);
    }

    /// <summary>Gets a value indicating whether the requested entity was not found.</summary>
    protected bool IsNotFound => this._loadingState == DataLoadingState.NotFound;

    /// <summary>Gets a value indicating whether the requested entity is still loading.</summary>
    protected bool IsLoading => this._loadingState is DataLoadingState.NotLoadedYet or DataLoadingState.LoadingStarted or DataLoadingState.Loading;

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        this._loadingState = DataLoadingState.LoadingStarted;
        this._canWrite = await this.PolicyGuard.IsAuthorizedAsync(this.SavePolicy).ConfigureAwait(true);
        this._type = null;
        if (!this.IsTypeAllowed(this.Type))
        {
            this._model = null;
            this._persistenceContext = null;
            this._isOwningContext = false;
            this._loadingState = DataLoadingState.Error;
            await base.OnParametersSetAsync().ConfigureAwait(true);
            return;
        }

        var cts = new CancellationTokenSource();
        this._disposeCts = cts;
        this._loadTask = Task.Run(() => this.LoadDataAsync(cts.Token), cts.Token);

        await base.OnParametersSetAsync().ConfigureAwait(true);
    }

    /// <inheritdoc />
    protected override Task OnInitializedAsync()
    {
        this._navigationLockDisposable = this.NavigationManager.RegisterLocationChangingHandler(this.OnBeforeInternalNavigationAsync);
        return base.OnInitializedAsync();
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (this._loadingState is not DataLoadingState.Loading && this._modalDisposable is { } modal)
        {
            modal.Dispose();
            this._modalDisposable = null;
        }

        if (this._loadingState == DataLoadingState.LoadingStarted)
        {
            this._loadingState = DataLoadingState.Loading;

            await this.InvokeAsync(() =>
            {
                if (this._loadingState != DataLoadingState.Loaded)
                {
                    this._modalDisposable = this.LoadingOverlay.ShowLoadingIndicator();
                    this.StateHasChanged();
                }
            }).ConfigureAwait(false);
        }

        await base.OnAfterRenderAsync(firstRender).ConfigureAwait(true);
    }

    /// <summary>
    /// Writes the pending changes of the context. A page can check or audit the changes here first.
    /// </summary>
    /// <param name="context">The context with the pending changes.</param>
    /// <returns>Whether something was saved.</returns>
    protected virtual ValueTask<bool> SaveContextAsync(IContext context)
    {
        var modelId = this.Model?.GetId() ?? Guid.Empty;
        var targetId = modelId != Guid.Empty ? modelId : (this.Id == Guid.Empty ? (Guid?)null : this.Id);
        return RawEditorAudit.ExecuteSaveAsync(
            this.ServiceProvider,
            context,
            "raw_editor_save",
            this.Type,
            targetId,
            this.Model);
    }

    /// <summary>
    /// Saves pending changes triggered by a nested form component (e.g. <c>ItemTable</c>) through authorization,
    /// allow-list, K3 gift checks (on <c>EditAccount</c>), and audit logging.
    /// </summary>
    /// <param name="context">The persistence context with pending changes.</param>
    /// <returns><see langword="true"/> when changes were saved; otherwise, <see langword="false"/>.</returns>
    protected async ValueTask<bool> SaveFromChildAsync(IContext context)
    {
        if (!await this.PolicyGuard.IsAuthorizedAsync(this.SavePolicy).ConfigureAwait(true))
        {
            throw new UnauthorizedAccessException(Resources.ChangeNotPermitted);
        }

        if (!this.IsTypeAllowed(this.Type))
        {
            throw new InvalidOperationException(Resources.RawEditorTypeNotAllowed);
        }

        await this.RemoveEmptyItemsAsync(context).ConfigureAwait(true);
        return await this.SaveContextAsync(context).ConfigureAwait(true);
    }

    /// <summary>Gets the restart-required domain to mark when this editor saves changes, or <see langword="null"/> if saving does not require a restart.</summary>
    protected virtual RestartRequiredDomain? PendingRestartDomainOnSave => null;

    /// <summary>
    /// Saves the changes.
    /// </summary>
    protected async Task SaveChangesAsync()
    {
        try
        {
            if (!await this.PolicyGuard.IsAuthorizedAsync(this.SavePolicy).ConfigureAwait(true))
            {
                this.ToastService.ShowError(Resources.ChangeNotPermitted);
                return;
            }

            if (!this.IsTypeAllowed(this.Type))
            {
                this.ToastService.ShowError(Resources.RawEditorTypeNotAllowed);
                return;
            }

            if (!await this.HasCurrentContextAsync().ConfigureAwait(true))
            {
                this.ShowContextChangedMessage();
                return;
            }

            if (this._persistenceContext is { } context)
            {
                if (this._model is not null)
                {
                    var validationResults = new List<ValidationResult>();
                    if (!Validator.TryValidateObject(this._model, new ValidationContext(this._model), validationResults, validateAllProperties: true))
                    {
                        var message = string.Join(
                            " ",
                            validationResults.Select(r => r.ErrorMessage).Where(m => !string.IsNullOrWhiteSpace(m)));
                        this.ToastService.ShowError(string.IsNullOrWhiteSpace(message) ? Resources.UnexpectedErrorOccurred : message);
                        return;
                    }
                }

                await this.RemoveEmptyItemsAsync(context).ConfigureAwait(true);
                var success = await this.SaveContextAsync(context).ConfigureAwait(true);
                if (success && this.PendingRestartDomainOnSave is { } restartDomain)
                {
                    this.ServiceProvider.GetService<IPendingRestartCoordinator>()?.MarkRestartRequired("default", restartDomain);
                }

                var text = success ? Resources.SavedChanges : Resources.NoChangesToSave;
                this.ToastService.ShowSuccess(text);
            }
            else
            {
                this.ToastService.ShowError(Resources.FailedByUninitializedContext);
            }
        }
        catch (ValidationException ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger ?? NullLogger<EditBase>.Instance, $"Error during saving {this.Id}"));
        }
        catch (ObjectDisposedException)
        {
            // Invalidation may also race the current-context check immediately before the save.
            this.ShowContextChangedMessage();
        }
        catch (Exception ex)
        {
            var text = AdminHostError.ForHost(ex, this.Logger ?? NullLogger<EditBase>.Instance, "EditBase.SaveChangesAsync failed");
            this.ToastService.ShowError(text);
        }
    }

    /// <summary>
    /// Refreshes the data by discarding changes and reloading it from the database.
    /// </summary>
    protected async Task RefreshAsync()
    {
        var isConfirmed = await this.JavaScript.InvokeAsync<bool>("window.confirm", Resources.UnsavedChangesQuestion).ConfigureAwait(true);
        if (!isConfirmed)
        {
            return;
        }

        // StateHasChanged below requires the renderer context after asynchronous data-source waits.
        if (await this.HasCurrentContextAsync().ConfigureAwait(true))
        {
            await this.EditDataSource.ForceDiscardChangesAsync().ConfigureAwait(true);
        }

        await this.CancelPreviousLoadAsync().ConfigureAwait(true);
        this._loadingState = DataLoadingState.LoadingStarted;
        var cts = new CancellationTokenSource();
        this._disposeCts = cts;
        this._loadTask = Task.Run(() => this.LoadDataAsync(cts.Token), cts.Token);
        this.StateHasChanged();
    }

    /// <summary>
    /// Gets the optional editors markup for the current type.
    /// </summary>
    /// <returns>The optional editors markup for the current type.</returns>
    protected virtual string? GetEditorsMarkup()
    {
        return null;
    }

    /// <summary>
    /// It loads the owner of the <see cref="EditDataSource" />.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected virtual async ValueTask LoadOwnerAsync(CancellationToken cancellationToken)
    {
        await this.EditDataSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// An item which was created in an item storage, but got no definition, can't be used by the game and isn't saved.
    /// </summary>
    /// <param name="context">The persistence context of the page.</param>
    private async ValueTask RemoveEmptyItemsAsync(IContext context)
    {
        if (await EmptyItemCleanup.RemoveAsync(this._model, context).ConfigureAwait(true) is var removed and > 0)
        {
            this.ToastService.ShowWarning(string.Format(Resources.ItemsWithoutDefinitionNotSaved, removed));
        }
    }

    private async Task CancelPreviousLoadAsync()
    {
        var previousCts = Interlocked.Exchange(ref this._disposeCts, null);
        if (previousCts is not null)
        {
            await previousCts.CancelAsync().ConfigureAwait(false);
            previousCts.Dispose();
        }

        if (Interlocked.Exchange(ref this._loadTask, null) is { } previousLoadTask)
        {
            await previousLoadTask.ConfigureAwait(false);
        }
    }

    private async ValueTask<bool> HasCurrentContextAsync()
        => this._isOwningContext || this._persistenceContext is null
            || ReferenceEquals(this._persistenceContext, await this.EditDataSource.GetContextAsync().ConfigureAwait(false));

    private void ShowContextChangedMessage()
        => this.ToastService.ShowError(Resources.EditorContextChanged);

    private async ValueTask OnBeforeInternalNavigationAsync(LocationChangingContext context)
    {
        var stale = !await this.HasCurrentContextAsync().ConfigureAwait(true);
        var hasChanges = stale;
        if (!stale)
        {
            try
            {
                hasChanges = this._persistenceContext?.HasChanges is true;
            }
            catch (ObjectDisposedException)
            {
                stale = true;
                hasChanges = true;
            }
        }

        if (hasChanges)
        {
            var isConfirmed = await this.JavaScript.InvokeAsync<bool>(
                "window.confirm",
                Resources.UnsavedChangesQuestion)
                .ConfigureAwait(true);

            if (!isConfirmed)
            {
                context.PreventNavigation();
            }
            else if (this._isOwningContext)
            {
                this._persistenceContext?.Dispose();
                this._persistenceContext = null;
            }
            else if (!stale)
            {
                await this.EditDataSource.DiscardChangesAsync().ConfigureAwait(true);
            }
            else
            {
                // The replacement context may contain another editor's pending changes.
            }
        }
    }

    private string? GetDownloadMarkup()
    {
        if (!this.CanWrite)
        {
            return null;
        }

        if (this.Type is not null && GenericControllerFeatureProvider.SupportedTypes.Any(t => t.Item1 == this.Type))
        {
            // Relative to the base address of the page, which contains the path base of the host,
            // e.g. "/admin/" in the distributed deployment.
            var uri = $"download/{this.Type.Name}/{this.Type.Name}_{this.Id}.json";
            return $"<p>{Resources.DownloadAsJson}: <a href=\"{uri}\" download><span class=\"oi oi-data-transfer-download\"></span></a></p>";
        }

        return null;
    }

    private Type? DetermineTypeByTypeString()
    {
        var resolved = AppDomain.CurrentDomain.GetAssemblies().Where(assembly => assembly.FullName?.StartsWith(nameof(HNMO)) ?? false)
            .Select(assembly => assembly.GetType(this.TypeString)).FirstOrDefault(t => t != null);
        return resolved is not null && typeof(HNMO.PlugIns.PlugInConfiguration).IsAssignableFrom(resolved)
            ? null
            : resolved;
    }

    private async Task LoadDataAsync(CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (this.Type is null || !this.IsTypeAllowed(this.Type))
            {
                this._model = null;
                this._persistenceContext = null;
                this._isOwningContext = false;
                this._loadingState = DataLoadingState.Error;
                await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
                return;
            }

            await this.LoadOwnerAsync(cancellationToken).ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            if (this.EditDataSource.IsSupporting(this.Type))
            {
                this._isOwningContext = false;
                this._persistenceContext = await this.EditDataSource.GetContextAsync(cancellationToken).ConfigureAwait(true);
            }
            else
            {
                this._isOwningContext = true;
                var gameConfiguration = await this.ConfigDataSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(true);
                this._persistenceContext = this.PersistenceContextProvider.CreateNewTypedContext(this.Type, true, gameConfiguration);
            }

            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (this.EditDataSource.IsSupporting(this.Type))
                {
                    this._model = this.Id == default
                        ? this.EditDataSource.GetAll(this.Type).OfType<object>().FirstOrDefault()
                        : this.EditDataSource.Get(this.Id);
                }
                else
                {
                    this._model = this.Id == default
                        ? (await this._persistenceContext.GetAsync(this.Type, cancellationToken).ConfigureAwait(true)).OfType<object>().FirstOrDefault()
                        : await this._persistenceContext.GetByIdAsync(this.Id, this.Type, cancellationToken).ConfigureAwait(true);
                }

                this._loadingState = this.Model is not null
                    ? DataLoadingState.Loaded
                    : DataLoadingState.NotFound;
            }
            catch (OperationCanceledException)
            {
                this._loadingState = DataLoadingState.Cancelled;
                throw;
            }
            catch (Exception ex)
            {
                this._loadingState = DataLoadingState.Error;
                this.Logger?.LogError(ex, $"Could not load {this.Type.FullName} with {this.Id}: {ex.Message}{Environment.NewLine}{ex.StackTrace}");
                await this.InvokeAsync(() => this.ModalService.ShowMessageAsync(Resources.Error, Resources.LoadingErrorCheckLog)).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // expected when the page is getting disposed.
        }
        catch (TargetInvocationException ex) when (ex.InnerException is ObjectDisposedException)
        {
            // See ObjectDisposedException.
        }
        catch (ObjectDisposedException)
        {
            // Happens when the user navigated away (shouldn't happen with the modal loading indicator, but we check it anyway).
            // It would be great to have an async api with cancellation token support in the persistence layer
            // For the moment, we swallow the exception
        }
        catch (OwnerNotFoundException) when (this.ShowsMissingOwner)
        {
            this._model = null;
            this._persistenceContext = null;
            this._isOwningContext = false;
            this._loadingState = DataLoadingState.NotFound;
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger?.LogError(ex, "Unexpected error when loading data.");
        }
    }
}