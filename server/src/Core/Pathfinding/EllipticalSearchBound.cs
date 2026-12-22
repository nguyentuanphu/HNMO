// <copyright file="EllipticalSearchBound.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Evaluates the optional elliptical detour constraint focused on the search start and goal coordinates.
/// </summary>
internal readonly struct EllipticalSearchBound
{
    private readonly Point _originFocus;
    private readonly Point _goalFocus;
    private readonly int _spanBudget;
    private readonly int _spanBudgetSquared;
    private readonly bool _isActive;

    /// <summary>
    /// Initializes a new instance of the <see cref="EllipticalSearchBound"/> struct.
    /// </summary>
    /// <param name="originFocus">The search origin coordinate.</param>
    /// <param name="focusGoal">The search destination coordinate.</param>
    /// <param name="maximumSpan">The configured maximum distance (0 disables enforcement).</param>
    internal EllipticalSearchBound(Point originFocus, Point focusGoal, int maximumSpan)
    {
        this._originFocus = originFocus;
        this._goalFocus = focusGoal;
        this._spanBudget = maximumSpan;
        this._spanBudgetSquared = maximumSpan * maximumSpan;
        this._isActive = maximumSpan != 0;
    }

    /// <summary>
    /// Determines whether the straight-line distance between the endpoints already exceeds the configured bound.
    /// </summary>
    /// <returns><c>true</c> if the search must be rejected before preparing the network; otherwise, <c>false</c>.</returns>
    internal bool RejectsDirectEndpoints()
        => this._isActive && this._originFocus.EuclideanDistanceSquaredTo(this._goalFocus) > this._spanBudgetSquared;

    /// <summary>
    /// Determines whether routing through <paramref name="waypoint"/> violates the elliptical distance cap.
    /// </summary>
    /// <param name="waypoint">The candidate neighbor coordinate.</param>
    /// <returns><c>true</c> if the waypoint lies outside the permitted ellipse; otherwise, <c>false</c>.</returns>
    internal bool RejectsWaypoint(Point waypoint)
        => this._isActive && this.IsOutsidePermittedEllipse(waypoint);

    private bool IsOutsidePermittedEllipse(Point waypoint)
    {
        int originLegSquared = this._originFocus.EuclideanDistanceSquaredTo(waypoint);
        int goalLegSquared = waypoint.EuclideanDistanceSquaredTo(this._goalFocus);
        return originLegSquared > this._spanBudgetSquared
            || goalLegSquared > this._spanBudgetSquared
            || (Math.Sqrt(originLegSquared) + Math.Sqrt(goalLegSquared) > this._spanBudget);
    }
}
