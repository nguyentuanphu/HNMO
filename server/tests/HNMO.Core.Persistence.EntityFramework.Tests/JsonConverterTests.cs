// <copyright file="JsonConverterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Text.Json;
using HNMO.Persistence.EntityFramework.Json;

/// <summary>Tests how the values of the database are read from JSON (JSON-01 to JSON-09).</summary>
[TestFixture]
public class JsonConverterTests
{
    private static readonly JsonSerializerOptions Options = new() { Converters = { new BinaryAsHexJsonConverter(), new IntervalAsTimeSpanJsonConverter(), new UtcDateTimeJsonConverter() } };

    /// <summary>A time which was never set is endless in the database.</summary>
    [Test]
    public void EndlessTimesAreRead()
    {
        Assert.That(JsonSerializer.Deserialize<DateTime>("\"-infinity\"", Options), Is.EqualTo(DateTime.MinValue).And.Property("Kind").EqualTo(DateTimeKind.Utc));
        Assert.That(JsonSerializer.Deserialize<DateTime>("\"infinity\"", Options), Is.EqualTo(DateTime.MaxValue).And.Property("Kind").EqualTo(DateTimeKind.Utc));
        Assert.That(() => JsonSerializer.Deserialize<DateTime>("1", Options), Throws.InstanceOf<JsonException>());
        Assert.That(() => JsonSerializer.Deserialize<DateTime>("\"endless\"", Options), Throws.InstanceOf<JsonException>());
    }

    /// <summary>JSON-01 to JSON-03.</summary>
    /// <param name="hex">The bytes.</param>
    /// <param name="json">The JSON.</param>
    [TestCase(null, "null")]
    [TestCase("", "\"\\\\x\"")]
    [TestCase("00", "\"\\\\x00\"")]
    [TestCase("dead", "\"\\\\xdead\"")]
    [TestCase("01abff", "\"\\\\x01abff\"")]
    [TestCase("00010203040506070809", "\"\\\\x00010203040506070809\"")]
    public void BytesAreHexadecimal(string? hex, string json)
    {
        var bytes = hex is null ? null : Convert.FromHexString(hex);
        Assert.That(JsonSerializer.Serialize(bytes, Options), Is.EqualTo(json));
        Assert.That(JsonSerializer.Deserialize<byte[]?>(json, Options), Is.EqualTo(bytes));
    }

    /// <summary>JSON-04, and both sides of the size from which another buffer is used.</summary>
    /// <param name="length">The number of bytes.</param>
    [TestCase(511)]
    [TestCase(512)]
    [TestCase(32767)]
    [TestCase(65537)]
    public void ManyBytesAreRead(int length)
    {
        var bytes = Enumerable.Range(0, length).Select(x => (byte)x).ToArray();
        Assert.That(JsonSerializer.Deserialize<byte[]>(JsonSerializer.Serialize(bytes, Options), Options), Is.EqualTo(bytes));
    }

    /// <summary>JSON-05, JSON-06 and BUG-EF-07.</summary>
    [Test]
    public void UnusualBytes()
    {
        Assert.That(JsonSerializer.Deserialize<byte[]>("\"\\\\xCAFEBABE\"", Options), Is.EqualTo(new byte[] { 0xCA, 0xFE, 0xBA, 0xBE }));
        Assert.That(JsonSerializer.Deserialize<byte[]>("\"\\u005cx01\"", Options), Is.EqualTo(new byte[] { 1 }));
        foreach (var json in new[] { "\"\\\\x0G\"", "\"\\\\x01f\"", "\"\"", "\"01\"", "5" })
        {
            Assert.That(() => JsonSerializer.Deserialize<byte[]>(json, Options), Throws.InstanceOf<JsonException>(), json);
        }
    }

    /// <summary>JSON-07.</summary>
    /// <param name="text">The text of the database.</param>
    /// <param name="expected">The time span.</param>
    [TestCase("00:00:00", "00:00:00")]
    [TestCase("01:02:03", "01:02:03")]
    [TestCase("-00:05:00", "-00:05:00")]
    [TestCase("1 day", "1.00:00:00")]
    [TestCase("3 days", "3.00:00:00")]
    [TestCase("2 days 04:05:06", "2.04:05:06")]
    [TestCase("1 mon", "30.00:00:00")]
    [TestCase("2 mons 3 days 00:00:10", "63.00:00:10")]
    [TestCase("1 year", "365.00:00:00")]
    [TestCase("2 years 1 mon", "760.00:00:00")]
    [TestCase("00:00:01.25", "00:00:01.2500000")]
    [TestCase("-1 days +02:03:04", "-21:56:56")]
    [TestCase("-1 days -02:03:04", "-1.02:03:04")]
    [TestCase("100:00:00.000001", "4.04:00:00.0000010")]
    [TestCase("1.02:03:04", "1.02:03:04")]
    [TestCase("-1.02:03:04.5", "-1.02:03:04.5000000")]
    [TestCase("5", "5.00:00:00")]
    public void IntervalsAreRead(string text, string expected)
    {
        var value = JsonSerializer.Deserialize<TimeSpan>($"\"{text}\"", Options);
        Assert.That(value, Is.EqualTo(TimeSpan.Parse(expected, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.That(JsonSerializer.Serialize(value, Options), Is.EqualTo($"\"{expected}\""));
        Assert.That(JsonSerializer.Deserialize<TimeSpan?>(JsonSerializer.Serialize((TimeSpan?)value, Options), Options), Is.EqualTo(value));
        Assert.That(JsonSerializer.Deserialize<TimeSpan?>("null", Options), Is.Null);
    }

    /// <summary>JSON-08.</summary>
    /// <param name="json">The JSON.</param>
    [TestCase("\"5 fortnights\"")]
    [TestCase("\"\"")]
    [TestCase("\"01:02:03:04:05\"")]
    [TestCase("\"x days\"")]
    [TestCase("\"9999999 years\"")]
    [TestCase("\"2000000000 days\"")]
    [TestCase("5")]
    public void OtherIntervalsAreErrors(string json) => Assert.That(() => JsonSerializer.Deserialize<TimeSpan>(json, Options), Throws.InstanceOf<JsonException>());

    /// <summary>JSON-09.</summary>
    /// <param name="text">The text of the database.</param>
    [TestCase("2026-12-21T10:00:00+02:00")]
    [TestCase("2026-12-21T08:00:00Z")]
    [TestCase("2026-12-21T08:00:00")]
    public void TimesAreUtc(string text)
    {
        var value = JsonSerializer.Deserialize<DateTime>($"\"{text}\"", Options);
        Assert.That((value, value.Kind), Is.EqualTo((new DateTime(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc), DateTimeKind.Utc)));
        Assert.That(JsonSerializer.Serialize(value, Options), Is.EqualTo("\"2026-12-21T08:00:00.0000000Z\""));
        Assert.That(JsonSerializer.Serialize(DateTime.SpecifyKind(value, DateTimeKind.Unspecified), Options), Is.EqualTo("\"2026-12-21T08:00:00.0000000Z\""));
        Assert.That(() => JsonSerializer.Deserialize<DateTime>("\"tomorrow\"", Options), Throws.InstanceOf<JsonException>());
        Assert.That(() => JsonSerializer.Deserialize<DateTime>("5", Options), Throws.InstanceOf<JsonException>());
    }
}
