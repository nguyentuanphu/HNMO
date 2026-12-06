// <copyright file="QuestEventResponsePlugInTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameServer.RemoteView.Quest;

/// <summary>
/// Tests who gets the event quest list (C1 F6 03) of <see cref="QuestEventResponsePlugIn"/>.
/// </summary>
[TestFixture]
public class QuestEventResponsePlugInTest
{
    /// <summary>
    /// Only a new character of a class without a creation level requirement gets the list: otherwise its two
    /// entries would show a waiting quest (the Character button blinking) for every character, forever.
    /// </summary>
    /// <param name="level">The character's level.</param>
    /// <param name="levelRequirementByCreation">The class's creation level requirement.</param>
    /// <param name="expected">Whether the list is sent.</param>
    [TestCase(1, (short)0, true)]
    [TestCase(0, (short)0, true)]
    [TestCase(2, (short)0, false)]
    [TestCase(400, (short)0, false)]
    [TestCase(1, (short)220, false)] // Magic Gladiator
    [TestCase(1, (short)250, false)] // Dark Lord
    public void OnlyNewCharactersGetTheEventQuestList(int level, short levelRequirementByCreation, bool expected)
    {
        Assert.That(QuestEventResponsePlugIn.IsNewCharacter(level, levelRequirementByCreation), Is.EqualTo(expected));
    }
}
