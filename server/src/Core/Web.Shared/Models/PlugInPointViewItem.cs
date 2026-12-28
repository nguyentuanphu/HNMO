// <copyright file="PlugInPointViewItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Models;

/// <summary>View model for plug-in extension point entries (§1.1.1).</summary>
/// <param name="Id">The extension point GUID.</param>
/// <param name="Name">The localized extension point name.</param>
/// <param name="PlugInCount">Number of registered plug-ins.</param>
public sealed record PlugInPointViewItem(Guid Id, string Name, int PlugInCount);
