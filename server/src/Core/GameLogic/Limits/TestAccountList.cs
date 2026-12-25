// <copyright file="TestAccountList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Text.Json;
using System.Threading;

/// <summary>The login names of the accounts which the test tools have created on this server. The tools keep them in a file.</summary>
/// <param name="path">The file, a list of names in JSON. Without the file nobody is a test account.</param>
/// <remarks>
/// The file is read again after it was changed. Unconfirmed: while it can't be read, the names which were read before still count.
/// </remarks>
public sealed class TestAccountList(string path)
{
    /// <summary>The name of the file in the save folder.</summary>
    public const string FileName = "test-accounts.json";

    private readonly Lock _lock = new();
    private HashSet<string> _names = [];
    private (DateTime ChangedAt, long Length)? _state;

    /// <summary>Checks whether an account is in the list.</summary>
    /// <param name="loginName">Its login name. Upper and lower case don't matter.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public bool Contains(string loginName)
    {
        lock (this._lock)
        {
            this.Update();
            return this._names.Contains(loginName);
        }
    }

    private void Update()
    {
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            (this._names, this._state) = ([], null);
            return;
        }

        var state = (file.LastWriteTimeUtc, file.Length);
        if (state == this._state)
        {
            return;
        }

        try
        {
            var names = JsonSerializer.Deserialize<string?[]>(File.ReadAllBytes(path)) ?? [];
            this._names = names.OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            this._state = state;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Probably it's being written right now. The next question tries it again.
        }
    }
}
