// <copyright file="WaitingSaver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Trades;

using HNMO.DataModel.Entities;

/// <summary>Saves a trade as soon as the test says the result.</summary>
internal sealed class WaitingSaver : ITradeSaver
{
    /// <summary>Gets the task which ends when a trade is to be saved.</summary>
    public TaskCompletionSource Saving { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets the result, which the test sets.</summary>
    public TaskCompletionSource<TradeSaveResult> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <inheritdoc />
    public async ValueTask<TradeSaveResult> SaveAsync(Player first, Player second, IReadOnlyCollection<Item> toFirst, IReadOnlyCollection<Item> toSecond)
    {
        this.Saving.SetResult();
        return await this.Answer.Task.ConfigureAwait(false);
    }
}
