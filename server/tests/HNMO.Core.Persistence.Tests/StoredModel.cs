// <copyright file="StoredModel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests.Stored;

#pragma warning disable SA1402, SA1649 // Small classes for tests.

using HNMO.AttributeSystem;

/// <summary>Stands for the generated class.</summary>
public class Thing : Tests.Thing, IIdentifiable
{
    /// <inheritdoc />
    public Guid Id { get; set; }
}

/// <summary>Stands for the generated class.</summary>
public class CharacterClass : DataModel.Configuration.CharacterClass, IIdentifiable
{
    /// <inheritdoc />
    public Guid Id { get; set; }
}

/// <summary>Stands for the generated class.</summary>
/// <param name="definition">The definition.</param>
public class StatAttribute(AttributeDefinition definition) : HNMO.AttributeSystem.StatAttribute(definition, 0);

/// <summary>Stands for the generated class.</summary>
/// <param name="value">The value.</param>
/// <param name="definition">The definition.</param>
public class ConstValueAttribute(float value, AttributeDefinition definition) : HNMO.AttributeSystem.ConstValueAttribute(value, definition);

/// <summary>Has the same name as the class of the plug-ins.</summary>
public class PlugInConfiguration;

/// <summary>Has a name which only starts like it.</summary>
public class PlugInConfigurationExtra;
