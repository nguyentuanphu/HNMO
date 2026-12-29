// <copyright file="AdminOperationExecutor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.Extensions.Logging;

/// <summary>Executes admin operations with role/RBAC checks, MCP gates, and durable audit logging (§4.1).</summary>
public sealed class AdminOperationExecutor(
    IAdminOperationContext context,
    IAdminAuditRepository audit,
    AdminWriteSettings writeSettings,
    AdminAuditSettings auditSettings,
    ILogger<AdminOperationExecutor> logger,
    TimeProvider? time = null)
{
    private const int MaxAuditJsonLength = 16_384;
    private static readonly TimeSpan CompletionTimeout = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Gets the underlying audit repository.</summary>
    internal IAdminAuditRepository Audit => audit;

    /// <summary>Ensures an MCP actor's API key explicitly allows <paramref name="operation"/> (empty allowlist denies all).</summary>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="operation">The operation or MCP tool name.</param>
    public static void EnsureToolAllowed(AdminActor actor, string operation)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (string.Equals(actor.Frontend, "mcp", StringComparison.OrdinalIgnoreCase)
            && !AdminToolGroups.AllowsForApiKey(actor.AllowedToolGroups, operation))
        {
            throw new AdminOperationException($"Tool '{operation}' is not permitted for this API key.", AdminOperationErrorKind.Forbidden);
        }
    }

    /// <summary>Ensures an actor has <c>Administrator</c> role before modifying a privileged GM/Admin target.</summary>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="targetIsPrivileged">Whether the target account/character is privileged.</param>
    /// <param name="targetName">The target display name.</param>
    public static void EnsureCanTargetPrivileged(AdminActor actor, bool targetIsPrivileged, string targetName)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!targetIsPrivileged)
        {
            return;
        }

        var isAdmin = actor.Roles.Any(r => AdminRoles.GetEffectiveRoles(r).Contains(nameof(AdminRole.Administrator), StringComparer.OrdinalIgnoreCase));
        if (!isAdmin)
        {
            throw new AdminOperationException(
                $"Targeting privileged account '{targetName}' requires role '{nameof(AdminRole.Administrator)}'.",
                AdminOperationErrorKind.Forbidden);
        }
    }

    /// <summary>Authorizes the current actor for <paramref name="requiredRole"/> and optionally enforces MCP tool-group limits.</summary>
    /// <param name="requiredRole">The required role.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="operation">Optional operation/tool name to verify against API-key tool-group limits.</param>
    /// <returns>The authorized actor.</returns>
    public async ValueTask<AdminActor> RequireAsync(string requiredRole, CancellationToken cancellationToken, string? operation = null)
    {
        var actor = await context.GetActorAsync(cancellationToken).ConfigureAwait(false);
        var hasRole = actor.Roles.Any(r => AdminRoles.GetEffectiveRoles(r).Contains(requiredRole, StringComparer.OrdinalIgnoreCase));
        if (!hasRole && !IsRoleSatisfiedByPermissions(actor.Permissions, requiredRole))
        {
            throw new AdminOperationException($"Role '{requiredRole}' is required.", AdminOperationErrorKind.Forbidden);
        }

        if (operation is not null)
        {
            EnsureToolAllowed(actor, operation);
        }

        return actor;
    }

    /// <summary>Executes an audited operation (§4.1).</summary>
    /// <typeparam name="TResult">The result type.</typeparam>
    /// <param name="requiredRole">The required role.</param>
    /// <param name="operation">The operation name.</param>
    /// <param name="arguments">The arguments to sanitize and log.</param>
    /// <param name="action">The operation delegate.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="succeeded">Optional predicate determining whether the result represents success.</param>
    /// <returns>The operation result.</returns>
    public async ValueTask<TResult> ExecuteAsync<TResult>(
        string requiredRole,
        string operation,
        object? arguments,
        Func<AdminActor, ValueTask<TResult>> action,
        CancellationToken cancellationToken,
        Func<TResult, bool>? succeeded = null)
    {
        var actor = await this.RequireAsync(requiredRole, cancellationToken).ConfigureAwait(false);

        if (string.Equals(actor.Frontend, "mcp", StringComparison.OrdinalIgnoreCase))
        {
            EnsureToolAllowed(actor, operation);

            if (writeSettings.ReadOnly)
            {
                throw new AdminOperationException("MCP server is in read-only mode.", AdminOperationErrorKind.Conflict);
            }
        }

        var argsJson = AdminAuditSanitizer.Serialize(arguments);
        if (argsJson.Length > MaxAuditJsonLength)
        {
            throw new ArgumentException("The audit arguments exceed the size limit.", nameof(arguments));
        }

        var entry = new AdminAuditEntry
        {
            CreatedAt = this._time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.Name,
            Frontend = actor.Frontend,
            Operation = operation,
            ArgumentsJson = argsJson,
            Status = "Pending",
        };

        var isPanel = string.Equals(actor.Frontend, "panel", StringComparison.OrdinalIgnoreCase);
        var logOnly = isPanel && auditSettings.IsDemo;
        if (logOnly)
        {
            logger.LogWarning("Executing {Operation} in demo log-only mode for {Actor}.", operation, actor.Name);
        }
        else
        {
            try
            {
                await audit.AddAsync(entry, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (isPanel && actor.IsInitialSetup)
            {
                logOnly = true;
                logger.LogWarning(ex, "Audit storage unavailable during initial setup for {Operation}; running log-only.", operation);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Audit storage failed before {Operation}; aborting.", operation);
                throw new AdminOperationException("Audit storage is unavailable; operation aborted.", AdminOperationErrorKind.Unavailable, ex);
            }
        }

        TResult result;
        try
        {
            result = await action(actor).ConfigureAwait(false);
        }
        catch (AdminOperationException ex) when (ex.Kind == AdminOperationErrorKind.Uncertain)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (!logOnly)
            {
                await this.RecordOutcomeBestEffortAsync(entry.Id, "Failed", "{}", ex.Message).ConfigureAwait(false);
            }

            throw;
        }

        var outcome = succeeded is not null && !succeeded(result) ? "Refused" : "Succeeded";
        var resultJson = AdminAuditSanitizer.Serialize(result);
        if (resultJson.Length > MaxAuditJsonLength)
        {
            resultJson = "{\"truncated\":true}";
        }

        if (!logOnly)
        {
            try
            {
                using var cts = new CancellationTokenSource(CompletionTimeout);
                await audit.CompleteAsync(entry.Id, outcome, resultJson, null, cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                throw new AdminOperationException("Operation completed but audit completion could not be verified.", AdminOperationErrorKind.Uncertain, ex);
            }
        }

        return result;
    }

    private static bool IsRoleSatisfiedByPermissions(IReadOnlyDictionary<string, AdminPermissionLevel>? permissions, string requiredRole)
    {
        if (permissions is null)
        {
            return false;
        }

        if (string.Equals(requiredRole, nameof(AdminRole.Viewer), StringComparison.OrdinalIgnoreCase))
        {
            return permissions.Values.Any(v => v >= AdminPermissionLevel.View);
        }

        if (string.Equals(requiredRole, nameof(AdminRole.Operator), StringComparison.OrdinalIgnoreCase))
        {
            return (permissions.TryGetValue("Server", out var s) && s >= AdminPermissionLevel.Change)
                   || (permissions.TryGetValue("Players", out var p) && p >= AdminPermissionLevel.Change);
        }

        if (string.Equals(requiredRole, "CashShop", StringComparison.OrdinalIgnoreCase))
        {
            return permissions.TryGetValue("CashShop", out var c) && c >= AdminPermissionLevel.Change;
        }

        return false;
    }

    private async ValueTask RecordOutcomeBestEffortAsync(Guid id, string status, string resultJson, string? errorMessage)
    {
        try
        {
            using var cts = new CancellationTokenSource(CompletionTimeout);
            await audit.CompleteAsync(id, status, resultJson, errorMessage, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to record {Status} outcome for audit entry {AuditId}.", status, id);
        }
    }
}
