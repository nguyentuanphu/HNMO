// <copyright file="CompiledModelGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.DesignTime;

using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Scaffolding;
using Microsoft.Extensions.DependencyInjection;
using Npgsql.EntityFrameworkCore.PostgreSQL.Design.Internal;

/// <summary>Writes the models as code, so that a server doesn't have to build them when it starts (section 2.7 of the persistence-ef spec).</summary>
public static partial class CompiledModelGenerator
{
    /// <summary>The name of the folder.</summary>
    public const string FolderName = "CompiledModels";

    /// <summary>Creates the contexts whose models are written. The ones for one type are those which a running game uses.</summary>
    /// <returns>The contexts.</returns>
    public static IReadOnlyList<EntityDataContext> CreateContexts()
    {
        var options = new DbContextOptionsBuilder().UseNpgsql().Options;
        return
        [
            new EntityDataContext(options),
            new AccountContext(options),
            new TradeContext(options),
            new CastleSiegeDataTypedContext(options),
            new CastleSiegeGuildRegistrationTypedContext(options),
            new CastleSiegePendingRewardTypedContext(options),
            new CrywolfDataTypedContext(options),
            new GensAbuseTypedContext(options),
            new GensMemberTypedContext(options),
            new MiniGameRankingEntryTypedContext(options),
            new PlugInConfigurationTypedContext(options),
            new SystemConfigurationTypedContext(options),
        ];
    }

    /// <summary>Writes the files of a model.</summary>
    /// <param name="context">The context.</param>
    /// <param name="folder">The folder for all models. Each of them gets its own one.</param>
    /// <returns>The paths of the files.</returns>
    public static IReadOnlyList<string> Write(DbContext context, string folder)
    {
        var type = context.GetType();
        var services = new ServiceCollection();
        services.AddEntityFrameworkDesignTimeServices();
        services.AddDbContextDesignTimeServices(context);
#pragma warning disable EF1001 // The provider has no public way to add its services.
        new NpgsqlDesignTimeServices().ConfigureDesignTimeServices(services);
#pragma warning restore EF1001
        new DesignTimeServices().ConfigureDesignTimeServices(services);
        using var provider = services.BuildServiceProvider();
        var files = provider.GetRequiredService<ICompiledModelScaffolder>().ScaffoldModel(
            context.GetService<IDesignTimeModel>().Model,
            Path.Combine(folder, type.Name),
            new()
            {
                ContextType = type,
                ModelNamespace = $"HNMO.Persistence.EntityFramework.{FolderName}.{type.Name}Files",
                Language = "C#",
                UseNullableReferenceTypes = true,
            });
        foreach (var file in files)
        {
            // The identifier of a model is a random one. With the same one for the same context a file changes only together with the model.
            var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(type.Name))[..16]);
            File.WriteAllText(file, ModelIdPattern().Replace(File.ReadAllText(file), $"modelId: new Guid(\"{id}\")").ReplaceLineEndings("\n"));
        }

        return files;
    }

    [GeneratedRegex("""modelId: new Guid\("[^"]+"\)""")]
    private static partial Regex ModelIdPattern();
}
