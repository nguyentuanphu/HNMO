// <copyright file="AdminOperationExecutor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.GameLogic;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.Extensions.Logging;

/// <summary>Enforces authorization and audits operations, with a log-only exception for setup/demo panel actions.</summary>
/// <param name="caller">The current caller.</param>
/// <param name="audit">The durable audit store.</param>
/// <param name="settings">The write safety policy.</param>
/// <param name="logger">The operational logger.</param>
/// <param name="auditSettings">The host-owned demo audit policy.</param>
/// <param name="users">The admin users, to find the host of an install from before K3 (K3 gift check).</param>
/// <param name="featureGate">Optional Hub runtime feature gate override.</param>
/// <param name="featureGateCheck">Optional custom operation feature-gate check returning a blocking feature id or <c>null</c>.</param>
/// <param name="disabledFeatureLookup">Optional operation-to-disabled-feature resolver override (tests).</param>
public sealed class AdminOperationExecutor(IAdminOperationContext caller, IAdminAuditRepository audit, AdminWriteSettings settings, ILogger<AdminOperationExecutor> logger, AdminAuditSettings auditSettings, IAdminUserRepository? users = null, IHubFeatureGate? featureGate = null, Func<string, string?>? featureGateCheck = null, Func<string, string?>? disabledFeatureLookup = null)
{
    /// <summary>Gets the underlying audit repository (K3 daily limit &amp; chain checks).</summary>
    internal IAdminAuditRepository Audit => audit;

    /// <summary>Gets the K3 gift check: host or delegate, reason, daily limit. Call it before giving items, zen, coins or points.</summary>
    public AdminGiftAuthority Gifts => new(audit, users, auditSettings);

    /// <summary>Checks an operation's role independently of its front end.</summary>
    /// <param name="role">The minimum role.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The authorized caller.</returns>
    public async ValueTask<AdminActor> RequireAsync(string role, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var actor = await caller.GetActorAsync(cancellationToken).ConfigureAwait(false);
        if (actor.Roles.SelectMany(AdminRoles.GetEffectiveRoles).Contains(role, StringComparer.Ordinal))
        {
            return actor;
        }

        if (actor.Permissions is { } perms && IsRoleSatisfiedByPermissions(role, perms))
        {
            return actor;
        }

        throw new AdminOperationException("The operation is not allowed for this caller.", AdminOperationErrorKind.Forbidden);
    }

    /// <summary>Checks an RBAC permission category and minimum access level independently of the front end.</summary>
    /// <param name="permissionId">Permission id from <see cref="AdminPermissionRegistry"/>.</param>
    /// <param name="requiredLevel">Minimum required level.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The authorized caller.</returns>
    public async ValueTask<AdminActor> RequirePermissionAsync(string permissionId, AdminPermissionLevel requiredLevel, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var actor = await caller.GetActorAsync(cancellationToken).ConfigureAwait(false);
        var effective = actor.Permissions ?? AdminPermissionRegistry.FromCsvRoles(string.Join(',', actor.Roles));
        if (effective.GetValueOrDefault(permissionId, AdminPermissionLevel.None) < requiredLevel)
        {
            throw new AdminOperationException("The operation is not allowed for this caller.", AdminOperationErrorKind.Forbidden);
        }

        return actor;
    }

    private static bool IsRoleSatisfiedByPermissions(string role, IReadOnlyDictionary<string, AdminPermissionLevel> permissions)
    {
        if (string.Equals(role, AdminRoles.Viewer, StringComparison.Ordinal))
        {
            return permissions.Values.Any(l => l >= AdminPermissionLevel.View);
        }

        if (string.Equals(role, AdminRoles.Operator, StringComparison.Ordinal))
        {
            return AdminPermissionRegistry.HasPermission(permissions, AdminPermissionRegistry.Server, AdminPermissionLevel.Change)
                || AdminPermissionRegistry.HasPermission(permissions, AdminPermissionRegistry.Players, AdminPermissionLevel.Change);
        }

        if (string.Equals(role, AdminRoles.CashShop, StringComparison.Ordinal))
        {
            return AdminPermissionRegistry.HasPermission(permissions, AdminPermissionRegistry.CashShop, AdminPermissionLevel.Change);
        }

        return false;
    }

    /// <summary>Runs an audited action. Arguments must be an explicit projection which excludes secrets.</summary>
    /// <typeparam name="T">The safe result type.</typeparam>
    /// <param name="role">The required role.</param>
    /// <param name="operation">The operation name.</param>
    /// <param name="arguments">An explicit, secret-free argument projection.</param>
    /// <param name="action">The action, including its validation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="succeeded">An optional result predicate for services which return a refusal status.</param>
    /// <returns>The action result.</returns>
    public async ValueTask<T> ExecuteAsync<T>(string role, string operation, object arguments, Func<AdminActor, ValueTask<T>> action, CancellationToken cancellationToken, Func<T, bool>? succeeded = null)
    {
        var actor = await this.RequireAsync(role, cancellationToken).ConfigureAwait(false);
        var customDeniedFeature = featureGateCheck?.Invoke(operation) ?? disabledFeatureLookup?.Invoke(operation);
        if (!string.IsNullOrWhiteSpace(customDeniedFeature))
        {
            throw new AdminOperationException($"This operation is disabled by Hub feature policy ({customDeniedFeature}).", AdminOperationErrorKind.Forbidden);
        }

        var effectiveGate = featureGate ?? HubFeatureGate.Default;
        if (!effectiveGate.IsOperationAllowed(operation)
            && FeatureGateCatalog.TryGetFeatureIdForOperation(operation, out var blockedFeature))
        {
            throw new AdminOperationException($"This operation is disabled by Hub feature policy ({blockedFeature}).", AdminOperationErrorKind.Forbidden);
        }

        if (actor.Frontend == "mcp" && !AdminToolGroups.Allows(actor.AllowedToolGroups, operation))
        {
            throw new AdminOperationException("This tool is excluded by the API key's allowlist.", AdminOperationErrorKind.Forbidden);
        }

        if (actor.Frontend == "mcp" && settings.ReadOnly)
        {
            throw new AdminOperationException("MCP writes are disabled. Enable AdminPanel:Mcp:ReadOnly=false explicitly.");
        }

        var entry = new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = DateTime.UtcNow,
            PrincipalId = actor.Id,
            PrincipalName = actor.Name,
            Frontend = actor.Frontend,
            Operation = operation,
            ArgumentsJson = AdminAuditSanitizer.Serialize(arguments),
        };
        if (entry.ArgumentsJson.Length > 16384)
        {
            throw new ArgumentException("The audit arguments exceed the size limit.", nameof(arguments));
        }

        var logOnly = actor.Frontend == "panel" && auditSettings.IsDemo;
        if (!logOnly)
        {
            try
            {
                await audit.AddAsync(entry, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (actor.Frontend == "panel" && actor.IsInitialSetup)
                {
                    logOnly = true;
                }
                else
                {
                    logger.LogError(ex, "The admin audit attempt could not be persisted; nothing was executed.");
                    throw new AdminOperationException("Audit storage is unavailable; nothing was executed. Check the admin database connection.", AdminOperationErrorKind.Unavailable);
                }
            }
        }

        if (logOnly)
        {
            logger.LogWarning("Non-durable panel audit attempt {AuditId}: principal {PrincipalId} ({PrincipalName}), operation {Operation}, arguments {ArgumentsJson}. Setup/demo history is kept only in logs.", entry.Id, actor.Id, actor.Name, operation, entry.ArgumentsJson);
        }

        T result;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            result = await action(actor).ConfigureAwait(false);
        }
        catch (AdminOperationException exception) when (exception.Kind == AdminOperationErrorKind.Uncertain)
        {
            // A transport/commit failure cannot prove rollback. Preserve Pending for operator reconciliation.
            throw;
        }
        catch (HNMO.Interfaces.HnmoStateOwnershipException exception)
        {
            await this.RecordOutcomeAsync(entry.Id, "Refused", "{}", logOnly).ConfigureAwait(false);
            throw new AdminOperationException(exception.Message, AdminOperationErrorKind.Conflict, exception);
        }
        catch
        {
            await this.RecordOutcomeAsync(entry.Id, "Failed", "{}", logOnly).ConfigureAwait(false);
            throw;
        }

        if (!await this.RecordOutcomeAsync(entry.Id, succeeded?.Invoke(result) == false ? "Refused" : "Succeeded", AdminAuditSanitizer.Serialize(result), logOnly).ConfigureAwait(false))
        {
            throw new AdminOperationException("The requested change may have completed, but its audit outcome could not be saved. Check the current state before retrying.", AdminOperationErrorKind.Uncertain);
        }

        return result;
    }

    private async ValueTask<bool> RecordOutcomeAsync(Guid id, string outcome, string resultJson, bool logOnly)
    {
        resultJson = resultJson.Length <= 16384 ? resultJson : "{\"truncated\":true}";
        if (logOnly)
        {
            logger.LogWarning("Non-durable panel audit outcome {AuditId}: {Outcome}, result {ResultJson}.", id, outcome, resultJson);
            return true;
        }

        try
        {
            // Completion must survive caller cancellation after the operation has changed state.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await audit.CompleteAsync(id, outcome, resultJson, timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not record outcome of admin action {AuditId}; its audit record remains pending.", id);
            return false;
        }
    }
}
