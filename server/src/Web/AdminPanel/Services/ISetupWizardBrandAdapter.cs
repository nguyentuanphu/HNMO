// <copyright file="ISetupWizardBrandAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Post-merge adapter seam for Step 1 Brand &amp; Identity (<c>u4-brand-host</c> <see cref="HostBrandResolver"/>).
/// Matches the <c>ISetupWizardBrandAdapter</c> contract consumed by <c>SetupWizardService</c>.
/// </summary>
public interface ISetupWizardBrandAdapter
{
    /// <summary>Loads current host brand fields.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The brand draft.</returns>
    Task<SetupWizardBrandDraft> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Validates and saves host brand fields.</summary>
    /// <param name="draft">The brand draft.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Validation errors, or empty when saved.</returns>
    Task<IReadOnlyList<string>> SaveAsync(SetupWizardBrandDraft draft, bool isVi, CancellationToken cancellationToken = default);
}
