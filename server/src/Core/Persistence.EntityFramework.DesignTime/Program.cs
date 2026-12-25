// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.DesignTime;

using System.IO;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;

/// <summary>Writes the code which is made from the model of the database. It belongs to the repository.</summary>
public static class Program
{
    /// <summary>Writes the files.</summary>
    /// <param name="args">The folder of the project <c>Persistence.EntityFramework</c>. With the name of a migration after it, only this one is written: for the game, or with <c>admin</c> for the administration.</param>
    /// <returns>0 after success, 1 without the folder.</returns>
    public static int Main(params string[] args)
    {
        if (args.Length is 0 or > 3 || (args.Length == 3 && args[2] != AdminPanelContext.SchemaName))
        {
            Console.WriteLine("Usage: <folder of the project> [<name of a new migration> [admin]]");
            return 1;
        }

        if (args.Length > 1)
        {
            using DbContext context = args.Length == 2 ? CompiledModelGenerator.CreateContexts()[0] : new AdminPanelContext(new DbContextOptionsBuilder().UseNpgsql().Options);
            MigrationGenerator.Write(context, args[1], args[0]);
            return 0;
        }

        var folder = Directory.CreateDirectory(Path.Combine(args[0], "Loading"));
        File.WriteAllText(Path.Combine(folder.FullName, GameConfigurationLoaderGenerator.FileName), GameConfigurationLoaderGenerator.Generate(EntityDataContext.CompleteModel));
        var models = Path.Combine(args[0], CompiledModelGenerator.FolderName);
        foreach (var context in CompiledModelGenerator.CreateContexts())
        {
            CompiledModelGenerator.Write(context, models);
            context.Dispose();
        }

        return 0;
    }
}
