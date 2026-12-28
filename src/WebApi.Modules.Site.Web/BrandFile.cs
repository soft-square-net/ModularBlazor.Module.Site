using soft.square.net.WebApi.Modules.Site.UseCases.Brand;

namespace soft.square.net.WebApi.Modules.Site.Web;

/// <summary>
/// GET and HEAD <c>/web/_brand/{file}</c>, which the site serves at <c>/_brand/{file}</c>: a file of the tenant's brand
/// (<see cref="ISiteBrand"/>). An address with a version (<c>?v=</c>) is kept for a year, another one for an hour.
/// </summary>
public static class BrandFile
{
    public static void Map(IEndpointRouteBuilder app) =>
        app.MapMethods($"/web/{SiteBrand.Folder}/{{file}}", [HttpMethods.Get, HttpMethods.Head], Handle).AllowAnonymous().ExcludeFromDescription();

    public static IResult Handle(string file, HttpContext http, ISiteBrand brand)
    {
        var headers = http.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        if (brand.FileAt(file) is not { } path)
        {
            headers.CacheControl = "no-cache";
            return Results.NotFound();
        }
        headers.CacheControl = http.Request.Query.ContainsKey("v") ? "public, max-age=31536000, immutable" : "public, max-age=3600";
        // An SVG opened by itself is a document of the site's host: it may run nothing.
        headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
        return Results.File(path, Path.GetExtension(path) switch
        {
            ".css" => "text/css; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".ico" => "image/x-icon",
            _ => "font/woff2"
        }, lastModified: File.GetLastWriteTimeUtc(path));
    }
}
