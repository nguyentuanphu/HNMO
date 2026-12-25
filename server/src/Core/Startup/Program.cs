// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

/// <summary>The program which runs a realm.</summary>
public static class Program
{
    /// <summary>Runs the realm.</summary>
    /// <param name="args">The arguments.</param>
    /// <returns>The exit code: 0 after a normal end, 1 if the realm couldn't start.</returns>
    public static Task<int> Main(string[] args) => new RealmHost { Input = Console.IsInputRedirected ? null : Console.In }.RunAsync(args);
}
