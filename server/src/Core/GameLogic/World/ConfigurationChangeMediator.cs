// <copyright file="ConfigurationChangeMediator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Brings changes of the stored configuration to the objects which depend on it.</summary>
/// <param name="getConfiguration">Gets the configuration with which the game runs. Changed objects refer to the objects in it.</param>
/// <param name="logger">The logger.</param>
/// <remarks>Unconfirmed: without a function for the change, the values are taken over at once; if a configuration is deleted, its registrations end.</remarks>
public sealed class ConfigurationChangeMediator(Func<GameConfiguration?> getConfiguration, ILogger<ConfigurationChangeMediator> logger) : IConfigurationChangeMediator, IConfigurationChangeMediatorListener
{
    private readonly Lock _lock = new();
    private readonly List<Registration> _registrations = [];

    /// <inheritdoc />
    public IDisposable RegisterObject<TConfig, T>(TConfig config, T obj, Func<Action, TConfig, T, ValueTask>? onChange = null, Func<TConfig, T, ValueTask>? onDelete = null)
        where TConfig : class
        where T : class
        => this.Register(new(this, typeof(TConfig), config.GetId())
        {
            OnChange = changed =>
            {
                Action apply = () => this.Apply(config, changed);
                if (onChange is not null)
                {
                    return onChange(apply, config, obj);
                }

                apply();
                return default;
            },
            OnDelete = () => onDelete?.Invoke(config, obj) ?? default,
        });

    /// <inheritdoc />
    public IDisposable RegisterForNew<TConfig, T>(T obj, Func<TConfig, T, ValueTask> onNewConfig)
        where TConfig : class
        where T : class
        => this.Register(new(this, typeof(TConfig), null) { OnNew = added => onNewConfig((TConfig)added, obj) });

    /// <inheritdoc />
    public ValueTask ConfigurationChangedAsync(Type type, Guid id, object configuration)
        => this.TellAsync(x => x.Id == id && x.Type.IsInstanceOfType(configuration), x => x.OnChange(configuration));

    /// <inheritdoc />
    public ValueTask ConfigurationAddedAsync(Type type, Guid id, object configuration)
        => this.TellAsync(x => x.Id is null && x.Type.IsInstanceOfType(configuration), x => x.OnNew(configuration));

    /// <inheritdoc />
    public ValueTask ConfigurationRemovedAsync(Type type, Guid id)
        => this.TellAsync(
            x => x.Id == id && x.Type.IsAssignableFrom(type),
            async x =>
            {
                x.Dispose();
                await x.OnDelete().ConfigureAwait(false);
            });

    private void Apply(object config, object changed)
    {
        if (ReferenceEquals(config, changed))
        {
            return;
        }

        if (config is IAssignable assignable && getConfiguration() is { } configuration)
        {
            assignable.AssignValuesOf(changed, configuration);
        }
        else
        {
            logger.LogWarning("The changed values of {Configuration} can't be taken over while the game runs.", config);
        }
    }

    private Registration Register(Registration registration)
    {
        lock (this._lock)
        {
            this._registrations.Add(registration);
        }

        return registration;
    }

    private async ValueTask TellAsync(Predicate<Registration> isConcerned, Func<Registration, ValueTask> action)
    {
        List<Registration> concerned;
        lock (this._lock)
        {
            concerned = this._registrations.FindAll(isConcerned);
        }

        foreach (var registration in concerned)
        {
            try
            {
                await action(registration).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The others have to know it, too.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                logger.LogError(exception, "A change of a configuration of the type {Type} couldn't be taken over.", registration.Type.Name);
            }
        }
    }

    private sealed class Registration(ConfigurationChangeMediator owner, Type type, Guid? id) : IDisposable
    {
        public Type Type => type;

        /// <summary>Gets the identifier of the configuration; <c>null</c> for all new ones.</summary>
        public Guid? Id => id;

        public Func<object, ValueTask> OnChange { get; init; } = _ => default;

        public Func<object, ValueTask> OnNew { get; init; } = _ => default;

        public Func<ValueTask> OnDelete { get; init; } = () => default;

        public void Dispose()
        {
            lock (owner._lock)
            {
                owner._registrations.Remove(this);
            }
        }
    }
}
