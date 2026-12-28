using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;
using soft.square.net.WebApi.Modules.Site.UseCases.Tournaments;
using soft.square.net.WebApi.Modules.Site.UseCases.Widgets;
using soft.square.net.WebApi.Modules.Site.UseCases.Audience;
using soft.square.net.WebApi.Modules.Site.UseCases.Caching;
using soft.square.net.WebApi.Modules.Site.UseCases.Events;
using soft.square.net.WebApi.Modules.Site.UseCases.Seo;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.UseCases.Templates;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure;

public static class InfrastructureServiceExtensions
{
    /// <summary>
    /// The module's data access and its source, in the module's own container: the tenant DbContext (the cache stamp and
    /// the publication records), the integration inbox, and <see cref="ISiteSource"/>: Content's and ContentDesigner's
    /// anonymous APIs behind the cache, and Module.Seo's site answers (<see cref="SiteSeoReader"/>). A Readers source replaces
    /// <see cref="ContentSiteSource"/> here.
    /// </summary>
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddTenantDbContext<SiteDbContext>();
        services.AddIntegrationEvents<SiteDbContext>(o => o.Source = "site");
        services.AddScoped<SiteState>();
        services.AddScoped<ISiteState>(sp => sp.GetRequiredService<SiteState>());
        services.AddScoped<ICacheStamps>(sp => sp.GetRequiredService<SiteState>());

        services.AddSingleton<SiteHttpClient>();
        services.AddScoped<ContentSiteSource>();
        services.AddScoped<ISitePreviewSource>(sp => sp.GetRequiredService<ContentSiteSource>());
        services.AddScoped<ISiteSource>(sp =>
            ActivatorUtilities.CreateInstance<CachingSiteSource>(sp, sp.GetRequiredService<ContentSiteSource>()));
        // Module.Seo's public answers, behind the cache (SiteSeoReader).
        services.AddScoped<ISiteSeo, SeoSiteSource>();
        // The app-link files, from the Readers service (Site:ReadersApiUrl).
        services.AddScoped<IAppLinkFiles, ReadersAppLinkFiles>();
        // The tenant's logo, icon, stylesheet and fonts (Site:BrandFolder).
        services.AddScoped<soft.square.net.WebApi.Modules.Site.UseCases.Brand.ISiteBrand, soft.square.net.WebApi.Modules.Site.Infrastructure.Files.BrandFolder>();
        services.AddSingleton<SeoMemory>();
        services.AddScoped<SiteSeoReader>();
        // The Ads Server's public answers (page configs, ads.txt), behind the cache and failing open (SiteAds).
        services.AddScoped<IAdsSource, AdsSiteSource>();
        services.AddSingleton<AdsMemory>();
        services.AddScoped<SiteAds>();
        // The Widgets module's public answers (the boxes of a page's areas), behind the cache and failing open (SiteWidgets).
        services.AddScoped<IWidgetsSource, WidgetsSiteSource>();
        // The Tournament module's public pages (Site:Tournaments:Enabled).
        services.AddScoped<ITournamentsSource, TournamentsSiteSource>();
        // Any module's public pages (Site:ModulePages:*).
        services.AddScoped<soft.square.net.WebApi.Modules.Site.UseCases.ModulePages.IModulePagesSource, ModulePagesSiteSource>();
        services.AddSingleton<WidgetsMemory>();
        services.AddScoped<SiteWidgets>();
        // SiteTemplates' public answers (how the home, section and tag pages are laid out), cached, failing open.
        services.AddScoped<ISiteTemplatesSource, SiteTemplatesSiteSource>();
        services.AddSingleton<TemplatesMemory>();
        services.AddScoped<SiteTemplates>();
        // The Audience service (newsletter sign-up): its wording and the calls the sign-up pages make. Not cached.
        services.AddScoped<IAudienceSource, AudienceSiteSource>();
        return services;
    }
}
