// <copyright file="ConfigurationChangeSwitch.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.Interfaces;

/// <summary>Passes changes of the settings on as soon as the servers are there.</summary>
/// <remarks>
/// The servers need the database, and the database tells its changes. Before the servers run, such as while the first data is written,
/// nobody has to know the changes.
/// </remarks>
public sealed class ConfigurationChangeSwitch : IConfigurationChangePublisher
{
    private volatile IConfigurationChangePublisher _target = IConfigurationChangePublisher.None;

    /// <summary>Begins to pass the changes on.</summary>
    /// <param name="target">Who gets them.</param>
    public void Connect(IConfigurationChangePublisher target) => this._target = target;

    /// <summary>Ends to pass the changes on.</summary>
    public void Disconnect() => this._target = IConfigurationChangePublisher.None;

    /// <inheritdoc />
    public Task ConfigurationChangedAsync(Type type, Guid id, object configuration) => this._target.ConfigurationChangedAsync(type, id, configuration);

    /// <inheritdoc />
    public Task ConfigurationAddedAsync(Type type, Guid id, object configuration) => this._target.ConfigurationAddedAsync(type, id, configuration);

    /// <inheritdoc />
    public Task ConfigurationRemovedAsync(Type type, Guid id) => this._target.ConfigurationRemovedAsync(type, id);
}
