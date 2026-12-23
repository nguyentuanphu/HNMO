// <copyright file="ICastleSiegeTaxChangeResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>Shows changes of the taxes.</summary>
public interface ICastleSiegeTaxChangeResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result to the one who changes a tax.</summary>
    /// <param name="result">The result.</param>
    /// <param name="taxType">The kind of tax.</param>
    /// <param name="taxRate">The rate, or the price of entering the hunting zone.</param>
    /// <returns>The task.</returns>
    ValueTask ShowTaxChangeResultAsync(CastleSiegeRequestResult result, CastleSiegeTaxType taxType, uint taxRate);

    /// <summary>Shows a new rate to a player who has to pay it.</summary>
    /// <param name="taxType">The kind of tax.</param>
    /// <param name="taxRate">The rate.</param>
    /// <returns>The task.</returns>
    ValueTask ShowTaxRateUpdateAsync(CastleSiegeTaxType taxType, byte taxRate);
}
