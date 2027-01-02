// <copyright file="ApiKeyLifetime.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.ComponentModel.DataAnnotations;
using HNMO.Web.AdminPanel.Properties;

/// <summary>How long an API key can be used.</summary>
public enum ApiKeyLifetime
{
    /// <summary>Until somebody disables or deletes it.</summary>
    [Display(ResourceType = typeof(Resources), Name = nameof(Resources.ApiKeyNoEnd))]
    NoEnd,

    /// <summary>For 30 days.</summary>
    [Display(ResourceType = typeof(Resources), Name = nameof(Resources.ApiKeyDays30))]
    Days30,

    /// <summary>For 90 days.</summary>
    [Display(ResourceType = typeof(Resources), Name = nameof(Resources.ApiKeyDays90))]
    Days90,

    /// <summary>For 365 days.</summary>
    [Display(ResourceType = typeof(Resources), Name = nameof(Resources.ApiKeyDays365))]
    Days365,
}
