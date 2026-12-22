// <copyright file="State.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// A state of a <see cref="StateMachine"/>.
/// </summary>
public sealed class State
{
    /// <summary>
    /// Initializes a new instance of the <see cref="State"/> class.
    /// </summary>
    /// <param name="id">The unique identifier.</param>
    /// <param name="name">The name.</param>
    public State(Guid id, string name)
    {
        this.Id = id;
        this.Name = name;
    }

    /// <summary>Gets the unique identifier.</summary>
    public Guid Id { get; }

    /// <summary>Gets the name.</summary>
    public string Name { get; }

    /// <summary>Gets the states which can follow. A state without any is final.</summary>
    public IReadOnlyCollection<State> PossibleTransitions { get; internal set; } = [];

    /// <inheritdoc />
    public override string ToString() => this.Name;
}
