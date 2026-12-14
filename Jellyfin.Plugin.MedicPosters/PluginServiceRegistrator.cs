using Jellyfin.Plugin.MedicPosters.Posters;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.MedicPosters;

/// <summary>Registers Animated Film Posters' services. The scheduled task and API controller are discovered by Jellyfin automatically.</summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<PosterStore>();
        serviceCollection.AddSingleton<PosterMaker>();
        serviceCollection.AddSingleton<PosterService>();
        serviceCollection.AddSingleton<ThemeSongService>();

        // Puts the animated poster back when a metadata refresh swaps the film's own one in again.
        serviceCollection.AddHostedService<PosterKeeper>();

        // Makes posters (and theme songs, when they're on) for new films and series a few minutes after they're added.
        serviceCollection.AddHostedService<NewTitleWatcher>();
    }
}
