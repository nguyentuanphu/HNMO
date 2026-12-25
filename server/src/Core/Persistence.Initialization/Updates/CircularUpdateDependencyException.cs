// <copyright file="CircularUpdateDependencyException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

/// <summary>An update needs itself, perhaps through others.</summary>
/// <param name="plugin">The update.</param>
public class CircularUpdateDependencyException(IConfigurationUpdatePlugIn plugin)
    : InvalidOperationException($"A circular dependency was detected involving update '{plugin.Name}'.");
