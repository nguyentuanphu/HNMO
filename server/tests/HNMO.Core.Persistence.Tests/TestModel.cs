// <copyright file="TestModel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

#pragma warning disable SA1402, SA1649 // Small classes for tests.

/// <summary>An object of the model.</summary>
public class Thing
{
    /// <summary>Gets or sets the name.</summary>
    public string? Name { get; set; }
}

/// <summary>A stored thing whose type has another name.</summary>
public class StoredThing : Thing, IIdentifiable
{
    /// <inheritdoc />
    public Guid Id { get; set; }
}

/// <summary>An entry of a dictionary.</summary>
public class StoredEntry : IDictionaryEntity<int, StoredThing>
{
    /// <inheritdoc />
    public int Key { get; set; }

    /// <inheritdoc />
    public Guid ValueId { get; set; }

    /// <inheritdoc />
    public StoredThing? Value { get; set; }
}
