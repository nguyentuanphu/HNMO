// <copyright file="AdminChangeExecution.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Persistence;

/// <summary>Helpers for authorized two-phase preview/apply execution (§3.2, §4.2).</summary>
internal static class AdminChangeExecution
{
    /// <summary>Authorizes the caller and rejects MCP writes when <paramref name="settings"/> is read-only.</summary>
    /// <param name="executor">The operation executor.</param>
    /// <param name="settings">The write settings.</param>
    /// <param name="requiredRole">The required role.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The authorized actor.</returns>
    internal static async ValueTask<AdminActor> RequireAsync(
        AdminOperationExecutor executor,
        AdminWriteSettings settings,
        string requiredRole,
        CancellationToken cancellationToken,
        string? operation = null)
    {
        var actor = await executor.RequireAsync(requiredRole, cancellationToken, operation).ConfigureAwait(false);
        if (string.Equals(actor.Frontend, "mcp", StringComparison.OrdinalIgnoreCase) && settings.ReadOnly)
        {
            throw new AdminOperationException("MCP server is in read-only mode.", AdminOperationErrorKind.Conflict);
        }

        return actor;
    }

    /// <summary>Consumes the confirmation token and executes the audited save action.</summary>
    /// <param name="executor">The operation executor.</param>
    /// <param name="confirmations">The confirmation store.</param>
    /// <param name="actor">The actor.</param>
    /// <param name="requiredRole">The required role.</param>
    /// <param name="operation">The operation name.</param>
    /// <param name="arguments">The operation arguments.</param>
    /// <param name="change">The change diff object.</param>
    /// <param name="confirmationToken">The confirmation token.</param>
    /// <param name="save">The save callback.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The applied envelope.</returns>
    internal static async ValueTask<JsonObject> RunAsync(
        AdminOperationExecutor executor,
        AdminChangeConfirmation confirmations,
        AdminActor actor,
        string requiredRole,
        string operation,
        object arguments,
        JsonObject change,
        string? confirmationToken,
        Func<ValueTask> save,
        CancellationToken cancellationToken)
    {
        confirmations.Consume(actor, operation, arguments, change, confirmationToken);
        return await executor.ExecuteAsync(
            requiredRole,
            operation,
            arguments,
            async _ =>
            {
                await save().ConfigureAwait(false);
                return new JsonObject
                {
                    ["status"] = "applied",
                    ["change"] = change.DeepClone(),
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Commits <paramref name="context"/> and translates persistence failures to <see cref="AdminOperationErrorKind.Uncertain"/>.</summary>
    /// <param name="context">The persistence context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    internal static async ValueTask SaveAsync(IContext context, CancellationToken cancellationToken)
    {
        try
        {
            var saved = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            if (!saved)
            {
                throw new AdminOperationException("Persistence commit failed or could not be verified.", AdminOperationErrorKind.Uncertain);
            }
        }
        catch (AdminOperationException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new AdminOperationException("Persistence commit failed with an uncertain outcome.", AdminOperationErrorKind.Uncertain, ex);
        }
    }
}
