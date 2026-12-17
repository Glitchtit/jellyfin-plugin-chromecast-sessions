using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.ChromecastSessions;

public class Plugin(IApplicationPaths paths, IXmlSerializer xml) : BasePlugin<BasePluginConfiguration>(paths, xml)
{
    public override string Name => "Chromecast Sessions";

    public override Guid Id => Guid.Parse("da75b5a4-a6ff-4abe-a312-ca987c02b3bf");

    public override string Description => "Shows Chromecast streams in the dashboard, also when the app that started them is closed.";
}

public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton(new CastTracker(TimeProvider.System));
        serviceCollection.Configure<MvcOptions>(o => o.Filters.Add<CastFilter>());
        serviceCollection.AddHostedService<CastSessions>();
    }
}
