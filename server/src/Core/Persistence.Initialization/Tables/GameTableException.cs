// <copyright file="GameTableException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

/// <summary>Is thrown when the tables have mistakes.</summary>
/// <param name="errors">All mistakes which were found.</param>
public class GameTableException(IReadOnlyList<string> errors)
    : Exception($"The tables of the game have {errors.Count} mistake(s):{Environment.NewLine}{string.Join(Environment.NewLine, errors.Take(ShownErrors))}")
{
    private const int ShownErrors = 50;

    /// <summary>Gets all mistakes, each with its table, row and column.</summary>
    public IReadOnlyList<string> Errors { get; } = errors;
}
