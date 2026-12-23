// <copyright file="PrimarySeasonWriter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using HNMO.Interfaces;

/// <summary>Keeps <see cref="PrimarySeasonFile"/> up to date while the launcher runs.</summary>
internal static class PrimarySeasonWriter
{
    /// <summary>Writes the file whenever the primary season or its port changes, and takes it away at the end.</summary>
    /// <param name="saveFolder">The save folder.</param>
    /// <param name="season">Gets the primary season.</param>
    /// <param name="adminPort">Gets its admin port.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">Ends with the launcher.</param>
    /// <returns>The task.</returns>
    public static async Task RunAsync(string saveFolder, Func<string> season, Func<int> adminPort, ILogger logger, CancellationToken cancellationToken)
    {
        var failed = false;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var now = (season(), adminPort());
                if (PrimarySeasonFile.Read(saveFolder) != now)
                {
                    PrimarySeasonFile.Write(saveFolder, now.Item1, now.Item2);
                }

                failed = false;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!failed)
                {
                    logger.LogWarning(ex, "Couldn't write which season runs (save/{File}); tried again.", PrimarySeasonFile.FileName);
                }

                failed = true;
            }

            await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        PrimarySeasonFile.Delete(saveFolder);
    }
}
