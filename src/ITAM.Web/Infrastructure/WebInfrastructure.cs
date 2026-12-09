using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ITAM.Domain;
using ITAM.Infrastructure;
using ITAM.Infrastructure.Data;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ITAM.Web.Infrastructure;

public sealed class CurrentUserContext : ICurrentUserContext
{
    private readonly IHttpContextAccessor _http;
    public CurrentUserContext(IHttpContextAccessor http) { _http = http; }
    private ClaimsPrincipal? P => _http.HttpContext?.User;
    public string? UserId => P?.FindFirstValue(ClaimTypes.NameIdentifier);
    public string? UserName => P?.Identity?.Name;
    public string? IpAddress => _http.HttpContext?.Connection.RemoteIpAddress?.ToString();
    public bool IsAuthenticated => P?.Identity?.IsAuthenticated == true;
    public IReadOnlyCollection<string> Roles => P == null ? Array.Empty<string>() : P.FindAll(ClaimTypes.Role).Select(c => c.Value).ToArray();
}

public sealed class AppClaimsPrincipalFactory : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole>
{
    public AppClaimsPrincipalFactory(UserManager<ApplicationUser> um, RoleManager<IdentityRole> rm, IOptions<IdentityOptions> options)
        : base(um, rm, options) { }

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var id = await base.GenerateClaimsAsync(user);
        id.AddClaim(new Claim("theme", user.ThemePreference ?? "light"));
        id.AddClaim(new Claim("fullname", string.IsNullOrWhiteSpace(user.FullName) ? (user.UserName ?? "") : user.FullName));
        return id;
    }
}

/// <summary>Dropdown/lookup data shared by several controllers.</summary>
public sealed class Lookups
{
    private readonly AppDbContext _db;
    public Lookups(AppDbContext db) { _db = db; }

    public async Task<List<SelectListItem>> CategoriesAsync() =>
        await _db.AssetCategories.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new SelectListItem(c.Name, c.Id.ToString())).ToListAsync();

    public async Task<List<SelectListItem>> TypesAsync(int categoryId) =>
        await _db.AssetTypes.AsNoTracking().Where(t => t.CategoryId == categoryId).OrderBy(t => t.Name)
            .Select(t => new SelectListItem(t.Name, t.Id.ToString())).ToListAsync();

    public async Task<List<SelectListItem>> VendorsAsync() =>
        await _db.Vendors.AsNoTracking().OrderBy(v => v.Name).Select(v => new SelectListItem(v.Name, v.Id.ToString())).ToListAsync();

    public async Task<List<SelectListItem>> LocationsAsync() =>
        (await _db.Locations.AsNoTracking().OrderBy(l => l.Name).ThenBy(l => l.Building).ToListAsync())
            .Select(l => new SelectListItem(string.IsNullOrEmpty(l.Building) || l.Building == l.Name ? l.Name : $"{l.Name} / {l.Building}", l.Id.ToString())).ToList();

    public async Task<List<SelectListItem>> DataCentersAsync() =>
        await _db.DataCenters.AsNoTracking().OrderBy(d => d.Name).Select(d => new SelectListItem(d.Name, d.Id.ToString())).ToListAsync();

    public async Task<List<SelectListItem>> RacksAsync(int? dataCenterId = null) =>
        await _db.Racks.AsNoTracking().Where(r => dataCenterId == null || r.DataCenterId == dataCenterId)
            .OrderBy(r => r.DataCenter.Name).ThenBy(r => r.Name)
            .Select(r => new SelectListItem(r.DataCenter.Name + " / " + r.Name + " (" + r.TotalUnits + "U)", r.Id.ToString())).ToListAsync();

    public async Task<List<SelectListItem>> TeamsAsync(AccessScope scope, bool onlyEditable, bool includeInactive = false)
    {
        var q = _db.Teams.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(t => t.IsActive);
        var teams = await q.OrderBy(t => t.Name).ToListAsync();
        if (onlyEditable) teams = teams.Where(t => scope.CanEdit(t.Id)).ToList();
        return teams.Select(t => new SelectListItem($"{t.Name} ({t.Code})", t.Id.ToString())).ToList();
    }
}

public static class UiHelpers
{
    private static readonly Dictionary<string, string> Icons = new()
    {
        ["search"] = "<circle cx='11' cy='11' r='8'/><path d='m21 21-4.3-4.3'/>",
        ["dashboard"] = "<rect x='3' y='3' width='7' height='9' rx='1'/><rect x='14' y='3' width='7' height='5' rx='1'/><rect x='14' y='12' width='7' height='9' rx='1'/><rect x='3' y='16' width='7' height='5' rx='1'/>",
        ["box"] = "<path d='M21 8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73l7 4a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16Z'/><path d='m3.3 7 8.7 5 8.7-5'/><path d='M12 22V12'/>",
        ["users"] = "<path d='M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2'/><circle cx='9' cy='7' r='4'/><path d='M22 21v-2a4 4 0 0 0-3-3.87'/><path d='M16 3.13a4 4 0 0 1 0 7.75'/>",
        ["user"] = "<path d='M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2'/><circle cx='12' cy='7' r='4'/>",
        ["server"] = "<rect x='2' y='2' width='20' height='8' rx='2'/><rect x='2' y='14' width='20' height='8' rx='2'/><path d='M6 6h.01M6 18h.01'/>",
        ["pin"] = "<path d='M20 10c0 6-8 12-8 12s-8-6-8-12a8 8 0 0 1 16 0Z'/><circle cx='12' cy='10' r='3'/>",
        ["database"] = "<ellipse cx='12' cy='5' rx='9' ry='3'/><path d='M3 5v14a9 3 0 0 0 18 0V5'/><path d='M3 12a9 3 0 0 0 18 0'/>",
        ["transfer"] = "<path d='m8 3-4 4 4 4'/><path d='M4 7h16'/><path d='m16 21 4-4-4-4'/><path d='M20 17H4'/>",
        ["upload"] = "<path d='M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4'/><path d='m17 8-5-5-5 5'/><path d='M12 3v12'/>",
        ["download"] = "<path d='M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4'/><path d='m7 10 5 5 5-5'/><path d='M12 15V3'/>",
        ["file"] = "<path d='M14.5 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7.5L14.5 2z'/><path d='M14 2v6h6'/><path d='M8 13h8M8 17h8'/>",
        ["bell"] = "<path d='M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9'/><path d='M10.3 21a1.94 1.94 0 0 0 3.4 0'/>",
        ["shield"] = "<path d='M20 13c0 5-3.5 7.5-7.66 8.95a1 1 0 0 1-.67-.01C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.24-2.72a1.17 1.17 0 0 1 1.52 0C14.51 3.81 17 5 19 5a1 1 0 0 1 1 1z'/>",
        ["settings"] = "<path d='M21 4h-7M10 4H3M21 12h-9M8 12H3M21 20h-5M12 20H3M14 2v4M8 10v4M16 18v4'/>",
        ["sun"] = "<circle cx='12' cy='12' r='4'/><path d='M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41M2 12h2M20 12h2M6.34 17.66l-1.41 1.41M19.07 4.93l-1.41 1.41'/>",
        ["moon"] = "<path d='M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9Z'/>",
        ["menu"] = "<path d='M4 6h16M4 12h16M4 18h16'/>",
        ["plus"] = "<path d='M12 5v14M5 12h14'/>",
        ["edit"] = "<path d='M17 3a2.85 2.83 0 1 1 4 4L7.5 20.5 2 22l1.5-5.5Z'/>",
        ["trash"] = "<path d='M3 6h18M19 6v14a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6M8 6V4a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2'/>",
        ["x"] = "<path d='M18 6 6 18M6 6l12 12'/>",
        ["check"] = "<path d='M20 6 9 17l-5-5'/>",
        ["logout"] = "<path d='M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4'/><path d='m16 17 5-5-5-5'/><path d='M21 12H9'/>",
        ["link"] = "<path d='M10 13a5 5 0 0 0 7.54.54l3-3a5 5 0 0 0-7.07-7.07l-1.72 1.71'/><path d='M14 11a5 5 0 0 0-7.54-.54l-3 3a5 5 0 0 0 7.07 7.07l1.71-1.71'/>",
        ["alert"] = "<path d='m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3'/><path d='M12 9v4M12 17h.01'/>",
        ["clock"] = "<circle cx='12' cy='12' r='10'/><path d='M12 6v6l4 2'/>",
        ["lock"] = "<rect x='3' y='11' width='18' height='11' rx='2'/><path d='M7 11V7a5 5 0 0 1 10 0v4'/>",
        ["chevron"] = "<path d='m6 9 6 6 6-6'/>",
        ["panel"] = "<rect x='3' y='3' width='18' height='18' rx='2'/><path d='M9 3v18'/>",
        ["filter"] = "<path d='M22 3H2l8 9.46V19l4 2v-8.54Z'/>",
    };

    public static IHtmlContent Icon(this IHtmlHelper html, string name, int size = 18)
    {
        if (!Icons.TryGetValue(name, out var body)) body = "";
        return new HtmlString($"<svg class=\"ico\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.75\" stroke-linecap=\"round\" stroke-linejoin=\"round\" aria-hidden=\"true\">{body}</svg>");
    }

    public static string Label<T>(T value) where T : struct, Enum => EnumText.Label(value);

    public static string StatusClass(AssetStatus s) => s switch
    {
        AssetStatus.Active => "st-ok", AssetStatus.InStock => "st-muted", AssetStatus.InMaintenance => "st-warn",
        AssetStatus.Faulty => "st-bad", _ => "st-muted"
    };

    public static string CriticalityClass(Criticality c) => c switch
    {
        Criticality.Critical => "st-accent", Criticality.High => "st-warn", Criticality.Medium => "st-info", _ => "st-muted"
    };

    /// <summary>Builds a URL for the current path with the current query string, applying overrides (null removes a key).</summary>
    public static string WithQuery(this HttpRequest req, params (string Key, string? Value)[] overrides)
    {
        var dict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in req.Query) dict[kv.Key] = kv.Value.ToString();
        foreach (var (k, v) in overrides) { if (v == null) dict.Remove(k); else dict[k] = v; }
        var url = req.Path.Value ?? "/";
        foreach (var kv in dict.Where(kv => !string.IsNullOrEmpty(kv.Value))) url = QueryHelpers.AddQueryString(url, kv.Key, kv.Value!);
        return url;
    }

    public static string Date(DateOnly? d) => d?.ToString("yyyy-MM-dd") ?? "—";
    public static string Stamp(DateTime? d) => d == null ? "—" : DateTime.SpecifyKind(d.Value, DateTimeKind.Utc).ToString("yyyy-MM-dd HH:mm") + " UTC";

    public static string Initials(string? name)
    {
        var parts = (name ?? "?").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? "?" : string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
    }
}

public record PagerModel(int Page, int TotalPages, int Total, int PageSize);

public static class TempDataExtensions
{
    public static void Success(this ITempDataDictionary t, string message) => t["Success"] = message;
    public static void Error(this ITempDataDictionary t, string message) => t["Error"] = message;
}

public abstract class AppController : Microsoft.AspNetCore.Mvc.Controller
{
    protected void AddErrors(ServiceResult r, string prefix = "")
    {
        if (r.Errors.Count == 0 && r.Error != null) ModelState.AddModelError("", r.Error);
        foreach (var e in r.Errors) ModelState.AddModelError(e.Field.Length == 0 ? "" : prefix + e.Field, e.Message);
    }

    protected void AddErrors(IEnumerable<ValidationError> errors)
    {
        foreach (var e in errors) ModelState.AddModelError(e.Field.Length == 0 ? "" : e.Field, e.Message);
    }
}
