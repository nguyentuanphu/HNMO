// <copyright file="StructuralList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Generators.Internal;

/// <summary>
/// Value-equatable immutable sequence wrapper used by persistence generator pipeline models.
/// </summary>
/// <typeparam name="TItem">The element type implementing structural equality.</typeparam>
internal readonly struct StructuralList<TItem> : IEquatable<StructuralList<TItem>>
    where TItem : IEquatable<TItem>
{
    private readonly TItem[]? _elements;

    public StructuralList(TItem[] elements)
    {
        this._elements = elements;
    }

    public int Count => this._elements?.Length ?? 0;

    public TItem this[int index] => this._elements![index];

    public bool Equals(StructuralList<TItem> other)
    {
        var left = this._elements;
        var right = other._elements;
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        var leftLen = left?.Length ?? 0;
        var rightLen = right?.Length ?? 0;
        if (leftLen != rightLen)
        {
            return false;
        }

        for (var i = 0; i < leftLen; i++)
        {
            if (!left![i].Equals(right![i]))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj)
    {
        return obj is StructuralList<TItem> other && this.Equals(other);
    }

    public override int GetHashCode()
    {
        var items = this._elements;
        if (items is null || items.Length == 0)
        {
            return 0;
        }

        unchecked
        {
            var hash = 17;
            for (var i = 0; i < items.Length; i++)
            {
                hash = (hash * 31) + items[i].GetHashCode();
            }

            return hash;
        }
    }
}
