// <copyright file="LoginNamePlace.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.LoginNames;

/// <summary>A place in the JSON of a saved state which has a login name.</summary>
/// <param name="Path">
/// The way to it: names of properties (large and small letters count as the same), <c>*</c> for every property, <c>[]</c>
/// for every entry of a list. It ends with <c>{}</c> when the names of the properties are the login names.
/// </param>
/// <param name="Case">How the name is written there.</param>
/// <param name="Use">What happens to it.</param>
/// <param name="Format">The text around the name, <c>{}</c>, for example <c>*|{}</c>.</param>
/// <param name="OnlyWhen">A property next to it and the start of its text, without which the place isn't a login name.</param>
public sealed record LoginNamePlace(
    string Path,
    LoginNameCase Case = LoginNameCase.AsIs,
    LoginNameUse Use = LoginNameUse.Owned,
    string Format = "{}",
    (string Property, string Start)? OnlyWhen = null);
