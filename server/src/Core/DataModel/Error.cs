// <copyright file="Error.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel;

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

/// <summary>
/// Creates and throws errors about properties which are not initialized.
/// </summary>
public static class Error
{
    /// <summary>Creates the error for a property which is not initialized.</summary>
    /// <param name="parent">The object with the property.</param>
    /// <param name="propertyName">The name of the property.</param>
    /// <returns>The error.</returns>
    public static Exception NotInitializedProperty(object parent, [CallerMemberName] string propertyName = "")
    {
        return new InvalidOperationException($"Property '{propertyName}' of {parent} is not initialized yet.");
    }

    /// <summary>Throws the error for a property which is not initialized.</summary>
    /// <param name="parent">The object with the property.</param>
    /// <param name="propertyName">The name of the property.</param>
    /// <exception cref="InvalidOperationException">Always.</exception>
    [DoesNotReturn]
    public static void ThrowNotInitializedProperty(this object parent, string propertyName)
    {
        throw NotInitializedProperty(parent, propertyName);
    }

    /// <summary>Throws the error for a property if it is <c>null</c>.</summary>
    /// <param name="parent">The object with the property.</param>
    /// <param name="propertyIsNull">Tells whether the property is <c>null</c>.</param>
    /// <param name="propertyName">The name of the property.</param>
    /// <exception cref="InvalidOperationException">The property is <c>null</c>.</exception>
    public static void ThrowNotInitializedProperty(this object parent, [DoesNotReturnIf(true)] bool propertyIsNull, string propertyName)
    {
        if (propertyIsNull)
        {
            throw NotInitializedProperty(parent, propertyName);
        }
    }
}
