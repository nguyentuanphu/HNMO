// <copyright file="IAssignable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable SA1402

namespace HNMO.DataModel;

using HNMO.DataModel.Configuration;

/// <summary>
/// An object which can take over the values of another object.
/// </summary>
/// <typeparam name="T">The type of the other object.</typeparam>
public interface IAssignable<in T>
    where T : class
{
    /// <summary>Takes over the values of another object.</summary>
    /// <param name="other">The other object.</param>
    /// <param name="gameConfiguration">The configuration in which references are looked up.</param>
    void AssignValuesOf(T other, GameConfiguration gameConfiguration);
}

/// <summary>
/// An object which can take over the values of another object, whose type is not known.
/// </summary>
public interface IAssignable : IAssignable<object>
{
}
