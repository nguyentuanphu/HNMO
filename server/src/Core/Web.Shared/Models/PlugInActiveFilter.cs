// <copyright file="PlugInActiveFilter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Models;

/// <summary>Filter options for plug-in active state.</summary>
public enum PlugInActiveFilter
{
    /// <summary>All plug-ins.</summary>
    All,

    /// <summary>Only active plug-ins.</summary>
    Active,

    /// <summary>Only inactive plug-ins.</summary>
    Inactive,
}
