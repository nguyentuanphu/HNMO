// <copyright file="RealmBreaksPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.IO;

/// <summary>
/// A season breaks off in a purchase, at each step of the change of the shared coins, while another season goes on with the
/// same account. Set <c>HNMO_TEST_POSTGRES</c> to run it, see <see cref="RealmPostgresTestBase"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class RealmBreaksPostgresTests : RealmPostgresTestBase
{
    /// <summary>
    /// A season is killed in a purchase: between the two steps, after its own save, and after everything. The account is
    /// closed for the other seasons until the season starts again, and then it's either paid and delivered or neither.
    /// </summary>
    /// <param name="stage">Where the season is killed.</param>
    /// <param name="isPaid">Whether the purchase counts then.</param>
    /// <returns>A task.</returns>
    [TestCase("before-prepare", false)]
    [TestCase("after-prepare", false)]
    [TestCase("before-commit", false)]
    [TestCase("before-canonical-commit", true)]
    [TestCase("after-canonical-commit", true)]
    public async Task ABreakInAPurchaseIsSettledAtTheNextStartAsync(string stage, bool isPaid)
    {
        var reached = Path.Combine(Path.GetTempPath(), $"{this.Shared}-{stage}");
        var seasons = await Task.WhenAll(this.StartAsync("s6"), this.StartAsync("s9", ("HNMO_TEST_ASSET_BARRIER", stage), ("HNMO_TEST_ASSET_BARRIER_FILE", reached))).ConfigureAwait(false);
        var (other, broken) = (seasons[0], seasons[1]);
        await other.AskAsync("load test0 test1", this.Timeout).ConfigureAwait(false);
        await broken.AskAsync("load test0", this.Timeout).ConfigureAwait(false);
        var purchase = broken.AskAsync("buy test0", this.Timeout);
        while (!File.Exists(reached))
        {
            Assert.That(purchase.IsCompleted, Is.False, "the purchase stops");
            await Task.Delay(20, this.Timeout).ConfigureAwait(false);
        }

        File.Delete(reached);
        broken.Dispose();
        Assert.ThrowsAsync<IOException>(() => purchase);
        var isPrepared = stage is "after-prepare" or "before-commit" or "before-canonical-commit";
        Assert.That((await this.ReadAsync(this.Shared, "SELECT gid FROM pg_prepared_xacts WHERE database = current_database()").ConfigureAwait(false)).Count, Is.EqualTo(isPrepared ? 1 : 0));

        // The other season isn't stopped by it: other accounts go on, and the coins of this one are saved later.
        Assert.That((await other.AskAsync("recover", this.Timeout).ConfigureAwait(false)).ToString(), Is.EqualTo("""{"committed":0,"rolledBack":0}"""), "it isn't the change of this season");
        Assert.That(Saved(await other.AskAsync("earn test1 1", this.Timeout).ConfigureAwait(false)), Is.EqualTo("True"));
        Assert.That(Saved(await other.AskAsync("earn test0 5", this.Timeout).ConfigureAwait(false)), isPrepared ? Is.Not.EqualTo("True") : Is.EqualTo("True"));

        var next = await this.StartAsync("s9").ConfigureAwait(false);
        Assert.That(
            (await next.AskAsync("recover", this.Timeout).ConfigureAwait(false)).ToString(),
            Is.EqualTo($$"""{"committed":{{(isPrepared && isPaid ? 1 : 0)}},"rolledBack":{{(isPrepared && !isPaid ? 1 : 0)}}}"""));
        Assert.That(Saved(await other.AskAsync("earn test0 0", this.Timeout).ConfigureAwait(false)), Is.EqualTo("True"));
        Assert.That(await this.CoinsAsync("test0").ConfigureAwait(false), Is.EqualTo(StartCoins + 5 - (isPaid ? Price : 0)));
        Assert.That(await this.ReadAsync(next.Database, """SELECT count(*)::text FROM data."CashShopStorageItem" """).ConfigureAwait(false), Is.EqualTo(new[] { isPaid ? "1" : "0" }));

        // And the player goes on in the season which broke off.
        await next.AskAsync("load test0", this.Timeout).ConfigureAwait(false);
        Assert.That((await next.AskAsync("buy test0", this.Timeout).ConfigureAwait(false)).GetProperty("result").GetString(), Is.EqualTo("Success"));
        Assert.That(await this.FindCoinProblemsAsync().ConfigureAwait(false), Is.Empty);
        Assert.That(await this.FindLeftoversAsync().ConfigureAwait(false), Is.Empty);
    }
}
