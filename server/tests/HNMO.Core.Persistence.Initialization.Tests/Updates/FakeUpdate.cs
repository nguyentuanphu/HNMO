// <copyright file="FakeUpdate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Updates;

/// <summary>An update which only notes that it ran.</summary>
/// <param name="key">The key.</param>
/// <param name="log">Gets what happens.</param>
[Guid("5B0E2B0C-3F0F-4E65-8B51-7C0E0B1B6A01")]
internal class FakeUpdate(Guid key, List<string> log) : IConfigurationUpdatePlugIn
{
    /// <inheritdoc />
    public Guid Key => key;

    /// <inheritdoc />
    public string DataInitializationKey { get; init; } = "season6";

    /// <inheritdoc />
    public string Name { get; init; } = "Update";

    /// <inheritdoc />
    public string Description => "Test";

    /// <inheritdoc />
    public bool IsMandatory { get; init; } = true;

    /// <inheritdoc />
    public DateTime CreatedAt { get; init; }

    /// <inheritdoc />
    public DateTime UpdatedAt { get; init; }

    /// <inheritdoc />
    public bool RunsOnNewDatabase { get; init; }

    /// <inheritdoc />
    public int Version { get; init; } = 1;

    /// <inheritdoc />
    public IEnumerable<UpdateDependency> DependsOn { get; init; } = [];

    /// <summary>Gets the error while it runs.</summary>
    public Exception? Error { get; init; }

    /// <summary>Gets what happens.</summary>
    protected List<string> Log => log;

    /// <inheritdoc />
    public ValueTask ApplyUpdateAsync(IContext context, GameConfiguration gameConfiguration)
    {
        this.Note("apply", this.Error);
        var note = context.CreateNew<ConfigurationUpdate>();
        (note.Key, note.Version, note.InstalledAt) = (key, this.Version, DateTime.UtcNow);
        return default;
    }

    /// <summary>Notes that something happens.</summary>
    /// <param name="what">What happens.</param>
    /// <param name="error">The error, if there is one.</param>
    protected void Note(string what, Exception? error)
    {
        log.Add($"{what}:{key}" + (error is null ? string.Empty : $" (throws {error.GetType().Name})"));
        if (error is not null)
        {
            throw error;
        }
    }
}
