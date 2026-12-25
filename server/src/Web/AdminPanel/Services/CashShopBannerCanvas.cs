// <copyright file="CashShopBannerCanvas.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.Interfaces;

/// <summary>
/// Takes the pixels of an uploaded picture one by one, in any order, and gives the picture in the banner's size. Only a small
/// grid of averages is kept, never the whole picture. Transparent parts become black, like the shop's frame.
/// </summary>
internal sealed class CashShopBannerCanvas
{
    private readonly int _sourceWidth;
    private readonly int _sourceHeight;
    private readonly int _orientation;
    private readonly int[] _columns;
    private readonly int[] _rows;
    private readonly int _gridWidth;
    private readonly int _gridHeight;
    private readonly long[] _sums;
    private readonly int[] _counts;

    /// <summary>Initializes a new instance of the <see cref="CashShopBannerCanvas"/> class.</summary>
    /// <param name="sourceWidth">The width of the uploaded picture as it is stored.</param>
    /// <param name="sourceHeight">The height of the uploaded picture as it is stored.</param>
    /// <param name="orientation">The EXIF orientation (1-8): how a viewer has to turn the stored picture.</param>
    public CashShopBannerCanvas(int sourceWidth, int sourceHeight, int orientation)
    {
        this._sourceWidth = sourceWidth;
        this._sourceHeight = sourceHeight;
        this._orientation = orientation is >= 1 and <= 8 ? orientation : 1;
        var isTurned = this._orientation >= 5;
        this._columns = CreateCells(isTurned ? sourceHeight : sourceWidth, CashShopBannerStore.Width);
        this._rows = CreateCells(isTurned ? sourceWidth : sourceHeight, CashShopBannerStore.Height);
        this._gridWidth = this._columns[^1] + 1;
        this._gridHeight = this._rows[^1] + 1;
        this._sums = new long[this._gridWidth * this._gridHeight * 3];
        this._counts = new int[this._gridWidth * this._gridHeight];
    }

    /// <summary>Adds a pixel.</summary>
    /// <param name="x">The column in the stored picture.</param>
    /// <param name="y">The row in the stored picture.</param>
    /// <param name="red">Red.</param>
    /// <param name="green">Green.</param>
    /// <param name="blue">Blue.</param>
    /// <param name="alpha">Opacity.</param>
    public void Add(int x, int y, byte red, byte green, byte blue, byte alpha = 255)
    {
        var right = this._sourceWidth - 1 - x;
        var bottom = this._sourceHeight - 1 - y;
        var (column, row) = this._orientation switch
        {
            2 => (right, y),
            3 => (right, bottom),
            4 => (x, bottom),
            5 => (y, x),
            6 => (bottom, x),
            7 => (bottom, right),
            8 => (y, right),
            _ => (x, y),
        };
        var cell = (this._rows[row] * this._gridWidth) + this._columns[column];
        this._counts[cell]++;
        this._sums[cell * 3] += red * alpha;
        this._sums[(cell * 3) + 1] += green * alpha;
        this._sums[(cell * 3) + 2] += blue * alpha;
    }

    /// <summary>Gives the picture in the banner's size.</summary>
    /// <returns>The rows of red, green and blue bytes.</returns>
    public byte[][] ToRows()
    {
        var rows = new byte[CashShopBannerStore.Height][];
        for (var y = 0; y < rows.Length; y++)
        {
            rows[y] = new byte[CashShopBannerStore.Width * 3];
            var (top, bottom, down) = Neighbours(y, rows.Length, this._gridHeight);
            for (var x = 0; x < CashShopBannerStore.Width; x++)
            {
                var (left, right, across) = Neighbours(x, CashShopBannerStore.Width, this._gridWidth);
                for (var channel = 0; channel < 3; channel++)
                {
                    var upper = double.Lerp(this.Average(left, top, channel), this.Average(right, top, channel), across);
                    var lower = double.Lerp(this.Average(left, bottom, channel), this.Average(right, bottom, channel), across);
                    rows[y][(x * 3) + channel] = (byte)Math.Clamp((int)Math.Round(double.Lerp(upper, lower, down)), 0, 255);
                }
            }
        }

        return rows;
    }

    // Large pictures: several source pixels share a cell, so that at least the target size and less than twice of it is left.
    private static int[] CreateCells(int source, int target)
    {
        var perCell = Math.Max(1, source / target);
        var cells = new int[source];
        for (var i = 0; i < source; i++)
        {
            cells[i] = i / perCell;
        }

        return cells;
    }

    private static (int First, int Second, double Share) Neighbours(int target, int targetSize, int gridSize)
    {
        var position = Math.Clamp(((target + 0.5) * gridSize / targetSize) - 0.5, 0, gridSize - 1);
        var first = (int)position;
        return (first, Math.Min(first + 1, gridSize - 1), position - first);
    }

    private double Average(int column, int row, int channel)
    {
        var cell = (row * this._gridWidth) + column;
        return this._counts[cell] == 0 ? 0 : this._sums[(cell * 3) + channel] / (255.0 * this._counts[cell]);
    }
}
