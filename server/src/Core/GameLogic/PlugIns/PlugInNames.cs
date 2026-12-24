// <copyright file="PlugInNames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Resources;

/// <summary>Finds the names of plug-ins in any language.</summary>
internal static class PlugInNames
{
    /// <summary>Gets the name of a plug-in.</summary>
    /// <param name="plugIn">The type of the plug-in.</param>
    /// <param name="culture">The language.</param>
    /// <returns>The name in this language; the one of the type if the plug-in has no other.</returns>
    public static string Get(Type plugIn, CultureInfo culture)
    {
        if (plugIn.GetCustomAttribute<DisplayAttribute>() is not { Name: { } name } display)
        {
            return plugIn.Name;
        }

        var texts = display.ResourceType?.GetProperty("ResourceManager", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as ResourceManager;
        return texts?.GetString(name, culture) ?? display.GetName()!;
    }
}
