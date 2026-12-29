// <copyright file="WalkRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Pathfinding;

/// <summary>
/// Decides what the server accepts when a client starts or stops walking.
/// </summary>
public static class WalkRules
{
    private const double SmallDistance = 1.5;

    /// <summary>Cuts a path before its first step onto a tile which isn't walkable.</summary>
    /// <param name="terrain">The terrain.</param>
    /// <param name="steps">The requested steps.</param>
    /// <returns>The steps which can be walked. If there are none, the walk has to be rejected.</returns>
    public static ReadOnlyMemory<WalkingStep> CutAtObstacle(GameMapTerrain terrain, ReadOnlyMemory<WalkingStep> steps)
    {
        var count = 0;
        foreach (var step in steps.Span)
        {
            if (Math.Abs(step.To.X - step.From.X) > 1 || Math.Abs(step.To.Y - step.From.Y) > 1 || !IsWalkable(terrain, step.To))
            {
                break;
            }

            count++;
        }

        return steps[..count];
    }

    /// <summary>Determines whether a walk can start where the client says that it is.</summary>
    /// <param name="terrain">The terrain.</param>
    /// <param name="serverPosition">The position of the character on the server.</param>
    /// <param name="clientPosition">The position which the client reports.</param>
    /// <param name="largestOffset">The accepted distance, see <see cref="StepDelays.GetWalkStartOffset"/>.</param>
    /// <returns><c>true</c> if the server can take over the position of the client.</returns>
    public static bool CanStartAt(GameMapTerrain terrain, Point serverPosition, Point clientPosition, double largestOffset)
    {
        return serverPosition.EuclideanDistanceTo(clientPosition) <= largestOffset && IsWalkable(terrain, clientPosition);
    }

    /// <summary>Decides about a stop of a character which stands still on the server.</summary>
    /// <param name="serverPosition">The position of the character on the server.</param>
    /// <param name="stopPoint">The position which the client reports.</param>
    /// <returns>The verdict.</returns>
    public static StopVerdict JudgeStopWhileStanding(Point serverPosition, Point stopPoint)
    {
        return serverPosition.EuclideanDistanceTo(stopPoint) <= SmallDistance ? StopVerdict.Ignore : StopVerdict.CorrectClient;
    }

    /// <summary>Decides about a stop of a character which walks on the server.</summary>
    /// <param name="terrain">The terrain.</param>
    /// <param name="serverPosition">The position of the character on the server.</param>
    /// <param name="stopPoint">The position which the client reports.</param>
    /// <param name="isOnWalk">Whether the reported position is part of the current walk.</param>
    /// <param name="lagOffset">How far client and server may be apart, see <see cref="StepDelays.GetLagOffset"/>.</param>
    /// <returns>The verdict.</returns>
    public static StopVerdict JudgeStopWhileWalking(GameMapTerrain terrain, Point serverPosition, Point stopPoint, bool isOnWalk, double lagOffset)
    {
        var distance = serverPosition.EuclideanDistanceTo(stopPoint);
        var isPlausible = stopPoint == serverPosition
            || (isOnWalk && distance <= lagOffset)
            || (distance <= SmallDistance && IsWalkable(terrain, stopPoint));
        return isPlausible ? StopVerdict.TakeOver : StopVerdict.CorrectClient;
    }

    private static bool IsWalkable(GameMapTerrain terrain, Point tile) => terrain.WalkMap[tile.X, tile.Y];
}
