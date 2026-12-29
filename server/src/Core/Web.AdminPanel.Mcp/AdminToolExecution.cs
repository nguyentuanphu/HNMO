// <copyright file="AdminToolExecution.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

/// <summary>Executes MCP tool calls and maps operational exceptions to structured <see cref="CallToolResult"/> payloads (§3.7).</summary>
internal static class AdminToolExecution
{
    private static readonly JsonSerializerOptions WebOptions = CreateOptions();

    /// <summary>Runs <paramref name="action"/> and serializes its result or maps exceptions to <c>hnmo/errorKind</c>.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="action">The tool execution delegate.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The MCP tool result.</returns>
    public static async Task<CallToolResult> RunAsync<T>(Func<Task<T>> action, ILogger logger)
    {
        try
        {
            var result = await action().ConfigureAwait(false);
            var json = JsonSerializer.Serialize(result, WebOptions);
            return new CallToolResult
            {
                IsError = false,
                Content = [new TextContentBlock { Text = json }],
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (AdminResourceNotFoundException ex)
        {
            return ErrorResult("not_found", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return ErrorResult("validation", ex.Message);
        }
        catch (FormatException ex)
        {
            return ErrorResult("validation", ex.Message);
        }
        catch (JsonException ex)
        {
            return ErrorResult("validation", $"Invalid JSON input: {ex.Message}");
        }
        catch (OverflowException)
        {
            return ErrorResult("validation", "Numeric value is out of range.");
        }
        catch (AdminOperationException ex)
        {
            var kind = ex.Kind switch
            {
                AdminOperationErrorKind.Forbidden => "forbidden",
                AdminOperationErrorKind.InvalidInput => "validation",
                AdminOperationErrorKind.Unavailable => "unavailable",
                AdminOperationErrorKind.Conflict or AdminOperationErrorKind.Uncertain => "conflict",
                _ => "operation_error",
            };
            return ErrorResult(kind, ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled MCP tool execution error.");
            return ErrorResult("internal", "The operation failed; check the server log for details.");
        }
    }

    /// <summary>Builds a structured MCP error result with <c>hnmo/errorKind</c> metadata.</summary>
    /// <param name="kind">The error kind string.</param>
    /// <param name="message">The user-facing error message.</param>
    /// <returns>The error <see cref="CallToolResult"/>.</returns>
    public static CallToolResult ErrorResult(string kind, string message)
        => new()
        {
            IsError = true,
            Content = [new TextContentBlock { Text = message }],
            Meta = new JsonObject { ["hnmo/errorKind"] = kind },
        };

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
