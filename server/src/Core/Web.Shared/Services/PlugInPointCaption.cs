// <copyright file="PlugInPointCaption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Formats display captions for plug-in extension point interfaces (§1.1.1).</summary>
public static class PlugInPointCaption
{
    /// <summary>Returns a human-readable caption for <paramref name="plugInPointType"/>.</summary>
    /// <param name="plugInPointType">The extension point interface type.</param>
    /// <returns>The formatted caption.</returns>
    public static string Format(Type plugInPointType)
    {
        ArgumentNullException.ThrowIfNull(plugInPointType);
        var name = plugInPointType.Name;
        if (name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]))
        {
            name = name[1..];
        }

        return CaptionHelper.SeparateWords(name);
    }
}
