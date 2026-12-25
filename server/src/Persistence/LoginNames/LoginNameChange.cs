// <copyright file="LoginNameChange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.LoginNames;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

/// <summary>Puts a new login name into the texts, keys and JSON of saved states. Doing it twice changes nothing more.</summary>
public sealed class LoginNameChange
{
    private readonly (Regex Pattern, LoginNameCase Case)[] _references;
    private readonly List<string> _found = [];
    private readonly List<string> _kept = [];

    /// <summary>Initializes a new instance of the <see cref="LoginNameChange"/> class.</summary>
    /// <param name="oldName">The login name before.</param>
    /// <param name="newName">The new login name.</param>
    public LoginNameChange(string oldName, string newName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(oldName);
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        this.OldName = oldName.Trim();
        this.NewName = newName.Trim();
        if (this.OldName.Equals(this.NewName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The two names only differ in large and small letters.", nameof(newName));
        }

        this._references = LoginNameReferences.For(this.OldName);
    }

    /// <summary>Gets the login name before.</summary>
    public string OldName { get; }

    /// <summary>Gets the new login name.</summary>
    public string NewName { get; }

    /// <summary>
    /// Gets the references which were changed, before and after. The proof that goods were given has an id made from
    /// them, which has to change too.
    /// </summary>
    public Dictionary<string, string> ChangedReferences { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the places which had the name and kept it, because the new one was there already.</summary>
    public IReadOnlyList<string> Kept => this._kept;

    /// <summary>Gets a value indicating whether a character has the old name too.</summary>
    public bool IsNameOfCharacter { get; init; }

    /// <summary>Gets the change the other way round.</summary>
    /// <returns>The change.</returns>
    public LoginNameChange Reverse() => new(this.NewName, this.OldName) { IsNameOfCharacter = this.IsNameOfCharacter };

    /// <summary>Puts the new name into a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="place">What the text looks like.</param>
    /// <returns>The new text, or <c>null</c>, if it doesn't have the old name.</returns>
    public string? Rename(string text, LoginNamePlace place)
        => place.Use switch
        {
            LoginNameUse.History or LoginNameUse.Reserved => null,
            LoginNameUse.OwnedOrCharacter when this.IsNameOfCharacter => null,
            LoginNameUse.Reference => this.RenameReference(text),
            _ => Find(text, place.Format, this.OldName) is { } at
                ? string.Concat(text.AsSpan(0, at), Write(this.NewName, place.Case), text.AsSpan(at + this.OldName.Length))
                : null,
        };

    /// <summary>Puts the new name into a reference.</summary>
    /// <param name="reference">The reference.</param>
    /// <returns>The new reference, or <c>null</c>, if it doesn't have the old name.</returns>
    public string? RenameReference(string reference)
    {
        var result = reference;
        foreach (var (pattern, nameCase) in this._references)
        {
            if (pattern.Match(result) is { Success: true } match && match.Groups["login"] is { } login)
            {
                result = string.Concat(result.AsSpan(0, login.Index), Write(this.NewName, nameCase), result.AsSpan(login.Index + login.Length));
            }
        }

        if (result == reference)
        {
            return null;
        }

        this.ChangedReferences[reference] = result;
        return result;
    }

    /// <summary>Puts the new name into the key of a row.</summary>
    /// <param name="key">The key.</param>
    /// <param name="state">The state of the row.</param>
    /// <returns>The new key, or <c>null</c>, if it doesn't have the old name.</returns>
    public string? RenameRowKey(string key, LoginNameState state)
        => state.HasHashedRowKey ? key == Hash(this.OldName) ? Hash(this.NewName) : null
            : state.RowKey is { } place ? this.Rename(key, place)
            : null;

    /// <summary>Puts the new name into the JSON of a state.</summary>
    /// <param name="json">The JSON.</param>
    /// <param name="state">Where it has login names.</param>
    /// <returns><c>true</c>, if something changed.</returns>
    public bool Rename(JsonNode? json, LoginNameState state)
    {
        var changed = false;
        foreach (var place in state.Places)
        {
            changed |= this.Walk(json, place.Path.Split('.', StringSplitOptions.RemoveEmptyEntries), place, state.Key, isSearch: false);
        }

        return changed;
    }

    /// <summary>Looks for the new name in places which belong to an account.</summary>
    /// <param name="json">The JSON of a state.</param>
    /// <param name="state">Where it has login names.</param>
    /// <returns>The places.</returns>
    public IReadOnlyList<string> FindNewName(JsonNode? json, LoginNameState state)
    {
        this._found.Clear();
        foreach (var place in state.Places.Where(static p => IsTaken(p.Use)))
        {
            _ = this.Walk(json, place.Path.Split('.', StringSplitOptions.RemoveEmptyEntries), place, state.Key, isSearch: true);
        }

        return [.. this._found.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>Tells whether the key of a row belongs to the new name.</summary>
    /// <param name="key">The key.</param>
    /// <param name="state">The state of the row.</param>
    /// <returns><c>true</c>, if it does.</returns>
    public bool HasNewName(string key, LoginNameState state)
        => state.HasHashedRowKey ? key == Hash(this.NewName)
            : state.RowKey is { } place && IsTaken(place.Use) && Find(key, place.Format, this.NewName) is not null;

    /// <summary>Notes a place which stays with the old name, because the new one is there already.</summary>
    /// <param name="place">The place.</param>
    public void Keep(string place) => this._kept.Add(place);

    /// <summary>Writes a login name as a place has it.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="nameCase">How the place writes it.</param>
    /// <returns>The text.</returns>
    internal static string Write(string loginName, LoginNameCase nameCase) => nameCase switch
    {
        LoginNameCase.Lower => loginName.ToLowerInvariant(),
        LoginNameCase.Upper => loginName.ToUpperInvariant(),
        _ => loginName,
    };

    private static bool IsTaken(LoginNameUse use) => use is LoginNameUse.Owned or LoginNameUse.Reserved;

    private static string Hash(string loginName) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(loginName.ToUpperInvariant())));

    /// <summary>Finds the login name in a text like <c>*:{}:*</c>.</summary>
    private static int? Find(string text, string format, string loginName)
    {
        if (format == "{}")
        {
            return text.Equals(loginName, StringComparison.OrdinalIgnoreCase) ? 0 : null;
        }

        var pattern = Regex.Escape(format).Replace("\\{}", $"(?<login>{Regex.Escape(loginName)})", StringComparison.Ordinal);
        pattern = pattern.StartsWith("\\*", StringComparison.Ordinal) ? "[^:|]*" + pattern[2..] : pattern;
        pattern = pattern.EndsWith("\\*", StringComparison.Ordinal) ? pattern[..^2] + ".*" : pattern;
        return Regex.Match(text, $"^{pattern}$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase) is { Success: true } match ? match.Groups["login"].Index : null;
    }

    private static string? NameOf(JsonObject json, string property)
        => json.ContainsKey(property) ? property : json.Select(static p => p.Key).FirstOrDefault(key => key.Equals(property, StringComparison.OrdinalIgnoreCase));

    private static bool IsText(JsonNode? node, out string text)
    {
        text = string.Empty;
        return node is JsonValue value && value.TryGetValue(out text!);
    }

    private bool Walk(JsonNode? node, ReadOnlySpan<string> path, LoginNamePlace place, string where, bool isSearch)
    {
        if (node is null || path.IsEmpty)
        {
            return false;
        }

        var changed = false;
        var step = path[0];
        var rest = path[1..];
        var isList = step.EndsWith("[]", StringComparison.Ordinal);
        var property = isList ? step[..^2] : step;
        if (property == "{}")
        {
            return node is JsonObject keyed && this.Keys(keyed, place, where, isSearch);
        }

        if (property == "*")
        {
            foreach (var key in node is JsonObject all ? all.Select(static p => p.Key).ToArray() : [])
            {
                changed |= this.Step((JsonObject)node, key, isList, rest, place, where, isSearch);
            }

            return changed;
        }

        if (property.Length == 0)
        {
            return this.List(node as JsonArray, rest, place, where, isSearch);
        }

        return node is JsonObject json && NameOf(json, property) is { } name && this.Step(json, name, isList, rest, place, where, isSearch);
    }

    private bool Step(JsonObject json, string name, bool isList, ReadOnlySpan<string> rest, LoginNamePlace place, string where, bool isSearch)
    {
        if (isList)
        {
            return this.List(json[name] as JsonArray, rest, place, where, isSearch);
        }

        if (!rest.IsEmpty)
        {
            return this.Walk(json[name], rest, place, where, isSearch);
        }

        if (place.OnlyWhen is { } only
            && !(NameOf(json, only.Property) is { } sibling && IsText(json[sibling], out var type) && type.StartsWith(only.Start, StringComparison.Ordinal)))
        {
            return false;
        }

        if (!IsText(json[name], out var text) || this.Visit(text, place, where, isSearch) is not { } renamed)
        {
            return false;
        }

        json[name] = renamed;
        return true;
    }

    private bool List(JsonArray? list, ReadOnlySpan<string> rest, LoginNamePlace place, string where, bool isSearch)
    {
        var changed = false;
        for (var i = 0; i < (list?.Count ?? 0); i++)
        {
            if (!rest.IsEmpty)
            {
                changed |= this.Walk(list![i], rest, place, where, isSearch);
            }
            else if (IsText(list![i], out var text) && this.Visit(text, place, where, isSearch) is { } renamed)
            {
                list[i] = renamed;
                changed = true;
            }
        }

        return changed;
    }

    private bool Keys(JsonObject json, LoginNamePlace place, string where, bool isSearch)
    {
        var changes = json.Select(p => (Old: p.Key, New: this.Visit(p.Key, place, where, isSearch))).Where(static c => c.New is not null).ToList();
        if (changes.Count == 0)
        {
            return false;
        }

        if (place.Use == LoginNameUse.Disposable)
        {
            changes.ForEach(c => json.Remove(c.New!));
        }

        // The spelling of the account itself comes first, in case a place has the name in two.
        var changed = false;
        foreach (var (old, renamed) in changes.OrderBy(c => c.Old == Write(this.OldName, place.Case) ? 0 : 1))
        {
            if (json.ContainsKey(renamed!))
            {
                this._kept.Add($"{where}: {old}");
                continue;
            }

            var index = json.IndexOf(old);
            var value = json[old];
            json.RemoveAt(index);
            json.Insert(index, renamed!, value);
            changed = true;
        }

        return changed;
    }

    private string? Visit(string text, LoginNamePlace place, string where, bool isSearch)
    {
        if (!isSearch)
        {
            return this.Rename(text, place);
        }

        if (Find(text, place.Format, this.NewName) is not null)
        {
            this._found.Add(where);
        }

        return null;
    }
}
