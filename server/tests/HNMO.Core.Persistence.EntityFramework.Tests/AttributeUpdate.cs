// <copyright file="AttributeUpdate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Updates;

/// <summary>An update which adds an attribute.</summary>
[Guid("6B4B7C8D-24B6-4E27-9E0C-2C8C8C7B7D10")]
internal sealed class AttributeUpdate : UpdatePlugInBase
{
    /// <summary>The identifier of the attribute.</summary>
    public const string AttributeId = "22222222-2222-2222-2222-222222222222";

    /// <inheritdoc />
    public override string DataInitializationKey => "season6";

    /// <inheritdoc />
    public override string Name => "Attribute||vi=Thuộc tính";

    /// <inheritdoc />
    public override string Description => "Adds an attribute";

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override int Version => 3;

    /// <inheritdoc />
    public override DateTime CreatedAt { get; } = new(2026, 12, 25, 1, 2, 3, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        this.AddStatIfNotExists(context, gameConfiguration, new(new Guid(AttributeId), "New", "Description") { MaximumValue = 250.5f });
        return default;
    }
}
