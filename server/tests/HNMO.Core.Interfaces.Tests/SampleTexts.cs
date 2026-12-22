// <copyright file="SampleTexts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.Tests;

using System.Resources;

/// <summary>
/// Access to the resource files of the tests, in the form of generated resource classes.
/// </summary>
internal static class SampleTexts
{
    public static ResourceManager ResourceManager { get; } = new(typeof(SampleTexts));

    public static string Greeting => ResourceManager.GetString(nameof(Greeting))!;

    public static string OnlyEnglish => ResourceManager.GetString(nameof(OnlyEnglish))!;
}
