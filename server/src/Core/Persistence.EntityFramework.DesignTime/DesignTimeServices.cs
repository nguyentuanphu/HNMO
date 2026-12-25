// <copyright file="DesignTimeServices.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.DesignTime;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Npgsql.EntityFrameworkCore.PostgreSQL.Design.Internal;

/// <summary>Changes how code is made from a model.</summary>
public class DesignTimeServices : IDesignTimeServices
{
    /// <summary>Creates the services which write code for a context.</summary>
    /// <param name="context">The context.</param>
    /// <returns>The services.</returns>
    public static ServiceProvider CreateProvider(DbContext context)
    {
        var services = new ServiceCollection();
        services.AddEntityFrameworkDesignTimeServices();
        services.AddDbContextDesignTimeServices(context);
#pragma warning disable EF1001 // The provider has no public way to add its services.
        new NpgsqlDesignTimeServices().ConfigureDesignTimeServices(services);
#pragma warning restore EF1001
        new DesignTimeServices().ConfigureDesignTimeServices(services);
        return services.BuildServiceProvider();
    }

    /// <inheritdoc />
    public void ConfigureDesignTimeServices(IServiceCollection serviceCollection) => serviceCollection.AddSingleton<ICSharpHelper, FullyQualifyingCSharpHelper>();
}
