// <copyright file="LiveEventStream.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

/// <summary>
/// Writes the game server's updates of one character as events, and leaves out what the page knows already.
/// </summary>
internal sealed class LiveEventStream(HttpResponse response)
{
    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(15);

    private string? _sessionId;
    private long _lootSequence;
    private long _alertSequence;
    private string? _lastState;
    private string? _lastBag;
    private string? _lastMinimap;
    private DateTimeOffset _lastWriteUtc = DateTimeOffset.UtcNow;

    /// <summary>
    /// Creates the request for the next update.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="password">Optional session password when signed in with password authentication.</param>
    /// <returns>The body of the request.</returns>
    public object CreateRequest(string loginName, string characterName, string? password = null)
        => new { loginName, password, characterName, sessionId = this._sessionId, lootAfter = this._lootSequence, alertsAfter = this._alertSequence };

    /// <summary>
    /// Writes what is new in the update.
    /// </summary>
    /// <param name="update">The update.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task WriteAsync(JsonElement update, CancellationToken cancellationToken)
    {
        var hasWritten = false;
        if (TryGetObject(update, "state", out var state))
        {
            var bag = TryGetObject(state, "bag", out var bagElement) ? bagElement.GetRawText() : null;
            var stateWithoutBag = Copy(state, "bag");
            var isNewBag = bag is not null && bag != this._lastBag;
            var comparable = Copy(state, "bag", "updatedUtc");
            if (isNewBag || comparable != this._lastState)
            {
                this._lastState = comparable;
                this._lastBag = bag ?? this._lastBag;
                await this.WriteEventAsync("state", isNewBag ? state.GetRawText() : stateWithoutBag, cancellationToken).ConfigureAwait(false);
                hasWritten = true;
            }
        }

        if (TryGetObject(update, "minimap", out var minimap) && Copy(minimap, "updatedUtc") is var comparableMap && comparableMap != this._lastMinimap)
        {
            this._lastMinimap = comparableMap;
            await this.WriteEventAsync("minimap", minimap.GetRawText(), cancellationToken).ConfigureAwait(false);
            hasWritten = true;
        }

        if (TryGetObject(update, "news", out var news))
        {
            if (news.TryGetProperty("loot", out var loot) && loot.ValueKind == JsonValueKind.Array && loot.GetArrayLength() > 0)
            {
                await this.WriteEventAsync("loot", loot.GetRawText(), cancellationToken).ConfigureAwait(false);
                hasWritten = true;
            }

            if (news.TryGetProperty("alerts", out var alerts) && alerts.ValueKind == JsonValueKind.Array)
            {
                foreach (var alert in alerts.EnumerateArray())
                {
                    await this.WriteEventAsync("alert", alert.GetRawText(), cancellationToken).ConfigureAwait(false);
                    hasWritten = true;
                }
            }

            this._sessionId = news.TryGetProperty("sessionId", out var sessionId) ? sessionId.GetString() : this._sessionId;
            this._lootSequence = news.TryGetProperty("lootSequence", out var lootSequence) ? lootSequence.GetInt64() : this._lootSequence;
            this._alertSequence = news.TryGetProperty("alertSequence", out var alertSequence) ? alertSequence.GetInt64() : this._alertSequence;
        }

        if (!hasWritten && DateTimeOffset.UtcNow - this._lastWriteUtc >= KeepAliveInterval)
        {
            await response.WriteAsync(": keepalive\n\n", cancellationToken).ConfigureAwait(false);
            hasWritten = true;
        }

        if (hasWritten)
        {
            this._lastWriteUtc = DateTimeOffset.UtcNow;
            await response.Body.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Writes the reason why the stream ends.
    /// </summary>
    /// <param name="error">The code of the reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task WriteErrorAsync(string error, CancellationToken cancellationToken)
    {
        await this.WriteEventAsync("error", $"{{\"error\":\"{error}\"}}", cancellationToken).ConfigureAwait(false);
        await response.Body.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static bool TryGetObject(JsonElement parent, string name, out JsonElement value)
        => parent.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;

    // The text of an object without some of its parts, also inside of it: "updatedUtc" stands in the character of the state.
    private static string Copy(JsonElement source, params string[] without)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            Write(writer, source);
        }

        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);

        void Write(Utf8JsonWriter writer, JsonElement element)
        {
            writer.WriteStartObject();
            foreach (var property in element.EnumerateObject().Where(property => !without.Contains(property.Name)))
            {
                writer.WritePropertyName(property.Name);
                if (property.Value.ValueKind == JsonValueKind.Object)
                {
                    Write(writer, property.Value);
                }
                else
                {
                    property.Value.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }
    }

    // The data must stay on one line; line breaks in JSON are only between its parts, never inside a text.
    private Task WriteEventAsync(string name, string json, CancellationToken cancellationToken)
        => response.WriteAsync($"event: {name}\ndata: {json.ReplaceLineEndings(string.Empty)}\n\n", cancellationToken);
}
