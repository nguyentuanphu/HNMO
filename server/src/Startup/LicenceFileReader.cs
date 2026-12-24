// <copyright file="LicenceFileReader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using System.Threading;

/// <summary>Reads the licence file at the start. A file another program holds for a moment neither stops the server nor counts as none.</summary>
internal static class LicenceFileReader
{
    private const int Attempts = 5;

    /// <summary>Reads the file, trying a few times.</summary>
    /// <param name="path">The file.</param>
    /// <param name="isUnreadable">Whether it is there but couldn't be read.</param>
    /// <param name="wait">The wait between tries.</param>
    /// <returns>The content, or <c>null</c>.</returns>
    public static byte[]? Read(string path, out bool isUnreadable, TimeSpan? wait = null)
    {
        isUnreadable = false;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= Attempts)
                {
                    isUnreadable = true;
                    return null;
                }

                Thread.Sleep(wait ?? TimeSpan.FromMilliseconds(200));
            }
        }
    }
}
