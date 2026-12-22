// <copyright file="CollectionToStringAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using System.ComponentModel;

/// <summary>Keeps a collection of simple values in a text.</summary>
/// <typeparam name="T">The type of the values.</typeparam>
public class CollectionToStringAdapter<T> : ICollection<T>
    where T : struct
{
    private static readonly TypeConverter Converter = TypeDescriptor.GetConverter(typeof(T));

    private readonly Action<string> _textChanged;
    private readonly string _separator;
    private readonly List<T> _values;

    /// <summary>Initializes a new instance of the <see cref="CollectionToStringAdapter{T}"/> class.</summary>
    /// <param name="text">The current text.</param>
    /// <param name="textChanged">Gets the text after each change.</param>
    /// <param name="separator">The separator of the values.</param>
    public CollectionToStringAdapter(string? text, Action<string> textChanged, string separator = ";")
    {
        this._textChanged = textChanged;
        this._separator = separator;
        this._values = (text ?? string.Empty)
            .Split(separator, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => (T)Converter.ConvertFromInvariantString(x)!)
            .ToList();
    }

    /// <inheritdoc />
    public int Count => this._values.Count;

    /// <inheritdoc />
    public bool IsReadOnly => false;

    /// <inheritdoc />
    public void Add(T item)
    {
        this._values.Add(item);
        this.UpdateText();
    }

    /// <inheritdoc />
    public void Clear()
    {
        this._values.Clear();
        this.UpdateText();
    }

    /// <inheritdoc />
    public bool Contains(T item) => this._values.Contains(item);

    /// <inheritdoc />
    public void CopyTo(T[] array, int arrayIndex) => this._values.CopyTo(array, arrayIndex);

    /// <inheritdoc />
    public bool Remove(T item)
    {
        if (!this._values.Remove(item))
        {
            return false;
        }

        this.UpdateText();
        return true;
    }

    /// <inheritdoc />
    public IEnumerator<T> GetEnumerator() => this._values.GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    private void UpdateText() => this._textChanged(string.Join(this._separator, this._values.Select(x => Converter.ConvertToInvariantString(x))));
}
