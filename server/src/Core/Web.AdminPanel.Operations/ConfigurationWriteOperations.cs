// <copyright file="ConfigurationWriteOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.AdminAuth;

/// <summary>Audited write operations for game configuration settings (§2.4.2, §3.5).</summary>
public sealed class ConfigurationWriteOperations(
    AdminOperationExecutor executor,
    GameConfiguration? configuration = null)
{
    /// <summary>Updates global experience rates (<c>Administrator</c>).</summary>
    /// <param name="experienceRate">The normal experience rate.</param>
    /// <param name="masterExperienceRate">The master experience rate.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The updated rates.</returns>
    public ValueTask<object> SetRatesAsync(float experienceRate, float masterExperienceRate, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Administrator),
            "rates_set",
            new { experienceRate, masterExperienceRate },
            _ =>
            {
                if (configuration is null)
                {
                    throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
                }

                if (!float.IsFinite(experienceRate) || experienceRate < 0 || !float.IsFinite(masterExperienceRate) || masterExperienceRate < 0)
                {
                    throw new AdminOperationException("Experience rates must be finite and non-negative.", AdminOperationErrorKind.InvalidInput);
                }

                configuration.ExperienceRate = experienceRate;
                configuration.MasterExperienceRate = masterExperienceRate;
                ConfigurationPatch.Validate(configuration);
                return ValueTask.FromResult<object>(new
                {
                    configuration.ExperienceRate,
                    configuration.MasterExperienceRate,
                });
            },
            cancellationToken);
}
