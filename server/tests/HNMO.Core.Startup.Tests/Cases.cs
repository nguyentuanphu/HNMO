// <copyright file="Cases.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Text.Json;

/// <summary>The examples of the specification.</summary>
internal static class Cases
{
    private static readonly JsonElement[] All = [Read("server-containers-and-interfaces.json"), Read("startup-cli-env-and-realms.json")];

    public static JsonElement Input(string id) => Find(id).GetProperty("input");

    public static JsonElement Expected(string id) => Find(id).GetProperty("expected");

    public static List<string> Texts(this JsonElement parent, string name) => [.. parent.GetProperty(name).EnumerateArray().Select(x => x.GetString()!)];

    public static List<long> Numbers(this JsonElement parent, string name) => [.. parent.GetProperty(name).EnumerateArray().Select(x => x.GetInt64())];

    private static JsonElement Find(string id) => All.SelectMany(x => x.GetProperty("vectors").EnumerateArray()).Single(x => x.GetProperty("id").GetString() == id);

    private static JsonElement Read(string name)
    {
        using var stream = typeof(Cases).Assembly.GetManifestResourceStream(name)!;
        return JsonDocument.Parse(stream).RootElement;
    }
}
