// <copyright file="UpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;

/// <summary>Base of the updates. It notes in the database what was installed.</summary>
public abstract class UpdatePlugInBase : IConfigurationUpdatePlugIn
{
    /// <inheritdoc />
    public Guid Key => this.GetType().GUID;

    /// <inheritdoc />
    public abstract string DataInitializationKey { get; }

    /// <inheritdoc />
    public abstract string Name { get; }

    /// <inheritdoc />
    public abstract string Description { get; }

    /// <inheritdoc />
    public abstract bool IsMandatory { get; }

    /// <inheritdoc />
    public abstract DateTime CreatedAt { get; }

    /// <inheritdoc />
    public virtual DateTime UpdatedAt => this.CreatedAt;

    /// <inheritdoc />
    public virtual bool RunsOnNewDatabase => false;

    /// <inheritdoc />
    public virtual int Version => 1;

    /// <inheritdoc />
    public virtual IEnumerable<UpdateDependency> DependsOn => [];

    /// <inheritdoc />
    /// <remarks>Selects the highest-version row for this key with <see cref="ConfigurationUpdate.InstalledAt"/> set, matching <see cref="DataUpdateService"/>.</remarks>
    public async ValueTask ApplyUpdateAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var note = (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false))
            .Where(x => x.Key == this.Key && x.InstalledAt is not null)
            .MaxBy(x => x.Version);
        await this.ApplyAsync(context, gameConfiguration, note?.Version).ConfigureAwait(false);
        UpdateNote.Write(note ?? context.CreateNew<ConfigurationUpdate>(), this);
    }

    /// <summary>Changes the data.</summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The configuration of the game.</param>
    /// <param name="installedVersion">The version which was noted before, if there is one.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration, int? installedVersion) => this.ApplyAsync(context, gameConfiguration);

    /// <summary>Changes the data.</summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The configuration of the game.</param>
    /// <returns>The task.</returns>
    protected abstract ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration);

    /// <summary>Adds an attribute to the configuration, if it isn't there.</summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The configuration of the game.</param>
    /// <param name="attribute">The attribute.</param>
    /// <returns><c>true</c>, if it was added.</returns>
    protected bool AddStatIfNotExists(IContext context, GameConfiguration gameConfiguration, AttributeDefinition attribute)
    {
        if (gameConfiguration.Attributes.Any(x => x.Id == attribute.Id))
        {
            return false;
        }

        var added = (AttributeDefinition)context.CreateNewWithId(typeof(AttributeDefinition), attribute.Id);
        (added.Designation, added.Description, added.MaximumValue) = (attribute.Designation, attribute.Description, attribute.MaximumValue);
        gameConfiguration.Attributes.Add(added);
        return true;
    }
}
