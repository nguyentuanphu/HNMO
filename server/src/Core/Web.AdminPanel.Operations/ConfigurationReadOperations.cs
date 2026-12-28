// <copyright file="ConfigurationReadOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.AdminAuth;

/// <summary>Read operations for game configuration rates and active content.</summary>
public sealed class ConfigurationReadOperations(
    AdminOperationExecutor executor,
    GameConfiguration? configuration = null)
{
    /// <summary>Gets global experience and drop rates (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The rate summary.</returns>
    public async ValueTask<object> GetRatesAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (configuration is null)
        {
            throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
        }

        return new
        {
            configuration.ExperienceRate,
            configuration.MasterExperienceRate,
            configuration.MaximumLevel,
            configuration.MaximumMasterLevel,
        };
    }
}
