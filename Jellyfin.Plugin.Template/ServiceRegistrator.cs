using System;
using System.Net.Http;
using Jellyfin.Plugin.VoeDl.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.VoeDl;

/// <summary>
/// Registers VOE downloader dependencies.
/// </summary>
public sealed class ServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddHttpClient("VoeDownloader");
        serviceCollection.AddHttpClient<VoeSourceResolver>()
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false
            });
        serviceCollection.AddHttpClient("TmdbMetadata", client =>
        {
            client.BaseAddress = new Uri("https://api.themoviedb.org/3/");
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        serviceCollection.AddSingleton<TmdbMetadataService>();
        serviceCollection.AddSingleton<DownloadQueueService>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<DownloadQueueService>());
    }
}
