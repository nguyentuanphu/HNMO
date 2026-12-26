// <copyright file="InternetCheckService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Net.NetworkInformation;
using HNMO.GameLogic;

/// <summary>Lets the hub try this host's public ports from the internet.</summary>
public interface IInternetCheckService
{
    /// <summary>Runs the check.</summary>
    /// <returns>The result.</returns>
    Task<InternetCheckResult> RunAsync();
}

/// <inheritdoc />
public sealed class InternetCheckService(IHostSettingsService settings) : IInternetCheckService
{
    /// <inheritdoc />
    public Task<InternetCheckResult> RunAsync()
    {
        if (!InternetCheckPlan.IsAllowed())
        {
            var isLinked = HostFeatureSource.Current()?.IsLinked ?? DeveloperHub.IsHostLinkedToHub().IsLinked;
            return Task.FromResult(InternetCheckPlan.OpenPortsLockedResult(isLinked));
        }

        // Every season runs as its own program on this computer: what really listens is the same for all of them.
        var listening = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
        return DeveloperHub.CheckFromInternetAsync(InternetCheckPlan.Create(settings.Load(), listening));
    }
}
