// <copyright file="EncodingExtensionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Text;

/// <summary>Tests how much of a text fits into a packet.</summary>
[TestFixture]
internal class EncodingExtensionsTests
{
    /// <summary>A character is never divided.</summary>
    /// <param name="text">The text.</param>
    /// <param name="maximum">The number of bytes.</param>
    /// <param name="expected">The expected number of characters.</param>
    [TestCase("abc", 0, 0)]
    [TestCase("abc", 2, 2)]
    [TestCase("abc", 3, 3)]
    [TestCase("abc", 9, 3)]
    [TestCase("aếb", 3, 1)]
    [TestCase("aếb", 4, 2)]
    [TestCase("a😀b", 4, 1)]
    [TestCase("a😀b", 5, 3)]
    [TestCase("", 5, 0)]
    public void Count(string text, int maximum, int expected) => Assert.That(Encoding.UTF8.GetCharacterCountOfMaxByteCount(text, maximum), Is.EqualTo(expected));
}
