// <copyright file="DesktopAnswerFiles.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// The server's answers which the desktop game's window tests read (<c>client/tests/ui/server-answers</c>). The server's own
/// writers make them, so a field renamed here turns a test red instead of leaving a window empty. After a wanted change,
/// run the test once with the environment variable <c>HNMO_WRITE_ANSWERS=1</c> and commit the files.
/// </summary>
internal static class DesktopAnswerFiles
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, NewLine = "\n" };

    /// <summary>Checks that the file holds this answer, or writes it when asked to.</summary>
    /// <param name="name">The file's name without its extension.</param>
    /// <param name="json">The answer as the server sends it.</param>
    /// <param name="generatedIds">Ids which are new in every run; the file holds a fixed one for each.</param>
    public static void Check(string name, string json, params string[] generatedIds)
    {
        for (var i = 0; i < generatedIds.Length; i++)
        {
            json = json.Replace(generatedIds[i], $"generated-{i + 1}", StringComparison.Ordinal);
        }

        var path = Path.Combine(FindRepoRoot(), "client", "tests", "ui", "server-answers", name + ".json");
        var answer = JsonNode.Parse(json);
        if (Environment.GetEnvironmentVariable("HNMO_WRITE_ANSWERS") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, answer!.ToJsonString(Indented) + "\n");
        }

        Assert.That(File.Exists(path), Is.True, $"{name}.json is missing.");
        Assert.That(JsonNode.DeepEquals(answer, JsonNode.Parse(File.ReadAllText(path))), Is.True, $"The server's answer differs from {name}.json, which the desktop game's tests read: {json}");
    }

    private static string FindRepoRoot()
    {
        var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "src", "HNMO.sln")))
        {
            folder = folder.Parent;
        }

        return folder?.Parent?.FullName ?? throw new InvalidOperationException("The repository root wasn't found.");
    }
}
