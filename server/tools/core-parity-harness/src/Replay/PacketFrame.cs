// <copyright file="PacketFrame.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness.Replay;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Direction of a captured decrypted packet frame relative to the server.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<PacketDirection>))]
public enum PacketDirection
{
    /// <summary>Client to server (matches <c>toServer == true</c> in archived captures and <c>sent == false</c> on <c>IPacketCaptureSink</c>).</summary>
    C2S = 0,

    /// <summary>Server to client (matches <c>toServer == false</c> in archived captures and <c>sent == true</c> on <c>IPacketCaptureSink</c>).</summary>
    S2C = 1,
}

/// <summary>
/// Standalone capture sink contract mirroring <c>HNMO.Network.IPacketCaptureSink.PacketCaptured(ReadOnlySpan&lt;byte&gt;, bool)</c>
/// so the harness remains decoupled from legacy network assemblies.
/// </summary>
public interface IPacketCaptureFrameSink
{
    /// <summary>
    /// Called when a complete, decrypted frame is observed on a connection.
    /// </summary>
    /// <param name="packet">The complete decrypted packet frame.</param>
    /// <param name="sent"><see langword="true"/> for server-to-client (S2C); <see langword="false"/> for client-to-server (C2S).</param>
    void PacketCaptured(ReadOnlySpan<byte> packet, bool sent);
}

/// <summary>
/// Normalized representation of a single decrypted C2S or S2C packet frame.
/// </summary>
public sealed record PacketFrame(
    PacketDirection Direction,
    byte[] Payload,
    TimeSpan Timestamp = default,
    string? ConnectionId = null,
    string? SessionId = null)
{
    /// <summary>Gets the leading frame prefix byte (<c>0xC1</c>, <c>0xC2</c>, <c>0xC3</c>, or <c>0xC4</c>).</summary>
    public byte Prefix => this.Payload.Length > 0 ? this.Payload[0] : (byte)0;

    /// <summary>Gets the header size in bytes (2 for C1/C3, 3 for C2/C4, 0 otherwise).</summary>
    public int HeaderSize => PacketFrameReader.GetHeaderSize(this.Prefix);

    /// <summary>Gets the primary packet code byte when the payload contains a valid header.</summary>
    public byte? Code
    {
        get
        {
            var header = this.HeaderSize;
            return header > 0 && this.Payload.Length > header ? this.Payload[header] : null;
        }
    }

    /// <summary>Gets the optional packet sub-code byte immediately following the code byte.</summary>
    public byte? SubCode
    {
        get
        {
            var header = this.HeaderSize;
            return header > 0 && this.Payload.Length > header + 1 ? this.Payload[header + 1] : null;
        }
    }

    /// <summary>Formats the payload as uppercase space-separated hex (matching analyzer capture files).</summary>
    public string ToHexString() => PacketFrameReader.FormatHex(this.Payload);
}

/// <summary>
/// In-memory <see cref="IPacketCaptureFrameSink"/> adapter collecting decrypted frames for replay comparison.
/// </summary>
public sealed class CollectingPacketCaptureSink : IPacketCaptureFrameSink
{
    private readonly List<PacketFrame> _frames = [];
    private readonly Func<TimeSpan>? _clock;
    private readonly string? _connectionId;
    private readonly string? _sessionId;

    /// <summary>Initializes a new instance of the <see cref="CollectingPacketCaptureSink"/> class.</summary>
    public CollectingPacketCaptureSink(string? connectionId = null, string? sessionId = null, Func<TimeSpan>? clock = null)
    {
        this._connectionId = connectionId;
        this._sessionId = sessionId;
        this._clock = clock;
    }

    /// <summary>Gets all captured frames in arrival order.</summary>
    public IReadOnlyList<PacketFrame> Frames => this._frames;

    /// <inheritdoc />
    public void PacketCaptured(ReadOnlySpan<byte> packet, bool sent)
    {
        var direction = sent ? PacketDirection.S2C : PacketDirection.C2S;
        var timestamp = this._clock?.Invoke() ?? TimeSpan.Zero;
        this._frames.Add(new PacketFrame(direction, packet.ToArray(), timestamp, this._connectionId, this._sessionId));
    }
}

/// <summary>
/// Reader compatible with <c>HNMO.Network.CapturedPacketReader</c> C1/C2/C3/C4 framing,
/// analyzer semicolon-delimited capture files (<c>SavedConnection</c> / <c>ArchivedSession</c>),
/// and normalized JSON frame envelopes.
/// </summary>
public static class PacketFrameReader
{
    /// <summary>Maximum allowed packet size matching <c>CapturedPacketReader.MaxPacketSize</c>.</summary>
    public const int MaxPacketSize = ushort.MaxValue;

    /// <summary>JSON envelope DTO used when reading/writing normalized capture files.</summary>
    private sealed record JsonFrameDto(
        [property: JsonPropertyName("direction")] string Direction,
        [property: JsonPropertyName("hex")] string Hex,
        [property: JsonPropertyName("timestampTicks")] long TimestampTicks = 0,
        [property: JsonPropertyName("connectionId")] string? ConnectionId = null,
        [property: JsonPropertyName("sessionId")] string? SessionId = null);

    private sealed record JsonCaptureDto(
        [property: JsonPropertyName("realm")] string? Realm,
        [property: JsonPropertyName("connectionId")] string? ConnectionId,
        [property: JsonPropertyName("sessionId")] string? SessionId,
        [property: JsonPropertyName("frames")] IReadOnlyList<JsonFrameDto> Frames);

    /// <summary>Gets the header size in bytes matching <c>ArrayExtensions.GetPacketHeaderSize</c>.</summary>
    public static int GetHeaderSize(byte prefix) => prefix switch
    {
        0xC1 or 0xC3 => 2,
        0xC2 or 0xC4 => 3,
        _ => 0,
    };

    /// <summary>Gets the declared frame length matching <c>ArrayExtensions.GetPacketSize</c>.</summary>
    public static int GetFrameLength(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 2)
        {
            return 0;
        }

        return buffer[0] switch
        {
            0xC1 or 0xC3 => buffer[1],
            0xC2 or 0xC4 => buffer.Length >= 3 ? (buffer[1] << 8) | buffer[2] : 0,
            _ => 0,
        };
    }

    /// <summary>
    /// Splits a raw concatenated decrypted C1/C2/C3/C4 byte stream into complete frames,
    /// enforcing the same framing rules as <c>CapturedPacketReader</c> / <c>PacketPipeReaderBase</c>.
    /// </summary>
    public static IReadOnlyList<PacketFrame> ReadRawStream(
        ReadOnlySpan<byte> stream,
        PacketDirection direction,
        string? connectionId = null,
        string? sessionId = null)
    {
        var frames = new List<PacketFrame>();
        var offset = 0;

        while (offset < stream.Length)
        {
            var remaining = stream[offset..];
            if (remaining.Length < 3)
            {
                throw new FormatException($"Truncated packet header at stream offset {offset} ({remaining.Length} byte(s) remaining).");
            }

            var prefix = remaining[0];
            var minimumLength = prefix switch
            {
                0xC1 or 0xC3 => 3,
                0xC2 or 0xC4 => 4,
                _ => throw new FormatException($"Invalid packet prefix 0x{prefix:X2} at stream offset {offset}."),
            };

            var length = GetFrameLength(remaining);
            if (length < minimumLength || length > MaxPacketSize)
            {
                throw new FormatException($"Invalid packet length {length} for prefix 0x{prefix:X2} at stream offset {offset} (allowed {minimumLength}..{MaxPacketSize}).");
            }

            if (remaining.Length < length)
            {
                throw new FormatException($"Truncated packet payload at stream offset {offset}: declared length {length}, available {remaining.Length}.");
            }

            var payload = remaining[..length].ToArray();
            frames.Add(new PacketFrame(direction, payload, TimeSpan.Zero, connectionId, sessionId));
            offset += length;
        }

        return frames;
    }

    /// <summary>
    /// Reads the semicolon-delimited format written by <c>CapturedConnectionExtensions.SaveToFile</c>
    /// and read by <c>ArchivedSession</c>: line 1 start timestamp, followed by
    /// <c>ticks;toServer;size;hexBytes[;sequence]</c>.
    /// </summary>
    public static IReadOnlyList<PacketFrame> ReadCaptureCsv(string content, string? connectionId = null, string? sessionId = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        var frames = new List<PacketFrame>();
        using var reader = new StringReader(content);

        // First line is the session start timestamp (ignored for deterministic replay comparison).
        _ = reader.ReadLine();

        var lineNumber = 1;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var fields = line.Split(';');
            if (fields.Length < 4
                || !long.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)
                || !bool.TryParse(fields[1], out var toServer)
                || !int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var declaredSize)
                || declaredSize < 3)
            {
                throw new FormatException($"Invalid capture CSV record at line {lineNumber}.");
            }

            var payload = ParseHex(fields[3]);
            if (payload.Length != declaredSize)
            {
                throw new FormatException($"Capture CSV byte length mismatch at line {lineNumber}: declared {declaredSize}, parsed {payload.Length}.");
            }

            var direction = toServer ? PacketDirection.C2S : PacketDirection.S2C;
            frames.Add(new PacketFrame(direction, payload, new TimeSpan(ticks), connectionId, sessionId));
        }

        return frames;
    }

    /// <summary>Reads normalized frames from a JSON capture envelope or bare JSON array of frame objects.</summary>
    public static IReadOnlyList<PacketFrame> ReadNormalizedJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };

        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });

        string? defaultConnectionId = null;
        string? defaultSessionId = null;
        IReadOnlyList<JsonFrameDto> dtos;

        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            dtos = JsonSerializer.Deserialize<List<JsonFrameDto>>(json, options)
                ?? throw new FormatException("Capture JSON array deserialized to null.");
        }
        else if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            var envelope = JsonSerializer.Deserialize<JsonCaptureDto>(json, options)
                ?? throw new FormatException("Capture JSON envelope deserialized to null.");
            defaultConnectionId = envelope.ConnectionId;
            defaultSessionId = envelope.SessionId;
            dtos = envelope.Frames ?? throw new FormatException("Capture JSON envelope is missing 'frames'.");
        }
        else
        {
            throw new FormatException("Capture JSON root must be an object ({ frames: [...] }) or an array of frames.");
        }

        var result = new List<PacketFrame>(dtos.Count);
        for (var i = 0; i < dtos.Count; i++)
        {
            var dto = dtos[i];
            var direction = ParseDirection(dto.Direction, i);
            var payload = ParseHex(dto.Hex);
            result.Add(new PacketFrame(
                direction,
                payload,
                new TimeSpan(dto.TimestampTicks),
                dto.ConnectionId ?? defaultConnectionId,
                dto.SessionId ?? defaultSessionId));
        }

        return result;
    }

    /// <summary>Loads frames from disk using <c>auto</c>, <c>csv</c>, <c>raw</c>, or <c>json</c> format selection.</summary>
    public static IReadOnlyList<PacketFrame> LoadFromFile(string path, string format = "auto", PacketDirection rawDirection = PacketDirection.S2C)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Capture file not found: '{path}'.", path);
        }

        var resolvedFormat = format.Trim().ToLowerInvariant();
        if (resolvedFormat == "auto")
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            resolvedFormat = ext switch
            {
                ".json" => "json",
                ".csv" or ".cap" or ".txt" => "csv",
                ".bin" or ".raw" => "raw",
                _ => throw new FormatException($"Cannot infer capture format from extension '{ext}'. Specify --format csv|raw|json."),
            };
        }

        return resolvedFormat switch
        {
            "json" => ReadNormalizedJson(File.ReadAllText(path)),
            "csv" => ReadCaptureCsv(File.ReadAllText(path)),
            "raw" => ReadRawStream(File.ReadAllBytes(path), rawDirection),
            _ => throw new FormatException($"Unknown capture format '{format}'. Expected: auto, csv, raw, json."),
        };
    }

    /// <summary>Extracts only client-to-server (C2S) frames for feeding into a replay driver.</summary>
    public static IReadOnlyList<PacketFrame> ExtractC2SFrames(IEnumerable<PacketFrame> frames)
        => frames.Where(f => f.Direction == PacketDirection.C2S).ToArray();

    /// <summary>Extracts only server-to-client (S2C) frames for byte-stream parity comparison.</summary>
    public static IReadOnlyList<PacketFrame> ExtractS2CFrames(IEnumerable<PacketFrame> frames)
        => frames.Where(f => f.Direction == PacketDirection.S2C).ToArray();

    /// <summary>Formats bytes as uppercase space-separated hex matching <c>ArrayExtensions.AsString</c>.</summary>
    public static string FormatHex(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return string.Empty;
        }

        return string.Join(' ', bytes.ToArray().Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
    }

    /// <summary>Parses either space-separated (<c>C1 04 00 01</c>) or compact (<c>C1040001</c>) hex strings.</summary>
    public static byte[] ParseHex(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        var cleaned = hex.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Trim();
        if (cleaned.Length == 0)
        {
            return [];
        }

        if ((cleaned.Length % 2) != 0)
        {
            throw new FormatException($"Hex byte string must have an even number of digits (length {cleaned.Length}).");
        }

        return Convert.FromHexString(cleaned);
    }

    private static PacketDirection ParseDirection(string value, int index)
    {
        var normalized = value?.Trim();
        if (string.Equals(normalized, "C2S", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "C->S", StringComparison.OrdinalIgnoreCase))
        {
            return PacketDirection.C2S;
        }

        if (string.Equals(normalized, "S2C", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "S->C", StringComparison.OrdinalIgnoreCase))
        {
            return PacketDirection.S2C;
        }

        throw new FormatException($"Invalid packet direction '{value}' at frame index {index}. Expected C2S, C->S, S2C, or S->C.");
    }
}
