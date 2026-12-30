// <copyright file="IHubProLlmAdvisoryHook.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AiGm;

using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Optional advisory-only hook for Hub Pro LLM phrasing refinement.
/// Implementations must never mutate server state or override live configuration facts.
/// </summary>
public interface IHubProLlmAdvisoryHook
{
    /// <summary>
    /// Optionally refines the phrasing of a grounded built-in FAQ answer using the live config snapshot.
    /// </summary>
    /// <param name="request">The grounded request containing the question, topic, live snapshot, and built-in answer.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An advisory response, or <see langword="null"/> to keep the built-in answer.</returns>
    Task<AiGmAdvisoryResponse?> TryRefineAsync(AiGmAdvisoryRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Grounded input passed to <see cref="IHubProLlmAdvisoryHook"/>.
/// </summary>
/// <param name="Question">The player's original question.</param>
/// <param name="Language">The resolved response language.</param>
/// <param name="Topic">The classified topic.</param>
/// <param name="Snapshot">The authoritative live server configuration snapshot.</param>
/// <param name="BuiltInAnswer">The deterministic fact-grounded answer produced by the built-in resolver.</param>
public sealed record AiGmAdvisoryRequest(
    string Question,
    AiGmLanguage Language,
    AiGmTopic Topic,
    LiveConfigFactSnapshot Snapshot,
    string BuiltInAnswer);

/// <summary>
/// Advisory-only response returned by <see cref="IHubProLlmAdvisoryHook"/>.
/// </summary>
/// <param name="AdvisoryAnswer">The refined advisory phrasing, or <see langword="null"/> to fall back.</param>
/// <param name="UsedProLlm">Whether a Hub Pro LLM produced the advisory phrasing.</param>
public sealed record AiGmAdvisoryResponse(
    string? AdvisoryAnswer,
    bool UsedProLlm);
