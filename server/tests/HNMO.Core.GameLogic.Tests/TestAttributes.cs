// <copyright file="TestAttributes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Collections;

/// <summary>
/// Attributes which tests write directly. Missing ones are 0.
/// </summary>
internal sealed class TestAttributes : ICombatAttributes, IEnumerable
{
    private readonly Dictionary<CombatAttribute, float> _values = [];

    public float this[CombatAttribute attribute]
    {
        get => this._values.GetValueOrDefault(attribute);
        set => this._values[attribute] = value;
    }

    public void Add(CombatAttribute attribute, float value) => this._values[attribute] = value;

    public IEnumerator GetEnumerator() => this._values.GetEnumerator();
}
