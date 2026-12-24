// <copyright file="BinaryAsHexJsonConverterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Text.Json;
using HNMO.Persistence.EntityFramework.Json;

/// <summary>
/// Tests for the <see cref="BinaryAsHexJsonConverter"/>.
/// </summary>
[TestFixture]
public class BinaryAsHexJsonConverterTests
{
    /// <summary>
    /// Tests if a byte array is read back completely.
    /// It previously lost its last two bytes, because the prefix was subtracted twice.
    /// </summary>
    /// <param name="length">The length of the tested byte array.</param>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(10)]
    [TestCase(65537)] // the size of the terrain data of a game map
    public void ByteArrayIsReadCompletely(int length)
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new BinaryAsHexJsonConverter());

        var data = new byte[length];
        new Random(42).NextBytes(data);

        var json = JsonSerializer.Serialize(data, options);
        var readData = JsonSerializer.Deserialize<byte[]>(json, options);

        Assert.That(readData, Is.EqualTo(data));
    }

    /// <summary>
    /// Tests if a broken value is reported as a problem of the json, which names the broken field.
    /// </summary>
    /// <param name="json">The json value.</param>
    [TestCase("""{"Terrain":"\\x0g"}""")]
    [TestCase("""{"Terrain":"\\x012"}""")]
    [TestCase("""{"Terrain":"0123"}""")]
    [TestCase("""{"Terrain":""}""")]
    [TestCase("""{"Terrain":5}""")]
    public void BrokenValueNamesItsField(string json)
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new BinaryAsHexJsonConverter());

        var exception = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Dictionary<string, byte[]>>(json, options));

        Assert.That(exception!.Path, Is.EqualTo("$.Terrain"));
        Assert.That(exception.Message, Does.Contain("binary"));
    }
}
