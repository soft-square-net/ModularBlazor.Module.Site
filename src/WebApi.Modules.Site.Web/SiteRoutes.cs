using Carter;

namespace soft.square.net.WebApi.Modules.Site.Web;

/// <summary>
/// The module's one route, <c>/api/site/web/{**path}</c>: the whole public site. The gateway puts <c>/api/site/web</c>
/// before every path of a site host name (see the README), so what follows it is the reader's address.
/// </summary>
public sealed class SiteRoutes : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app)
    {
        PreviewPage.Map(app); // before the catch-all: the more specific route wins
        BrandFile.Map(app); // likewise
        PublicPage.Map(app);
        ModulePagePost.Map(app);
        AudienceProxy.Map(app);
        AdsProxy.Map(app); // before the catch-all's reach: the more specific routes win
    }
}
