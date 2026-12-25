// <copyright file="Cases.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Tests;

using System.Text.Json;

/// <summary>The examples of the specification.</summary>
internal static class Cases
{
    private static readonly JsonElement All = Read();

    public static JsonElement Input(string id) => Find(id).GetProperty("input");

    public static JsonElement Expected(string id) => Find(id).GetProperty("expected");

    public static List<string> Texts(this JsonElement parent, string name) => [.. parent.GetProperty(name).EnumerateArray().Select(x => x.GetString()!)];

    public static List<long> Numbers(this JsonElement parent, string name) => [.. parent.GetProperty(name).EnumerateArray().Select(x => x.GetInt64())];

    public static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 1000 && !condition(); i++)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        Assert.That(condition(), "It didn't happen within ten seconds.");
    }

    private static JsonElement Find(string id) => All.GetProperty("vectors").EnumerateArray().Single(x => x.GetProperty("id").GetString() == id);

    private static JsonElement Read()
    {
        using var stream = typeof(Cases).Assembly.GetManifestResourceStream("capture-framing-and-archive.json")!;
        return JsonDocument.Parse(stream).RootElement;
    }
}
