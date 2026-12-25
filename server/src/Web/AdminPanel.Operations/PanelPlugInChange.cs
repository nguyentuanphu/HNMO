// <copyright file="PanelPlugInChange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>What happens to one plug-in.</summary>
/// <param name="PluginId">The plug-in.</param>
/// <param name="Before">The state before.</param>
/// <param name="After">The state after.</param>
public sealed record PanelPlugInChange(Guid PluginId, PanelPlugInState Before, PanelPlugInState After);
