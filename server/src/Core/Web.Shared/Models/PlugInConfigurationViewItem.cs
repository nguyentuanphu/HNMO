// <copyright file="PlugInConfigurationViewItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Models;

/// <summary>View model for plug-in configuration rows (§1.1.1).</summary>
/// <param name="Id">The plug-in configuration ID.</param>
/// <param name="Name">The plug-in display name.</param>
/// <param name="TypeName">The plug-in CLR type name.</param>
/// <param name="IsActive">Whether the plug-in is active.</param>
public sealed record PlugInConfigurationViewItem(Guid Id, string Name, string TypeName, bool IsActive);
