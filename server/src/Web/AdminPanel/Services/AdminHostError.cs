// <copyright file="AdminHostError.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;

/// <summary>
/// Converts unexpected exceptions into plain bilingual host messages while logging technical details.
/// Intentional server-written messages (<see cref="AdminOperationException"/>) are preserved as-is.
/// </summary>
public static class AdminHostError
{
    private static bool IsVi =>
        string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Logs <paramref name="ex"/> and returns a plain EN/VI message for the host, or the server's
    /// intentional <see cref="AdminOperationException.Message"/> when applicable.
    /// </summary>
    public static string ForHost(Exception ex, ILogger logger, string actionContext, string fallbackEn, string fallbackVi)
    {
        if (ex is AdminOperationException or ValidationException or IHostVisibleException)
        {
            logger.LogWarning(ex, "{Action}: {Reason}", actionContext, ex.Message);
            return ex.Message;
        }

        logger.LogError(ex, "{Action}", actionContext);
        return IsVi ? fallbackVi : fallbackEn;
    }

    /// <summary>
    /// Logs <paramref name="ex"/> and returns a default plain EN/VI action-failed message for the host.
    /// </summary>
    public static string ForHost(Exception ex, ILogger logger, string actionContext = "Admin panel action failed") =>
        ForHost(
            ex,
            logger,
            actionContext,
            "That action could not be completed. Check the server logs and try again.",
            "Không thể thực hiện thao tác này. Vui lòng kiểm tra nhật ký server và thử lại.");
}
