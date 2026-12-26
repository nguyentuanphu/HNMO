// <copyright file="PlugInController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Form.Modal;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Properties;

/// <summary>
/// A scoped controller to manage plugins.
/// </summary>
public class PlugInController : IDataService<PlugInConfigurationViewItem>, ISupportDataChangedNotification
{
    private readonly IDataSource<GameConfiguration> _dataSource;
    private readonly IModalService _modalService;
    private readonly IPersistenceContextProvider _persistenceContextProvider;
    private readonly PluginWriteOperations _operations;
    private readonly IToastService _toast;

    private Guid _pointFilter;
    private string _nameFilter = string.Empty;
    private string _typeFilter = string.Empty;
    private PlugInActiveFilter _activeFilter;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlugInController" /> class.
    /// </summary>
    /// <param name="dataSource">The data source.</param>
    /// <param name="modalService">The modal service.</param>
    /// <param name="persistenceContextProvider">The persistence context provider.</param>
    /// <param name="operations">The shared authorized plugin operations.</param>
    /// <param name="toast">The error presentation service.</param>
    public PlugInController(IDataSource<GameConfiguration> dataSource, IModalService modalService, IPersistenceContextProvider persistenceContextProvider, PluginWriteOperations operations, IToastService toast)
    {
        this._dataSource = dataSource;
        this._modalService = modalService;
        this._persistenceContextProvider = persistenceContextProvider;
        this._operations = operations;
        this._toast = toast;
    }

    /// <inheritdoc />
    public event EventHandler? DataChanged;

    /// <summary>
    /// Gets or sets the name filter.
    /// </summary>
    public string NameFilter
    {
        get => this._nameFilter;
        set
        {
            this._nameFilter = value;
            this.DataChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Gets or sets the type filter.
    /// </summary>
    public string TypeFilter
    {
        get => this._typeFilter;
        set
        {
            this._typeFilter = value;
            this.DataChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Gets or sets the extension point filter.
    /// </summary>
    public Guid PointFilter
    {
        get => this._pointFilter;
        set
        {
            this._pointFilter = value;
            this.DataChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Gets or sets the filter for the active state of the plugins.
    /// </summary>
    public PlugInActiveFilter ActiveFilter
    {
        get => this._activeFilter;
        set
        {
            this._activeFilter = value;
            this.DataChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Applies all four filter values at once and raises <see cref="DataChanged"/> at most once.
    /// </summary>
    /// <param name="nameFilter">The name filter.</param>
    /// <param name="typeFilter">The type filter.</param>
    /// <param name="pointFilter">The extension point filter.</param>
    /// <param name="activeFilter">The active state filter.</param>
    public void ApplyFilters(string nameFilter, string typeFilter, Guid pointFilter, PlugInActiveFilter activeFilter)
    {
        if (this._nameFilter == nameFilter
            && this._typeFilter == typeFilter
            && this._pointFilter == pointFilter
            && this._activeFilter == activeFilter)
        {
            return;
        }

        this._nameFilter = nameFilter;
        this._typeFilter = typeFilter;
        this._pointFilter = pointFilter;
        this._activeFilter = activeFilter;
        this.DataChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Gets the extension points.
    /// </summary>
    public List<PlugInPointViewItem> ExtensionPoints
    {
        get
        {
            var groupedPlugIns = GetPluginTypes().GroupBy(GetPlugInExtensionPointType);

            var result = groupedPlugIns.Select(group =>
            {
                var dto = new PlugInPointViewItem
                {
                    PlugInCount = group.Count(),
                    Id = group.Key?.GUID ?? default,
                };

                var plugInPoint = group.Key?.GetCustomAttribute<PlugInPointAttribute>();
                var customContainer = group.Key?.GetCustomAttribute<CustomPlugInContainerAttribute>();
                if (plugInPoint != null)
                {
                    dto.Name = PlugInPointCaption.Get(plugInPoint.Name);
                }
                else if (customContainer != null)
                {
                    dto.Name = PlugInPointCaption.Get(customContainer.Name);
                }
                else
                {
                    dto.Name = "N/A";
                }

                return dto;
            }).ToList();

            return result;
        }
    }

    /// <inheritdoc />
    public async Task<List<PlugInConfigurationViewItem>> GetAsync(int offset, int count)
    {
        var result = new List<PlugInConfigurationViewItem>();

        try
        {
            var gameConfiguration = await this._dataSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(true);
            var allPlugIns = GetPluginTypes().ToDictionary(t => t.GUID, t => t);
            var sharedOverrides = SharedPlugInSettingsRegistry.Current is { } store
                ? (await store.GetAllAsync().ConfigureAwait(true)).ToDictionary(r => r.TypeId)
                : null;

            var rest = count - result.Count;

            result.AddRange(this.GetPluginsOfConfig(offset, allPlugIns, gameConfiguration, rest, sharedOverrides));
        }
        catch (NotImplementedException)
        {
            // Ignored.
        }

        return result;
    }

    /// <summary>
    /// Gets the plug-in by identifier.
    /// </summary>
    /// <param name="id">The identifier of the saved settings, or the one of the plug-in itself, which pages use for their links.</param>
    /// <returns>The plug-in view item, if found.</returns>
    public async Task<PlugInConfigurationViewItem?> GetByIdAsync(Guid id)
    {
        try
        {
            var gameConfiguration = await this._dataSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(true);
            var allPlugIns = GetPluginTypes().ToDictionary(t => t.GUID, t => t);

            var config = gameConfiguration.PlugInConfigurations.FirstOrDefault(c => c.GetId() == id || c.TypeId == id);
            if (config != null && allPlugIns.TryGetValue(config.TypeId, out var plugInType))
            {
                bool? activeOverride = null;
                string? settingsOverride = null;
                if (SharedPlugInSettingsCatalog.IsShared(config.TypeId) && SharedPlugInSettingsRegistry.Current is not null)
                {
                    var shared = await SharedPlugInSettingsAccess
                        .ReadRawAsync(null, config.TypeId, null, default)
                        .ConfigureAwait(true);
                    if (shared.Exists)
                    {
                        activeOverride = shared.IsActive;
                        settingsOverride = shared.CustomConfiguration;
                    }
                }

                return BuildConfigurationDto(plugInType, gameConfiguration, config, activeOverride, settingsOverride);
            }
        }
        catch (NotImplementedException)
        {
            // Ignored.
        }

        return null;
    }

    /// <summary>
    /// Activates the plugin of the specified view item.
    /// </summary>
    /// <param name="item">The item.</param>
    public ValueTask ActivateAsync(PlugInConfigurationViewItem item)
    {
        return this.ChangeActiveFlagAsync(item, true);
    }

    /// <summary>
    /// Deactivates the plugin of the specified view item.
    /// </summary>
    /// <param name="item">The item.</param>
    public ValueTask DeactivateAsync(PlugInConfigurationViewItem item)
    {
        return this.ChangeActiveFlagAsync(item, false);
    }

    /// <summary>
    /// Shows the custom plugin configuration in a modal dialog.
    /// </summary>
    /// <param name="item">The item.</param>
    public async Task ShowPlugInConfigAsync(PlugInConfigurationViewItem item)
    {
        if (item.ConfigurationType is null)
        {
            throw new ArgumentException($"{nameof(item.ConfigurationType)} must not be null.", nameof(item));
        }

        var persisted = await this.GetPersistedConfigurationAsync(item).ConfigureAwait(true);

        var referenceResolver = new ByDataSourceReferenceHandler(this._dataSource);

        var configuration = persisted.GetConfiguration(item.ConfigurationType, referenceResolver)
                            ?? Activator.CreateInstance(item.ConfigurationType);
        var parameters = new ModalParameters();
        parameters.Add(nameof(ModalCreateNew<object>.Item), configuration!);
        parameters.Add(nameof(ModalCreateNew<object>.PersistenceContext), await this._dataSource.GetContextAsync().ConfigureAwait(true));
        var options = new ModalOptions
        {
            DisableBackgroundCancel = true,
            Size = ModalSize.Large,
        };

        var modal = this._modalService.Show(
            typeof(ModalCreateNew<>).MakeGenericType(item.ConfigurationType),
            item.PlugInName ?? string.Empty,
            parameters,
            options);

        var result = await modal.Result.ConfigureAwait(false);
        if (!result.Cancelled)
        {
            try
            {
                var serialized = new PlugInConfiguration();
                serialized.SetConfiguration(configuration!, referenceResolver);
                var json = serialized.CustomConfiguration ?? "{}";
                var preview = await this._operations.ReplaceFromPanelAsync(item.TypeId, configuration!, json, false, null, default).ConfigureAwait(false);
                await this._operations.ReplaceFromPanelAsync(item.TypeId, configuration!, json, true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);
                this.DataChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (AdminOperationException exception)
            {
                this._toast.ShowError(exception.Message);
            }
        }
    }

    /// <summary>
    /// Builds the view item of a plugin configuration.
    /// </summary>
    /// <param name="plugInType">Type of the plugin.</param>
    /// <param name="gameConfiguration">The game configuration to which the plugin configuration belongs.</param>
    /// <param name="plugInConfiguration">The plugin configuration.</param>
    /// <param name="activeOverride">Optional active state override from the shared plug-in settings store.</param>
    /// <returns>The view item of the plugin configuration.</returns>
    internal static PlugInConfigurationViewItem BuildConfigurationDto(Type plugInType, GameConfiguration gameConfiguration, PlugInConfiguration plugInConfiguration, bool? activeOverride = null, string? settingsOverride = null)
    {
        var configurationType = plugInType.GetCustomConfigurationType();
        var plugInAttribute = plugInType.GetCustomAttribute<DisplayAttribute>();
        var plugInPoint = plugInType.GetInterfaces().FirstOrDefault(i => i.GetCustomAttribute<PlugInPointAttribute>() != null)?.GetCustomAttribute<PlugInPointAttribute>();
        var customPlugInContainer = plugInType.GetInterfaces().FirstOrDefault(i => i.GetCustomAttribute<CustomPlugInContainerAttribute>() != null)?.GetCustomAttribute<CustomPlugInContainerAttribute>();

        var viewItem = new PlugInConfigurationViewItem(plugInConfiguration)
        {
            Id = plugInConfiguration.GetId(),
            GameConfigurationId = gameConfiguration.GetId(),
            CustomPlugInSource = plugInConfiguration.CustomPlugInSource,
            ExternalAssemblyName = plugInConfiguration.ExternalAssemblyName,
            IsActive = (activeOverride ?? plugInConfiguration.IsActive) && IsEnabledInSettings(configurationType, settingsOverride ?? plugInConfiguration.CustomConfiguration),
            ConfigurationType = configurationType,
            TypeId = plugInConfiguration.TypeId,
            TypeName = plugInType.FullName,
            PlugInName = plugInAttribute?.GetName(),
            PlugInDescription = plugInAttribute?.GetDescription(),
        };

        if (plugInPoint != null)
        {
            viewItem.PlugInPointName = PlugInPointCaption.Get(plugInPoint.Name);
            viewItem.PlugInPointDescription = PlugInPointCaption.Get(plugInPoint.Description);
        }
        else if (customPlugInContainer != null)
        {
            var customPlugInInterface = plugInType.GetInterfaces().FirstOrDefault(intf => intf.GetInterfaces().Any(i => i.GetCustomAttribute<CustomPlugInContainerAttribute>() != null));
            viewItem.PlugInPointName = customPlugInInterface is null ? PlugInPointCaption.Get(customPlugInContainer.Name) : $"{PlugInPointCaption.Get(customPlugInContainer.Name)} - {customPlugInInterface.Name}";
            viewItem.PlugInPointDescription = PlugInPointCaption.Get(customPlugInContainer.Description);
        }
        else
        {
            viewItem.PlugInPointName = "N/A";
            viewItem.PlugInPointDescription = "N/A";
        }

        return viewItem;
    }

    private static SharedPlugInSettingRecord? GetShared(PlugInConfiguration configuration, IReadOnlyDictionary<Guid, SharedPlugInSettingRecord>? sharedOverrides)
        => sharedOverrides is not null && SharedPlugInSettingsCatalog.IsShared(configuration.TypeId) ? sharedOverrides.GetValueOrDefault(configuration.TypeId) : null;

    /// <summary>
    /// Determines whether the settings of a plug-in leave it on. Some have an "Enabled" of their own, and work only when both are on.
    /// </summary>
    /// <param name="configurationType">The type of the settings.</param>
    /// <param name="settings">The saved settings.</param>
    /// <returns><c>false</c>, if the settings say that it's off.</returns>
    private static bool IsEnabledInSettings(Type? configurationType, string? settings)
    {
        if (configurationType?.GetProperty("Enabled") is not { } enabledProperty || enabledProperty.PropertyType != typeof(bool) || string.IsNullOrWhiteSpace(settings))
        {
            return true;
        }

        try
        {
            return JsonNode.Parse(settings) is not JsonObject values
                || (values["Enabled"] is JsonValue value && value.TryGetValue<bool>(out var enabled)
                    ? enabled
                    : enabledProperty.GetValue(Activator.CreateInstance(configurationType)) is true);
        }
        catch (JsonException)
        {
            return true;
        }
    }

    private static IEnumerable<Type> GetPluginTypes()
    {
        return AppDomain.CurrentDomain.GetAssemblies().SelectMany(assembly =>
        {
            try
            {
                return assembly.DefinedTypes.Where(type => type.GetCustomAttribute<PlugInAttribute>() != null);
            }
            catch (ReflectionTypeLoadException)
            {
                return Enumerable.Empty<Type>();
            }
        });
    }

    private static string GetPlugInName(Type plugInType)
    {
        return plugInType.GetCustomAttribute<DisplayAttribute>()?.GetName() ?? plugInType.Name;
    }

    private static Type? GetPlugInExtensionPointType(Type plugInType)
    {
        var plugInPoint = plugInType.GetInterfaces().FirstOrDefault(i => i.GetCustomAttribute<PlugInPointAttribute>() != null);
        var customPlugInContainer = plugInType.GetInterfaces().FirstOrDefault(i => i.GetCustomAttribute<CustomPlugInContainerAttribute>() != null);
        return plugInPoint ?? customPlugInContainer;
    }

    private IEnumerable<PlugInConfigurationViewItem> GetPluginsOfConfig(int offset, Dictionary<Guid, Type> allPlugIns, GameConfiguration gameConfig, int rest, IReadOnlyDictionary<Guid, SharedPlugInSettingRecord>? sharedOverrides)
    {
        IEnumerable<PlugInConfigurationViewItem> GetRange(IEnumerable<PlugInConfiguration> plugInConfigurations, int actualOffset, int count)
        {
            foreach (var plugInConfiguration in plugInConfigurations.Skip(actualOffset).Take(count))
            {
                if (!allPlugIns.TryGetValue(plugInConfiguration.TypeId, out var plugInType))
                {
                    continue;
                }

                var shared = GetShared(plugInConfiguration, sharedOverrides);
                yield return BuildConfigurationDto(plugInType, gameConfig, plugInConfiguration, shared?.IsActive, shared?.CustomConfiguration);
            }
        }

        var configurations = this.GetConfigurations(allPlugIns, gameConfig, sharedOverrides);
        return GetRange(configurations, offset, rest);
    }

    private IEnumerable<PlugInConfiguration> GetConfigurations(Dictionary<Guid, Type> allPlugIns, GameConfiguration gameConfig, IReadOnlyDictionary<Guid, SharedPlugInSettingRecord>? sharedOverrides)
    {
        IEnumerable<PlugInConfiguration> all = gameConfig.PlugInConfigurations;
        if (sharedOverrides is { Count: > 0 })
        {
            var localIds = new HashSet<Guid>(gameConfig.PlugInConfigurations.Select(c => c.TypeId));
            var synthetic = sharedOverrides.Values
                .Where(r => SharedPlugInSettingsCatalog.IsShared(r.TypeId) && !localIds.Contains(r.TypeId))
                .Select(r => new PlugInConfiguration
                {
                    TypeId = r.TypeId,
                    IsActive = r.IsActive,
                    CustomConfiguration = r.CustomConfiguration,
                });
            all = all.Concat(synthetic);
        }

        return all.Where(c => allPlugIns.TryGetValue(c.TypeId, out var plugInType)
                              && this.FilterByPoint(plugInType)
                              && this.FilterByName(plugInType)
                              && this.FilterByTypeName(plugInType)
                              && this.FilterByActiveState(plugInType, c, sharedOverrides))
            .OrderBy(p => p.CustomConfiguration is null); // First the ones which can be configured
    }

    private async ValueTask ChangeActiveFlagAsync(PlugInConfigurationViewItem item, bool value)
    {
        try
        {
            var preview = await this._operations.SetActiveAsync(item.TypeId, value, false, null, default).ConfigureAwait(false);
            if (!await this._modalService.ShowQuestionAsync(Resources.Change, string.Format(value ? Resources.SwitchOnQuestion : Resources.SwitchOffQuestion, item.PlugInName ?? item.TypeName)).ConfigureAwait(false))
            {
                return;
            }

            if (value && await this.SwitchOnInSettingsAsync(item).ConfigureAwait(false))
            {
                preview = await this._operations.SetActiveAsync(item.TypeId, value, false, null, default).ConfigureAwait(false);
            }

            await this._operations.SetActiveAsync(item.TypeId, value, true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);
            this.DataChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (AdminOperationException exception)
        {
            this._toast.ShowError(exception.Message);
        }
    }

    /// <summary>
    /// Switches a plug-in on in its settings as well, when its own page saved it as off there. Without this it would stay off.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if the settings were changed.</returns>
    private async ValueTask<bool> SwitchOnInSettingsAsync(PlugInConfigurationViewItem item)
    {
        var persisted = await this.GetPersistedConfigurationAsync(item).ConfigureAwait(false);
        if (IsEnabledInSettings(item.ConfigurationType, persisted.CustomConfiguration))
        {
            return false;
        }

        var values = JsonNode.Parse(persisted.CustomConfiguration!)!.AsObject();
        values["Enabled"] = true;
        var json = values.ToJsonString();
        var configuration = new PlugInConfiguration { CustomConfiguration = json }.GetConfiguration(item.ConfigurationType!, new ByDataSourceReferenceHandler(this._dataSource))!;
        var preview = await this._operations.ReplaceFromPanelAsync(item.TypeId, configuration, json, false, null, default).ConfigureAwait(false);
        await this._operations.ReplaceFromPanelAsync(item.TypeId, configuration, json, true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Loads the persisted plugin settings without modifying the shared graphical editor context.
    /// </summary>
    /// <remarks>
    /// The data source keeps the configuration which it loaded first, but a plugin may change its own
    /// configuration on the game server, e.g. the bot feature clears its "Reset bots" flag after a reset.
    /// Without refreshing, the dialog would show the outdated values, and saving it would write them back.
    /// </remarks>
    /// <param name="item">The item.</param>
    /// <returns>The detached persisted configuration, or the supplied configuration for unsupported providers.</returns>
    private async ValueTask<PlugInConfiguration> GetPersistedConfigurationAsync(PlugInConfigurationViewItem item)
    {
        try
        {
            if (SharedPlugInSettingsCatalog.IsShared(item.TypeId) && SharedPlugInSettingsRegistry.Current is not null)
            {
                var shared = await SharedPlugInSettingsAccess
                    .ReadRawAsync(this._persistenceContextProvider, item.TypeId, null, default)
                    .ConfigureAwait(true);
                if (shared.Exists)
                {
                    return new PlugInConfiguration
                    {
                        TypeId = item.TypeId,
                        IsActive = shared.IsActive,
                        CustomConfiguration = shared.CustomConfiguration,
                    };
                }
            }

            using var context = this._persistenceContextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
            if (await context.GetByIdAsync<PlugInConfiguration>(item.Id).ConfigureAwait(true) is { } persisted)
            {
                return persisted;
            }
        }
        catch (NotImplementedException)
        {
            // Ignored.
        }

        return item.Configuration;
    }

    private bool FilterByTypeName(Type plugInType)
    {
        return string.IsNullOrWhiteSpace(this.TypeFilter) || (plugInType.FullName ?? plugInType.Name).Contains(this.TypeFilter, StringComparison.InvariantCultureIgnoreCase);
    }

    private bool FilterByName(Type plugInType)
    {
        if (string.IsNullOrWhiteSpace(this.NameFilter))
        {
            return true;
        }

        var description = plugInType.GetCustomAttribute<DisplayAttribute>()?.GetDescription();
        return GetPlugInName(plugInType).Contains(this.NameFilter, StringComparison.InvariantCultureIgnoreCase)
            || (description?.Contains(this.NameFilter, StringComparison.InvariantCultureIgnoreCase) ?? false);
    }

    private bool FilterByActiveState(Type plugInType, PlugInConfiguration configuration, IReadOnlyDictionary<Guid, SharedPlugInSettingRecord>? sharedOverrides)
    {
        if (this.ActiveFilter is not (PlugInActiveFilter.Active or PlugInActiveFilter.Inactive))
        {
            return true;
        }

        var shared = GetShared(configuration, sharedOverrides);
        var isActive = (shared?.IsActive ?? configuration.IsActive)
            && IsEnabledInSettings(plugInType.GetCustomConfigurationType(), shared?.CustomConfiguration ?? configuration.CustomConfiguration);
        return this.ActiveFilter switch
        {
            PlugInActiveFilter.Active => isActive,
            PlugInActiveFilter.Inactive => !isActive,
            _ => true,
        };
    }

    private bool FilterByPoint(Type plugInType)
    {
        return this.PointFilter == Guid.Empty || this.PointFilter == GetPlugInExtensionPointType(plugInType)?.GUID;
    }
}
