// <copyright file="MapEditorPageBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Reflection;
using HNMO.Web.AdminPanel.Services;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Shared;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.MapEditor;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

/// <summary>
/// The base class of the pages, which show an editor for all <see cref="GameConfiguration.Maps"/>.
/// It loads the maps, saves the changes and asks before discarding unsaved changes.
/// </summary>
/// <typeparam name="TEditor">The type of the editor component, which has the same parameters as the <see cref="MapEditor"/>.</typeparam>
public abstract class MapEditorPageBase<TEditor> : ComponentBase, IDisposable
    where TEditor : IComponent
{

    private List<GameMapDefinition>? _maps;
    private CancellationTokenSource? _disposeCts;
    private IContext? _context;
    private IDisposable? _navigationLockDisposable;
    private IChangeNotificationService? _notificationService;
    private bool _hasLocalChanges;

    /// <summary>
    /// Gets or sets the selected map identifier.
    /// </summary>
    [Parameter]
    public Guid SelectedMapId { get; set; }

    /// <summary>
    /// Gets the caption of the page.
    /// </summary>
    protected abstract string Caption { get; }

    /// <summary>Gets the localized purpose, changes and cautions for this map editor.</summary>
    protected abstract string HelpText { get; }

    /// <summary>
    /// Gets or sets the guard which checks the permission of the current user before saving.
    /// </summary>
    [Inject]
    private AdminPolicyGuard PolicyGuard { get; set; } = null!;

    /// <summary>
    /// Gets or sets the modal service.
    /// </summary>
    [Inject]
    private IModalService ModalService { get; set; } = null!;

    /// <summary>
    /// Gets or sets the loading overlay service.
    /// </summary>
    [Inject]
    private LoadingOverlayService LoadingOverlay { get; set; } = null!;

    /// <summary>
    /// Gets or sets the toast service.
    /// </summary>
    [Inject]
    private IToastService ToastService { get; set; } = null!;

    /// <summary>
    /// Gets or sets the game configuration source.
    /// </summary>
    [Inject]
    private IDataSource<GameConfiguration> GameConfigurationSource { get; set; } = null!;

    /// <summary>
    /// Gets or sets the logger.
    /// </summary>
    [Inject]
    private ILogger<MapEditorPageBase<TEditor>> Logger { get; set; } = null!;

    /// <summary>
    /// Gets or sets the navigation manager.
    /// </summary>
    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    /// <summary>
    /// Gets or sets the JavaScript runtime.
    /// </summary>
    [Inject]
    private IJSRuntime JavaScript { get; set; } = null!;

    /// <inheritdoc />
    public void Dispose()
    {
        this._disposeCts?.Cancel();
        this._disposeCts?.Dispose();
        this._disposeCts = null;

        this._navigationLockDisposable?.Dispose();
        this._navigationLockDisposable = null;
        if (this._notificationService is not null)
        {
            this._notificationService.PropertyChanged -= this.OnLocalModelChanged;
            this._notificationService = null;
        }
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenComponent<PageHelp>(0);
        builder.AddAttribute(1, nameof(PageHelp.Text), this.HelpText);
        builder.CloseComponent();

        if (this._maps is null)
        {
            return;
        }

        builder.OpenComponent<Breadcrumb>(4);
        builder.AddAttribute(5, nameof(Breadcrumb.Caption), this.Caption);
        builder.CloseComponent();

        if (this.SelectedMapId != Guid.Empty && this._maps.All(map => map.GetId() != this.SelectedMapId))
        {
            builder.OpenElement(6, "p");
            builder.AddAttribute(7, "class", "alert alert-warning");
            builder.AddAttribute(8, "role", "alert");
            builder.AddContent(9, Resources.PageNotFoundDescription);
            builder.CloseElement();
            return;
        }

        builder.OpenComponent<CascadingValue<IContext>>(10);
        builder.AddAttribute(11, nameof(CascadingValue<IContext>.Value), this._context);
        builder.AddAttribute(12, nameof(CascadingValue<IContext>.IsFixed), false);
        builder.AddAttribute(13, nameof(CascadingValue<IContext>.ChildContent), (RenderFragment)this.BuildEditorFragment);
        builder.CloseComponent();
    }

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        await (this._disposeCts?.CancelAsync() ?? Task.CompletedTask).ConfigureAwait(false);
        this._disposeCts?.Dispose();
        this._disposeCts = new CancellationTokenSource();

        this._context = await this.GameConfigurationSource
            .GetContextAsync(this._disposeCts.Token)
            .ConfigureAwait(false);

        await base.OnParametersSetAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender).ConfigureAwait(false);
        if (this._maps is null)
        {
            this._disposeCts ??= new CancellationTokenSource();
            var cts = this._disposeCts.Token;
            _ = Task.Run(() => this.LoadDataAsync(cts), cts);
        }
    }

    /// <inheritdoc />
    protected override Task OnInitializedAsync()
    {
        this._navigationLockDisposable = this.NavigationManager.RegisterLocationChangingHandler(this.OnBeforeInternalNavigationAsync);
        this._notificationService = this.ServiceProvider.GetService(typeof(IChangeNotificationService)) as IChangeNotificationService;
        if (this._notificationService is not null)
        {
            this._notificationService.PropertyChanged += this.OnLocalModelChanged;
        }

        return base.OnInitializedAsync();
    }

    private void OnLocalModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is GameMapDefinition or MonsterSpawnArea or EnterGate or ExitGate)
        {
            this._hasLocalChanges = true;
        }
    }

    private async ValueTask OnBeforeInternalNavigationAsync(LocationChangingContext context)
    {
        if (!await this.AllowChangeAsync().ConfigureAwait(false))
        {
            context.PreventNavigation();
        }
    }

    private async Task OnSelectedMapChangingAsync(MapChangingArgs eventArgs)
    {
        eventArgs.Cancel = !await this.AllowChangeAsync().ConfigureAwait(true);
        if (!eventArgs.Cancel)
        {
            this.SelectedMapId = eventArgs.NextMap;
        }
    }

    private async ValueTask<bool> AllowChangeAsync()
    {
        var cancellationToken = this._disposeCts?.Token ?? default;
        var persistenceContext = await this.GameConfigurationSource
            .GetContextAsync(cancellationToken)
            .ConfigureAwait(true);

        if (!this._hasLocalChanges || persistenceContext?.HasChanges is not true)
        {
            return true;
        }

        var isConfirmed = await this.JavaScript
            .InvokeAsync<bool>("window.confirm", cancellationToken, Resources.UnsavedChangesQuestion)
            .ConfigureAwait(true);

        if (!isConfirmed)
        {
            return false;
        }

        this._hasLocalChanges = false;
        await this.GameConfigurationSource.DiscardChangesAsync().ConfigureAwait(true);

        IDisposable? loadingOverlay = null;
        var showOverlayTask = this.InvokeAsync(() => loadingOverlay = this.LoadingOverlay.ShowLoadingIndicator());

        try
        {
            this._context = await this.GameConfigurationSource
                .GetContextAsync(cancellationToken)
                .ConfigureAwait(true);

            var gameConfig = await this.GameConfigurationSource
                .GetOwnerAsync(Guid.Empty, cancellationToken)
                .ConfigureAwait(false);

            this._maps = gameConfig.Maps.OrderBy(c => c.Number).ToList();
        }
        finally
        {
            await showOverlayTask.ConfigureAwait(false);
            loadingOverlay?.Dispose();
        }

        await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(false);

        return true;
    }

    private async Task LoadDataAsync(CancellationToken cancellationToken)
    {
        IDisposable? modal = null;
        var showModalTask = this.InvokeAsync(() => modal = this.LoadingOverlay.ShowLoadingIndicator());

        try
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                var gameConfig = await this.GameConfigurationSource
                    .GetOwnerAsync(Guid.Empty, cancellationToken)
                    .ConfigureAwait(false);

                try
                {
                    this._maps = gameConfig.Maps.OrderBy(c => c.Number).ToList();
                }
                catch (Exception ex)
                {
                    this.Logger.LogError(
                        ex,
                        "Could not load game maps: {Message}{NewLine}{StackTrace}",
                        AdminHostError.ForHost(ex, this.Logger, "Error during saving"),
                        Environment.NewLine,
                        ex.StackTrace);

                    await this.ModalService
                        .ShowMessageAsync(Resources.Error, Resources.CouldNotLoadMapDataCheckTheLogs)
                        .ConfigureAwait(false);
                }

                await showModalTask.ConfigureAwait(false);
                modal?.Dispose();
                await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(false);
            }
        }
        catch (TargetInvocationException ex) when (ex.InnerException is ObjectDisposedException)
        {
            // See ObjectDisposedException.
        }
        catch (ObjectDisposedException)
        {
            // Happens when the user navigated away. The persistence layer does not
            // yet have a cancellation token based async API so we swallow this.
        }
    }

    private async Task SaveChangesAsync()
    {
        if (!await this.PolicyGuard.IsAuthorizedAsync(AdminPolicies.Administrator).ConfigureAwait(true))
        {
            this.ToastService.ShowError(Resources.ChangeNotPermitted);
            return;
        }

        try
        {
            var context = await this.GameConfigurationSource.GetContextAsync().ConfigureAwait(true);
            var success = await context.SaveChangesAsync().ConfigureAwait(true);
            if (success)
            {
                this._hasLocalChanges = false;
            }
            var text = success ? Resources.SavedChanges : Resources.NoChangesToSave;
            this.ToastService.ShowSuccess(text);
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "MapEditorPageBase.SaveChangesAsync failed"));
        }
    }

    private void BuildEditorFragment(RenderTreeBuilder builder)
    {
        builder.OpenComponent<TEditor>(15);
        builder.AddAttribute(16, nameof(MapEditor.Maps), this._maps);
        builder.AddAttribute(17, nameof(MapEditor.SelectedMapId), this.SelectedMapId);
        builder.AddAttribute(18, nameof(MapEditor.OnValidSubmit), EventCallback.Factory.Create(this, this.SaveChangesAsync));
        builder.AddAttribute(
            19,
            nameof(MapEditor.SelectedMapChanging),
            EventCallback.Factory.Create<MapChangingArgs>(this, this.OnSelectedMapChangingAsync));
        builder.CloseComponent();
    }
}
