using System.Net;
using System.Text.RegularExpressions;
using ITAM.Domain;
using ITAM.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ITAM.Tests;

public class AppFactory : WebApplicationFactory<Program>
{
    public const string Password = "Str0ng!Passw0rd#2026";
    private readonly string _db = "itam-it-" + Guid.NewGuid();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=unused;Database=unused");
        builder.UseSetting("Seed:DemoData", "true");
        builder.UseSetting("Seed:DemoUserPassword", Password);
        builder.UseSetting("Seed:SuperAdminEmail", "super@demo.example.test");
        builder.UseSetting("Seed:SuperAdminPassword", Password);
        builder.ConfigureServices(services =>
        {
            var remove = services.Where(d => d.ServiceType == typeof(DbContextOptions) ||
                                             (d.ServiceType.IsGenericType && d.ServiceType.GetGenericArguments().Contains(typeof(AppDbContext)))).ToList();
            foreach (var d in remove) services.Remove(d);
            services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(_db));
        });
    }

    public HttpClient NewClient() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    public T Query<T>(Func<AppDbContext, T> f)
    {
        using var scope = Services.CreateScope();
        return f(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}

public class IntegrationTests : IClassFixture<AppFactory>
{
    private readonly AppFactory _f;
    public IntegrationTests(AppFactory f) { _f = f; }

    private static string Token(string html)
    {
        var m = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(m.Success, "antiforgery token not found in page");
        return m.Groups[1].Value;
    }

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient c, string email, string password = AppFactory.Password)
    {
        var page = await (await c.GetAsync("/Account/Login")).Content.ReadAsStringAsync();
        return await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        { ["Email"] = email, ["Password"] = password, ["__RequestVerificationToken"] = Token(page) }));
    }

    private async Task<HttpClient> SignedInAsync(string email)
    {
        var c = _f.NewClient();
        var r = await LoginAsync(c, email);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return c;
    }

    private int AssetIdOf(string name) => _f.Query(db => db.Assets.Single(a => a.Name == name).Id);
    private int TeamIdOf(string code) => _f.Query(db => db.Teams.Single(t => t.Code == code).Id);

    private static void AssertDenied(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.Forbidden || (r.StatusCode == HttpStatusCode.Redirect && r.Headers.Location!.ToString().Contains("AccessDenied")),
            $"expected access denied but got {(int)r.StatusCode} {r.Headers.Location}");
    }

    [Fact]
    public async Task Anonymous_requests_are_redirected_to_login()
    {
        var c = _f.NewClient();
        foreach (var url in new[] { "/", "/Assets", "/Search?q=x", "/Users", "/Audit", "/Settings" })
        {
            var r = await c.GetAsync(url);
            Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
            Assert.Contains("/Account/Login", r.Headers.Location!.ToString());
        }
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/Account/Login")).StatusCode);
    }

    [Fact]
    public async Task Wrong_password_is_rejected_and_audited()
    {
        var c = _f.NewClient();
        var r = await LoginAsync(c, "netops.viewer@demo.example.test", "WrongPassword!1");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("Invalid email or password", await r.Content.ReadAsStringAsync());
        Assert.True(_f.Query(db => db.AuditLogs.Any(l => l.Action == "LoginFailed" && l.UserName == "netops.viewer@demo.example.test")));
    }

    [Fact]
    public async Task Account_locks_out_after_repeated_failures()
    {
        var c = _f.NewClient();
        for (var i = 0; i < 5; i++) await LoginAsync(c, "secops.admin@demo.example.test", "Nope-Nope-1!" + i);
        var r = await LoginAsync(c, "secops.admin@demo.example.test"); // correct password, but locked
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("locked", await r.Content.ReadAsStringAsync());
        Assert.True(_f.Query(db => db.AuditLogs.Any(l => l.Action == "AccountLockedOut")));
    }

    [Fact]
    public async Task Team_only_user_global_search_is_limited_to_own_team()
    {
        var c = await SignedInAsync("netops.viewer@demo.example.test");
        var own = await (await c.GetAsync("/Search?q=RTR-NETOPS-01")).Content.ReadAsStringAsync();
        Assert.Contains("RTR-NETOPS-01", own);
        var other = await (await c.GetAsync("/Search?q=FW-SECOPS-01")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("FW-SECOPS-01", other);
    }

    [Fact]
    public async Task Cross_team_viewer_discovers_other_teams_assets_with_owning_team_and_masking()
    {
        var c = await SignedInAsync("crossteam.viewer@demo.example.test");
        var html = await (await c.GetAsync("/Search?q=FW-SECOPS-01")).Content.ReadAsStringAsync();
        Assert.Contains("FW-SECOPS-01", html);
        Assert.Contains("SECOPS", html);

        var id = AssetIdOf("FW-SECOPS-01");
        var details = await c.GetAsync($"/Assets/Details/{id}");
        Assert.Equal(HttpStatusCode.OK, details.StatusCode);
        var body = await details.Content.ReadAsStringAsync();
        Assert.Contains("Restricted", body);                 // Notes / documentation hidden by default
        Assert.DoesNotContain("Fictional demo asset.", body);
        Assert.DoesNotContain("Change history", body);        // history only for owning team and admins
        AssertDenied(await c.GetAsync($"/Assets/Edit/{id}"));       // read-only role: editing is not available
    }

    [Fact]
    public async Task Direct_url_to_another_teams_asset_is_not_found_for_team_only_users()
    {
        var c = await SignedInAsync("netops.viewer@demo.example.test");
        var id = AssetIdOf("FW-SECOPS-01");
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/Assets/Details/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/Assets/Edit/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/Assets/Details/999999")).StatusCode);
    }

    [Fact]
    public async Task Viewer_cannot_reach_editor_or_admin_endpoints()
    {
        var c = await SignedInAsync("netops.viewer@demo.example.test");
        foreach (var url in new[] { "/Assets/Create", "/Users", "/Audit", "/Settings", "/Settings/Categories", "/Facilities/EditRack", "/Teams/Create", "/ImportExport/Preview/" + Guid.NewGuid() })
            AssertDenied(await c.GetAsync(url));

        var page = await (await c.GetAsync("/Account/Profile")).Content.ReadAsStringAsync();
        var token = Token(page);
        var id = AssetIdOf("RTR-NETOPS-01");
        var del = await c.PostAsync($"/Assets/Delete/{id}", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
        AssertDenied(del);
        Assert.True(_f.Query(db => db.Assets.Any(a => a.Id == id)));
    }

    [Fact]
    public async Task Post_without_antiforgery_token_is_rejected()
    {
        var c = await SignedInAsync("netops.viewer@demo.example.test");
        var r = await c.PostAsync("/Account/Logout", new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Theme_preference_is_persisted_in_the_profile_and_applied_on_next_page()
    {
        var c = await SignedInAsync("netops.editor@demo.example.test");
        var home = await (await c.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("data-theme=\"light\"", home);

        var req = new HttpRequestMessage(HttpMethod.Post, "/Account/SetTheme") { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["theme"] = "dark" }) };
        req.Headers.Add("RequestVerificationToken", Token(home));
        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(req)).StatusCode);
        Assert.Equal("dark", _f.Query(db => db.Users.Single(u => u.Email == "netops.editor@demo.example.test").ThemePreference));

        var after = await (await c.GetAsync("/Assets")).Content.ReadAsStringAsync();
        Assert.Contains("data-theme=\"dark\"", after);
        var fresh = _f.NewClient();                                   // new browser session -> still dark after login
        await LoginAsync(fresh, "netops.editor@demo.example.test");
        Assert.Contains("data-theme=\"dark\"", await (await fresh.GetAsync("/")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Editor_can_create_in_own_team_but_not_in_another_team()
    {
        var c = await SignedInAsync("netops.editor@demo.example.test");
        var form = await (await c.GetAsync("/Assets/Create")).Content.ReadAsStringAsync();
        Assert.Contains("New asset", form);
        var token = Token(form);
        var cat = _f.Query(db => db.AssetCategories.First(x => x.Name == "Switch").Id);

        Dictionary<string, string> Body(int team, string name) => new()
        { ["Input.Name"] = name, ["Input.CategoryId"] = cat.ToString(), ["Input.TeamId"] = team.ToString(), ["Input.Status"] = "Active", ["Input.Criticality"] = "Medium", ["Input.Environment"] = "Production", ["__RequestVerificationToken"] = token };

        var ok = await c.PostAsync("/Assets/Create", new FormUrlEncodedContent(Body(TeamIdOf("NETOPS"), "IT-Created-Switch")));
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Contains("/Assets/Details/", ok.Headers.Location!.ToString());
        Assert.True(_f.Query(db => db.Assets.Any(a => a.Name == "IT-Created-Switch" && a.Team.Code == "NETOPS")));

        var bad = await c.PostAsync("/Assets/Create", new FormUrlEncodedContent(Body(TeamIdOf("SECOPS"), "IT-Forbidden-Switch")));
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);                       // form re-rendered with an error
        Assert.False(_f.Query(db => db.Assets.Any(a => a.Name == "IT-Forbidden-Switch")));
    }

    [Fact]
    public async Task Exports_are_permission_checked()
    {
        var viewer = await SignedInAsync("netops.viewer@demo.example.test");
        var org = await viewer.GetAsync("/ImportExport/Export?format=csv");
        Assert.Equal(HttpStatusCode.Redirect, org.StatusCode);                 // denied -> back to the page with an error
        var team = await viewer.GetAsync($"/ImportExport/Export?format=csv&teamId={TeamIdOf("NETOPS")}");
        Assert.Equal("text/csv", team.Content.Headers.ContentType!.MediaType);
        var other = await viewer.GetAsync($"/ImportExport/Export?format=csv&teamId={TeamIdOf("SECOPS")}");
        Assert.Equal(HttpStatusCode.Redirect, other.StatusCode);

        var admin = await SignedInAsync("org.admin@demo.example.test");
        var all = await admin.GetAsync("/ImportExport/Export?format=csv");
        Assert.Equal("text/csv", all.Content.Headers.ContentType!.MediaType);
        Assert.Contains("FW-SECOPS-01", await all.Content.ReadAsStringAsync());
    }

    public static IEnumerable<object[]> AdminPages() => new[]
    {
        "/", "/Assets", "/Search", "/Search?q=switch&Status=Active", "/Teams", "/Facilities/Locations", "/Facilities/DataCenters", "/Facilities/Racks",
        "/Facilities/EditLocation", "/Facilities/EditDataCenter", "/Facilities/EditRack", "/ImportExport", "/Reports",
        "/Reports/Run?type=inventory", "/Reports/Run?type=team-inventory", "/Reports/Run?type=warranty&days=120", "/Reports/Run?type=maintenance",
        "/Reports/Run?type=missing-info", "/Reports/Run?type=critical", "/Reports/Run?type=lifecycle", "/Notifications", "/Users", "/Users/Create",
        "/Audit", "/Settings", "/Settings/Categories", "/Settings/CustomFields", "/Settings/Vendors", "/Settings/FieldVisibility",
        "/Account/Profile", "/Account/ChangePassword", "/Assets/Create", "/ImportExport/Template?format=csv", "/ImportExport/Template?format=xlsx"
    }.Select(u => new object[] { u });

    [Theory]
    [MemberData(nameof(AdminPages))]
    public async Task Every_main_page_renders_for_an_organization_admin(string url)
    {
        var c = await SignedInAsync("org.admin@demo.example.test");
        var r = await c.GetAsync(url);
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{url} returned {(int)r.StatusCode}: {(await r.Content.ReadAsStringAsync())[..Math.Min(300, (await r.Content.ReadAsStringAsync()).Length)]}");
    }

    [Fact]
    public async Task Detail_pages_render_for_admin()
    {
        var c = await SignedInAsync("org.admin@demo.example.test");
        var assetId = AssetIdOf("FW-SECOPS-01");
        foreach (var url in new[] { $"/Assets/Details/{assetId}", $"/Assets/Edit/{assetId}", $"/Assets/Transfer/{assetId}",
                     $"/Teams/Details/{TeamIdOf("NETOPS")}", $"/Teams/Edit/{TeamIdOf("NETOPS")}", $"/Facilities/RackDetails/{_f.Query(db => db.Racks.First().Id)}",
                     $"/Assets/Types?categoryId=1", "/Assets/Racks" })
        {
            var r = await c.GetAsync(url);
            Assert.True(r.StatusCode == HttpStatusCode.OK, $"{url} returned {(int)r.StatusCode}");
        }
        var details = await (await c.GetAsync($"/Assets/Details/{assetId}")).Content.ReadAsStringAsync();
        Assert.Contains("Change history", details);
        Assert.Contains("Related assets", details);
    }

    [Fact]
    public async Task Layout_contains_theme_toggle_and_global_search()
    {
        var c = await SignedInAsync("org.admin@demo.example.test");
        var html = await (await c.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("data-theme-toggle", html);
        Assert.Contains("gsearch-input", html);
        Assert.Contains("data-sidebar-toggle", html);
    }
}
