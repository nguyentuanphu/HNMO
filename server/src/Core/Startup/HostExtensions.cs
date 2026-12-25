// <copyright file="HostExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

/// <summary>What HNMO itself adds to the start of a realm. Without it, a realm runs with the usual values.</summary>
/// <remarks>Each method can stop the start with a <see cref="StartupCancelledException"/>.</remarks>
public class HostExtensions
{
    /// <summary>Checks the program itself, before anything else happens.</summary>
    public virtual void CheckProgram()
    {
    }

    /// <summary>Adds more targets for the log.</summary>
    /// <param name="configuration">The settings of the log.</param>
    public virtual void AddLogTargets(LoggerConfiguration configuration)
    {
    }

    /// <summary>Gets what decides which realms may run.</summary>
    /// <returns>It, or <c>null</c> if each realm runs which is started.</returns>
    public virtual RealmAdmission? GetAdmission() => null;

    /// <summary>Gets what the host set for the servers. This is also where a realm which may not run is refused.</summary>
    /// <param name="realm">The realm.</param>
    /// <returns>The settings.</returns>
    public virtual IServerHostSettings GetServerSettings(RealmProfile realm)
    {
        var admission = this.GetAdmission();
        if (admission?.IsAdmitted(realm.Kind) is false)
        {
            throw new StartupCancelledException(
                $"The realm {realm.Season} isn't admitted. It has to be switched on, and several realms need a link to the hub."
                + Environment.NewLine
                + $"Mùa {realm.Season} chưa được phép chạy. Cần bật mùa này, và muốn chạy nhiều mùa thì máy chủ phải được liên kết với hub.");
        }

        return new RealmServerSettings(realm.PortOffset, realm.IsSecondary || admission?.ShouldStartGameServers is not false);
    }

    /// <summary>Gets what the host set for the database.</summary>
    /// <returns>The settings; <c>null</c> if there are none.</returns>
    public virtual HostSettings? GetDatabaseSettings() => null;

    /// <summary>Gets the content for a new database.</summary>
    /// <param name="season">The key of the realm whose content is needed.</param>
    /// <param name="configuration">The settings of the program.</param>
    /// <returns>The content.</returns>
    public virtual IGameContent GetContent(string season, IConfiguration configuration)
        => new GameContentFolder(System.IO.Path.Combine(AppContext.BaseDirectory, configuration["GameData:Folder"] ?? "GameData")).GetContent(season);

    /// <summary>Connects HNMO's own stores with the database. It's called once after the provider was made, before anything looks at the database.</summary>
    /// <param name="services">The services of the realm. The provider of the database isn't ready yet.</param>
    /// <remarks>It must not create tables.</remarks>
    public virtual void ConnectRowStores(IServiceProvider services)
    {
    }

    /// <summary>Adds the plug-ins which aren't in the assemblies of the game. Usually these are all others which are loaded.</summary>
    /// <param name="plugInManager">The plug-ins.</param>
    public virtual void AddPlugIns(PlugInManager plugInManager) => plugInManager.DiscoverAndRegisterPlugIns();

    /// <summary>Adds more services. Hosted ones start after the servers, and end before them.</summary>
    /// <param name="services">The services.</param>
    public virtual void AddServices(IServiceCollection services)
    {
    }

    /// <summary>Is called when the database is ready, before the servers are made.</summary>
    /// <param name="services">The services.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public virtual Task OnDatabaseReadyAsync(IServiceProvider services, CancellationToken cancellationToken) => Task.CompletedTask;
}
