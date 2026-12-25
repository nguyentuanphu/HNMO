// <copyright file="HostAgreementTestSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Moq;

/// <summary>The host settings of a server whose host accepted the current agreement, for tests of other things.</summary>
internal static class HostAgreementTestSettings
{
    private static readonly Lazy<string> AcceptedFolder = new(() =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-agreement-accepted-tests");
        Directory.CreateDirectory(folder);
        if (HostAgreementLog.FindCurrent(folder) is null)
        {
            HostAgreementLog.Append(folder, HostAgreementAcceptance.OfCurrentText("en", HostAgreementVia.Offline, "admin"));
        }

        return folder;
    });

    /// <summary>Gets the settings service of a save folder.</summary>
    /// <param name="saveFolder">The save folder.</param>
    /// <returns>The service.</returns>
    public static IHostSettingsService In(string saveFolder)
        => Mock.Of<IHostSettingsService>(s => s.SettingsFilePath == Path.Combine(saveFolder, HostSettingsStore.FileName) && s.Load() == new HostSettings());

    /// <summary>Gets the settings service of a save folder with an acceptance.</summary>
    /// <returns>The service.</returns>
    public static IHostSettingsService Accepted() => In(AcceptedFolder.Value);
}
