// <copyright file="IConfigurationChangeMediator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Tells running objects that the stored configuration behind them has changed.</summary>
public interface IConfigurationChangeMediator
{
    /// <summary>Lets an object know when its configuration changes.</summary>
    /// <typeparam name="TConfig">The type of the configuration.</typeparam>
    /// <typeparam name="T">The type of the object.</typeparam>
    /// <param name="config">The configuration on which the object depends.</param>
    /// <param name="obj">The object.</param>
    /// <param name="onChange">Is called for a change. Its first parameter takes over the changed values.</param>
    /// <param name="onDelete">Is called after the configuration was deleted.</param>
    /// <returns>Ends the registration when it's disposed.</returns>
    IDisposable RegisterObject<TConfig, T>(TConfig config, T obj, Func<Action, TConfig, T, ValueTask>? onChange = null, Func<TConfig, T, ValueTask>? onDelete = null)
        where TConfig : class
        where T : class;

    /// <summary>Lets an object know about every new configuration of a type.</summary>
    /// <typeparam name="TConfig">The type of the configuration.</typeparam>
    /// <typeparam name="T">The type of the object.</typeparam>
    /// <param name="obj">The object.</param>
    /// <param name="onNewConfig">Is called for each new configuration.</param>
    /// <returns>Ends the registration when it's disposed.</returns>
    IDisposable RegisterForNew<TConfig, T>(T obj, Func<TConfig, T, ValueTask> onNewConfig)
        where TConfig : class
        where T : class;
}
