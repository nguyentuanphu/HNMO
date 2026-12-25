// <copyright file="PlugInConfigurationTypedContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;

/// <summary>The context for the type <see cref="PlugInConfiguration"/>.</summary>
/// <param name="options">The options.</param>
public sealed class PlugInConfigurationTypedContext(DbContextOptions options) : TypedContext(typeof(PlugInConfiguration), options);
