// <copyright file="BotTestTurn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;

/// <summary>
/// The turn to run test bots on this computer. Every season is a program of its own, and only one of them may have it.
/// </summary>
/// <remarks>
/// It is an open file which nobody else can open. The system closes it with the program, so a crash never blocks the others.
/// </remarks>
internal static class BotTestTurn
{
    private static readonly string DefaultPath = Path.Combine(Path.GetTempPath(), $"hnmo-bot-test-run-{Environment.UserName}.lock");

    /// <summary>
    /// Takes the turn.
    /// </summary>
    /// <returns>Gives it back when it is disposed; <c>null</c> while another program has it.</returns>
    public static IDisposable? TryTake() => TryTake(DefaultPath);

    /// <summary>
    /// Takes the turn.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Gives it back when it is disposed; <c>null</c> while another program has it.</returns>
    internal static IDisposable? TryTake(string path)
    {
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
