using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Brand;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Files;

/// <summary>
/// The tenant's brand files, from <c>{Site:BrandFolder}/{tenant id}</c> on the host's disk. A change shows on the next page:
/// each address carries the file's version. A folder that cannot be read is no brand, never a failed page.
/// </summary>
public sealed partial class BrandFolder(ITenantContext tenant, IOptionsMonitor<SiteOptions> options) : ISiteBrand
{
    private static readonly string[] Pictures = [".svg", ".png", ".webp"];

    public SiteBrand? Current()
    {
        if (Folder() is not { } folder) return null;
        var logo = Address(folder, "logo", Pictures);
        var dark = Address(folder, "logo-dark", Pictures);
        var icon = Address(folder, "favicon", [".svg", ".png", ".ico"]);
        var stylesheet = Address(folder, "brand", [".css"]);
        return logo is null && icon is null && stylesheet is null ? null : new SiteBrand(logo, dark, icon, stylesheet);
    }

    public string? FileAt(string name)
    {
        // One plain file name of a known kind: no folder, no "..", nothing hidden.
        if (!FileName().IsMatch(name) || Folder() is not { } folder) return null;
        var path = Path.Combine(folder, name);
        return File.Exists(path) ? path : null;
    }

    private string? Folder()
    {
        if (options.CurrentValue.BrandFolder is not { } root || string.IsNullOrWhiteSpace(root)
            || tenant.Tenant?.Id is not { } id || !TenantFolder().IsMatch(id)) return null;
        var folder = Path.Combine(root.Trim(), id);
        return Path.IsPathFullyQualified(folder) && Directory.Exists(folder) ? folder : null;
    }

    private static string? Address(string folder, string name, string[] extensions)
    {
        foreach (var extension in extensions)
        {
            var file = new FileInfo(Path.Combine(folder, name + extension));
            if (file.Exists)
                return $"/{SiteBrand.Folder}/{file.Name}?v={(file.LastWriteTimeUtc.Ticks ^ file.Length).ToString("x", CultureInfo.InvariantCulture)}";
        }
        return null;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9_-]*(?:\.[A-Za-z0-9_-]+)*\.(?:css|svg|png|webp|ico|woff2)\z")]
    private static partial Regex FileName();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9_-]*\z")]
    private static partial Regex TenantFolder();
}
