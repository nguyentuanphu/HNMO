// <copyright file="TestWorldScope.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Collections.Concurrent;
using System.Threading;

/// <summary>
/// Marks the code of a test world, which exists in memory only next to the real one of the same program. What there is once
/// per program and not once per world (the register of items, the rows of the players' features, the shared coins) looks at
/// <see cref="Current"/> and leaves the real data alone.
/// </summary>
/// <remarks>
/// The mark holds for the code which entered it and for everything that starts from there (tasks and timers), and for nothing
/// else: the real world works as always.
/// </remarks>
public sealed class TestWorldScope
{
    private static readonly AsyncLocal<TestWorldScope?> Running = new();

    /// <summary>Gets the test world to which the running code belongs; <c>null</c> in the real one.</summary>
    public static TestWorldScope? Current => Running.Value;

    /// <summary>Gets what this world has instead of the real data, by a name.</summary>
    public ConcurrentDictionary<string, object> Stores { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Marks the running code until the result is disposed.
    /// </summary>
    /// <returns>Ends it. What was started meanwhile stays marked.</returns>
    public IDisposable Enter()
    {
        var visit = new Visit(Running.Value);
        Running.Value = this;
        return visit;
    }

    private sealed class Visit(TestWorldScope? previous) : IDisposable
    {
        public void Dispose() => Running.Value = previous;
    }
}
