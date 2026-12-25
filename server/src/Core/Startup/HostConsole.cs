// <copyright file="HostConsole.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using System.Threading;

/// <summary>Reads the commands which somebody types into the window of the server.</summary>
public static class HostConsole
{
    /// <summary>Waits for the command which ends the server.</summary>
    /// <param name="input">Where the commands come from.</param>
    /// <param name="shutdown">Ends the server.</param>
    /// <param name="cancellationToken">Ends when the server ends in another way.</param>
    /// <returns>The task. It also ends at the end of the input; then the server goes on.</returns>
    public static async Task RunAsync(TextReader input, Action shutdown, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested
            && await input.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.Trim().ToLowerInvariant() is "shutdown" or "exit")
            {
                shutdown();
                return;
            }
        }
    }
}
