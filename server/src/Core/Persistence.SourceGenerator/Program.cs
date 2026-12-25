// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.SourceGenerator;

using System.IO;

/// <summary>Writes the classes which are stored. They are made from the data model and belong to the repository.</summary>
public static class Program
{
    /// <summary>Writes the files.</summary>
    /// <param name="args">The name of the assembly which gets the files, and their folder.</param>
    /// <returns>0 after success, 1 without enough arguments, 2 for an unknown assembly.</returns>
    public static int Main(params string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("Usage: <target assembly> <target folder>");
            return 1;
        }

        IUnboundSourceGenerator? generator = args[0] switch
        {
            "HNMO.Persistence" => new BasicModelGenerator(),
            "HNMO.Persistence.EntityFramework" => new EntityModelGenerator(),
            _ => null,
        };
        if (generator is null)
        {
            Console.WriteLine($"No generator found for target assembly '{args[0]}'.");
            return 2;
        }

        Directory.CreateDirectory(args[1]);
        foreach (var (name, source) in generator.GenerateSources())
        {
            File.WriteAllText(Path.Combine(args[1], $"{name}.Generated.cs"), source);
        }

        return 0;
    }
}
