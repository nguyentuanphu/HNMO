// <copyright file="VectorModels.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness.Vectors;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// A single JSON parity test vector (<c>id</c>, <c>realm</c>, <c>input</c>, <c>expected</c>).
/// </summary>
public sealed record TestVector
{
    /// <summary>Gets the unique identifier of this vector.</summary>
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    /// <summary>Gets the realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>, or <c>all</c>).</summary>
    [JsonPropertyName("realm")]
    public required string Realm { get; init; }

    /// <summary>Gets the optional handler key overriding the enclosing suite handler.</summary>
    [JsonPropertyName("handler")]
    public string? Handler { get; init; }

    /// <summary>Gets the vector input payload.</summary>
    [JsonPropertyName("input")]
    public required JsonElement Input { get; init; }

    /// <summary>Gets the expected output payload.</summary>
    [JsonPropertyName("expected")]
    public required JsonElement Expected { get; init; }
}

/// <summary>
/// Optional wrapper format for a JSON file containing multiple test vectors under a shared handler.
/// Files may alternatively be a bare JSON array of <see cref="TestVector"/> entries.
/// </summary>
public sealed record VectorSuite
{
    /// <summary>Gets the default handler key for vectors in this suite.</summary>
    [JsonPropertyName("handler")]
    public string? Handler { get; init; }

    /// <summary>Gets the vectors contained in this suite.</summary>
    [JsonPropertyName("vectors")]
    public required IReadOnlyList<TestVector> Vectors { get; init; }
}

/// <summary>
/// Describes which side of a vector comparison mismatched.
/// </summary>
public enum VectorMismatchKind
{
    /// <summary>No handler pair was registered for the vector.</summary>
    MissingHandler,

    /// <summary>The old handler output differed from the vector's expected value.</summary>
    OldVsExpected,

    /// <summary>The new handler output differed from the vector's expected value.</summary>
    NewVsExpected,

    /// <summary>The new handler output differed from the old handler output.</summary>
    NewVsOld,

    /// <summary>Handler execution threw an exception (only the exception type/message is recorded, never source code).</summary>
    HandlerError,
}

/// <summary>
/// Exact mismatch entry formatted as <c>id / realm / input -&gt; expected vs actual</c>.
/// Never includes implementation source code.
/// </summary>
public sealed record VectorMismatch(
    string Id,
    RealmId Realm,
    VectorMismatchKind Kind,
    string InputJson,
    string ExpectedJson,
    string ActualJson,
    string? DifferingPath = null)
{
    /// <summary>Formats the mismatch in the standard parity report line format.</summary>
    public override string ToString()
    {
        var pathSuffix = string.IsNullOrEmpty(this.DifferingPath) ? string.Empty : $" (field {this.DifferingPath})";
        return $"{this.Id} / {RealmCatalog.Get(this.Realm).Key} / {this.InputJson} -> expected {this.ExpectedJson} vs actual {this.ActualJson} [{this.Kind}]{pathSuffix}";
    }
}

/// <summary>
/// Result of executing one or more vector suites across selected realms.
/// </summary>
public sealed record VectorRunReport(
    int TotalExecuted,
    int PassedCount,
    IReadOnlyList<VectorMismatch> Mismatches)
{
    /// <summary>Gets a value indicating whether every executed vector matched.</summary>
    public bool Success => this.Mismatches.Count == 0;
}

/// <summary>
/// Pair of handlers (old vs new) evaluated against a JSON vector input for a given realm.
/// </summary>
/// <param name="OldHandler">Adapter invoking the existing behavior.</param>
/// <param name="NewHandler">Implementation invoking the new HNMO Core behavior.</param>
public sealed record VectorHandlerPair(
    Func<RealmId, JsonElement, JsonElement> OldHandler,
    Func<RealmId, JsonElement, JsonElement> NewHandler);
