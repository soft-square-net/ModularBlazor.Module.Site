using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Site.Infrastructure;
using soft.square.net.WebApi.Modules.Site.UseCases.Caching;
using soft.square.net.WebApi.Modules.Site.UseCases.Events;
using soft.square.net.WebApi.Modules.Site.UseCases.Formats;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.Web.Configurations;

public static class ServiceConfigs
{
    /// <summary>Everything the module registers, in the module's own container (never the host's).</summary>
    public static IServiceCollection AddServiceConfigs(this IServiceCollection services, IConfiguration settings)
    {
        services.Configure<SiteOptions>(settings.GetSection("Site"));
        services.AddInfrastructureServices();

        services.AddSingleton<SiteCache>();
        services.AddSingleton<RichTextSanitizer>();
        services.AddSingleton<DefaultTemplate>();
        services.AddScoped<ISiteFormats, SiteFormatsReader>();
        services.AddScoped<SitePages>();

        // The same patterns are the manifest's Subscriptions.
        foreach (var pattern in SiteSubscriptions.Publication)
            services.AddIntegrationHandler<PublicationChangedHandler>(pattern);
        services.AddIntegrationHandler<FormatSettingsHandler>(SiteSubscriptions.ReadersSite);
        return services;
    }
}
