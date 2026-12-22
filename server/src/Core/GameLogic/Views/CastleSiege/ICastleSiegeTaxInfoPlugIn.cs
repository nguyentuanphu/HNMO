// <copyright file="ICastleSiegeTaxInfoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows the taxes of the castle.
/// </summary>
public interface ICastleSiegeTaxInfoPlugIn : IViewPlugIn
{
    /// <summary>Shows the taxes and the collected money.</summary>
    /// <param name="result">The result.</param>
    /// <param name="chaosTax">The tax on combining items.</param>
    /// <param name="storeTax">The tax in shops.</param>
    /// <param name="tributeMoney">The collected money.</param>
    /// <returns>The task.</returns>
    ValueTask ShowTaxInfoAsync(CastleSiegeRequestResult result, byte chaosTax, byte storeTax, long tributeMoney);
}
