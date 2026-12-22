// <copyright file="CultureHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel;

using System.Globalization;
using System.Resources;

/// <summary>
/// Helps with cultures.
/// </summary>
public static class CultureHelper
{
    private const string NeutralLanguageCode = "en";

    /// <summary>Sets the current culture and that of the user interface until the result is disposed.</summary>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>An object which restores both previous cultures when it is disposed.</returns>
    public static IDisposable SetTemporaryCulture(CultureInfo cultureInfo) => new TemporaryCulture(cultureInfo);

    /// <summary>Gets the cultures for which there are resources. The first one is the neutral one.</summary>
    /// <typeparam name="TResources">The class of the resources.</typeparam>
    /// <returns>The cultures.</returns>
    public static IEnumerable<CultureInfo> GetAvailableCultures<TResources>() => AvailableCultures<TResources>.Values;

    private static class AvailableCultures<TResources>
    {
        public static readonly IReadOnlyList<CultureInfo> Values =
            [new(NeutralLanguageCode), .. new ResourceManager(typeof(TResources)).AvailableCultures];
    }

    private sealed class TemporaryCulture : IDisposable
    {
        private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

        private readonly CultureInfo _uiCulture = CultureInfo.CurrentUICulture;

        public TemporaryCulture(CultureInfo cultureInfo)
        {
            CultureInfo.CurrentUICulture = cultureInfo;
            CultureInfo.CurrentCulture = cultureInfo;
        }

        public void Dispose()
        {
            CultureInfo.CurrentUICulture = this._uiCulture;
            CultureInfo.CurrentCulture = this._culture;
        }
    }
}
