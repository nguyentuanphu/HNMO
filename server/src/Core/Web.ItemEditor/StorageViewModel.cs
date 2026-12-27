// <copyright file="StorageViewModel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.ItemEditor;

using HNMO.DataModel.Entities;

/// <summary>Grid metadata and slot layout for an <see cref="ItemStorage"/>.</summary>
public sealed class StorageViewModel
{
    /// <summary>Initializes a new instance of the <see cref="StorageViewModel"/> class.</summary>
    /// <param name="storage">The item storage.</param>
    /// <param name="storageType">The storage type.</param>
    /// <param name="rows">Grid row count.</param>
    /// <param name="columns">Grid column count.</param>
    /// <param name="startSlot">First slot index in this grid.</param>
    public StorageViewModel(ItemStorage storage, StorageType storageType, byte rows, byte columns, byte startSlot)
    {
        this.Storage = storage;
        this.StorageType = storageType;
        this.Rows = rows;
        this.Columns = columns;
        this.StartSlot = startSlot;
    }

    /// <summary>Gets the underlying item storage.</summary>
    public ItemStorage Storage { get; }

    /// <summary>Gets the storage type.</summary>
    public StorageType StorageType { get; }

    /// <summary>Gets the number of rows.</summary>
    public byte Rows { get; }

    /// <summary>Gets the number of columns.</summary>
    public byte Columns { get; }

    /// <summary>Gets the first slot index covered by this view model.</summary>
    public byte StartSlot { get; }

    /// <summary>Gets the exclusive end slot index covered by this view model.</summary>
    public int EndSlot => this.StartSlot + (this.Rows * this.Columns);
}
