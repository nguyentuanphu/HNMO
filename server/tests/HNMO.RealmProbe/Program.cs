// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.RealmProbe;

using System.Globalization;
using System.Text.Json;

/// <summary>
/// One season as a process of its own, for the tests of several seasons at once. A season keeps what it knows of an
/// account per process (its realm, the last known coins), so several of them in one process wouldn't be the real thing.
/// It reads one command per line, and writes one line with JSON as answer.
/// </summary>
internal static class Program
{
    /// <summary>The start of a line with an answer; everything else is noise.</summary>
    private const string AnswerPrefix = ">> ";

    private static async Task<int> Main()
    {
        await using var realm = await Realm.StartAsync(
            Environment.GetEnvironmentVariable("HNMO_PROBE_DATABASE")!,
            Environment.GetEnvironmentVariable("HNMO_SHARED_DB_NAME")!).ConfigureAwait(false);
        Answer(new { ready = true });
        while (await Console.In.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            try
            {
                Answer(await ExecuteAsync(realm, words).ConfigureAwait(false));
            }
            catch (Exception ex)
            {
                Answer(new { error = ex.ToString() });
            }
        }

        return 0;
    }

    private static async Task<object> ExecuteAsync(Realm realm, string[] words) => words[0] switch
    {
        "load" => await realm.LoadAsync(words[1..]).ConfigureAwait(false),
        "play" => await realm.PlayAsync(Number(words[1]), Number(words[2])).ConfigureAwait(false),
        "buy" => await realm.BuyAsync(words[1]).ConfigureAwait(false),
        "buy-after-raise" => await realm.BuyAfterRaiseAsync(words[1]).ConfigureAwait(false),
        "earn" => await realm.EarnAsync(words[1], Number(words[2])).ConfigureAwait(false),
        "vault" => await realm.OpenVaultPageAsync(words[1], Number(words[2])).ConfigureAwait(false),
        "settle" => await realm.SettleAsync().ConfigureAwait(false),
        "recover" => await realm.RecoverAsync().ConfigureAwait(false),
        _ => throw new ArgumentException($"Unknown command {words[0]}."),
    };

    private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

    private static void Answer(object answer) => Console.WriteLine(AnswerPrefix + JsonSerializer.Serialize(answer));
}
