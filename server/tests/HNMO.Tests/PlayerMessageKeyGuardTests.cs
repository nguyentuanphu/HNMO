// <copyright file="PlayerMessageKeyGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.RegularExpressions;

/// <summary>
/// Guards that the localized player messages are requested by their resource key. The text of the message instead of its
/// key isn't found in the resources, and the player would get no (useful) message.
/// </summary>
[TestFixture]
public partial class PlayerMessageKeyGuardTests
{
    /// <summary>
    /// Files with a known wrong use, which are changed by other work in progress. Remove them when they are fixed.
    /// </summary>
    private static readonly string[] KnownFiles = ["DeleteCharacterAction.cs", "ChatCommandPlugInBase.cs"];

    /// <summary>
    /// Every call passes <c>nameof(PlayerMessage.X)</c> and not <c>PlayerMessage.X</c>.
    /// </summary>
    [Test]
    public void MessagesAreRequestedByTheirKey()
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "src", "GameLogic")))
        {
            directory = directory.Parent;
        }

        Assert.That(directory, Is.Not.Null, "the source folder wasn't found");
        var source = Path.Combine(directory!.FullName, "src", "GameLogic");
        var wrong = Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(file => !KnownFiles.Contains(Path.GetFileName(file)))
            .SelectMany(file => TextInsteadOfKeyRegex().Matches(File.ReadAllText(file)).Select(m => $"{Path.GetRelativePath(source, file)}: {m.Value}"))
            .ToList();

        Assert.That(wrong, Is.Empty);
    }

    [GeneratedRegex(@"(ShowLocalized\w*|GetLocalized\w*)\(\s*(Properties\.)?PlayerMessage\.\w+")]
    private static partial Regex TextInsteadOfKeyRegex();
}
