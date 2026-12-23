// <copyright file="WalkingSteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;

/// <summary>The directions of a walk as the client gets them: two in each byte.</summary>
internal sealed class WalkingSteps
{
    private WalkingSteps(Direction rotation, int count, byte[] data)
    {
        this.Rotation = rotation;
        this.Count = count;
        this.Data = data;
    }

    /// <summary>Gets the direction which counts as the rotation.</summary>
    public Direction Rotation { get; }

    /// <summary>Gets the number of the other directions.</summary>
    public int Count { get; }

    /// <summary>Gets the packed directions.</summary>
    public byte[] Data { get; }

    /// <summary>Packs the directions of a walk.</summary>
    /// <param name="steps">The steps, the last one first.</param>
    /// <param name="rotation">The rotation if there are no steps.</param>
    /// <returns>The packed directions.</returns>
    /// <remarks>Quirk: with three directions, or with more than four, the packet has no place for all of them.</remarks>
    public static WalkingSteps Pack(IReadOnlyList<WalkingStep> steps, Direction rotation)
    {
        if (steps.Count == 0)
        {
            return new(rotation, 0, []);
        }

        var count = steps.Count - 1;
        var size = count == 0 ? 0 : (count / 2) + 2;
        var data = new byte[size];
        if (count > 0)
        {
            data[0] = (byte)((steps[0].Direction.ToPacketByte() << 4) | size);
        }

        for (var i = 0; i < size - 1; i += 2)
        {
            var second = i + 1 < count ? steps[i + 1].Direction.ToPacketByte() : 0;
            data[1 + (i / 2)] = (byte)((steps[i].Direction.ToPacketByte() << 4) | second);
        }

        return new(steps[count].Direction, count, data);
    }
}
