using System.Text;
using ITAM.Domain;
using ITAM.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ITAM.Tests;

public class ImportExportTests
{
    private const string Header = "Name,AssetTag,Hostname,Category,Vendor,SerialNumber,IPv4Address,MacAddress,TeamCode,Status,Criticality,Environment,PurchaseDate,WarrantyExpiration";

    private static MemoryStream Csv(params string[] lines) => new(Encoding.UTF8.GetBytes(string.Join("\n", lines)));

    private static async Task<TestEnv> NewEnvAsync()
    {
        var env = new TestEnv();
        await env.SeedAsync();
        return env;
    }

    private static async Task<Guid> StageAsync(TestEnv env, string name, params string[] lines)
    {
        var s = Csv(lines);
        var r = await env.Import().StageAsync(s, name, s.Length, null);
        Assert.True(r.Succeeded, r.Error);
        return r.Value;
    }

    [Fact]
    public async Task Preview_flags_errors_and_duplicates_and_commit_imports_only_valid_rows()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        await env.Assets().CreateAsync(new AssetInput { Name = "Existing", CategoryId = env.CategoryId, TeamId = env.TeamA, AssetTag = "TAG-EXIST" });

        var id = await StageAsync(env, "assets.csv", Header,
            "Good One,TAG-1,good-1,Switch,Cisco,SER-1,10.0.0.5,aa:bb:cc:dd:ee:01,AAA,Active,High,Production,2024-01-01,2027-01-01",
            "Bad Category,TAG-2,bad-1,Toaster,Cisco,SER-2,10.0.0.6,,AAA,,,,,",
            "Dup Tag,TAG-EXIST,dup-1,Switch,Cisco,SER-3,10.0.0.7,,AAA,,,,,",
            "Bad IP,TAG-4,ip-1,Switch,Cisco,SER-4,999.0.0.1,,AAA,,,,,",
            "Dup In File,TAG-1,dup-2,Switch,Cisco,SER-5,10.0.0.8,,AAA,,,,,",
            "Unknown Team,TAG-6,t-1,Switch,Cisco,SER-6,10.0.0.9,,ZZZ,,,,,");

        var preview = (await env.Import().PreviewAsync(id))!;
        Assert.Equal(6, preview.Rows.Count);
        Assert.Equal("Valid", preview.Rows[0].Status);
        Assert.Equal("Error", preview.Rows[1].Status);
        Assert.Equal("Duplicate", preview.Rows[2].Status);
        Assert.Equal("Error", preview.Rows[3].Status);
        Assert.Equal("Duplicate", preview.Rows[4].Status);
        Assert.Equal("Error", preview.Rows[5].Status);
        Assert.Equal(1, await env.Db.Assets.CountAsync());                 // preview wrote nothing
        Assert.NotEmpty(env.Import().ErrorReportCsv(preview));

        var result = (await env.Import().CommitAsync(id))!;
        Assert.Equal(1, result.Staged.ImportedCount);
        Assert.Equal(2, await env.Db.Assets.CountAsync());
        var imported = await env.Db.Assets.SingleAsync(a => a.AssetTag == "TAG-1");
        Assert.Equal("AA:BB:CC:DD:EE:01", imported.MacAddress);
        Assert.Equal(env.TeamA, imported.TeamId);
        Assert.Equal("Existing", (await env.Db.Assets.SingleAsync(a => a.AssetTag == "TAG-EXIST")).Name); // no silent overwrite

        var again = await env.Import().CommitAsync(id);                      // committing twice does not import twice
        Assert.Equal(2, await env.Db.Assets.CountAsync());
        Assert.True(again!.Staged.Committed);
        Assert.True(await env.Db.AuditLogs.AnyAsync(l => l.Action == "Import"));
    }

    [Fact]
    public async Task Import_respects_team_permissions()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.TeamEditor, env.TeamA);
        var id = await StageAsync(env, "x.csv", Header,
            "Mine,,,Switch,,,,,AAA,,,,,",
            "Theirs,,,Switch,,,,,BBB,,,,,");
        var p = (await env.Import().PreviewAsync(id))!;
        Assert.Equal("Valid", p.Rows[0].Status);
        Assert.Equal("Error", p.Rows[1].Status);
        Assert.Contains("not allowed", p.Rows[1].Messages[0]);
        await env.Import().CommitAsync(id);
        Assert.Equal(1, await env.Db.Assets.CountAsync());
    }

    [Fact]
    public async Task Viewer_cannot_import_and_other_users_cannot_see_a_staged_file()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.Viewer, env.TeamA);
        var s = Csv(Header, "x,,,Switch,,,,,AAA,,,,,");
        Assert.False((await env.Import().StageAsync(s, "x.csv", s.Length, null)).Succeeded);

        await env.ActAsync(AppRoles.OrgAdmin);
        var id = await StageAsync(env, "x.csv", Header, "x,,,Switch,,,,,AAA,,,,,");
        env.User.UserId = "someone-else";
        Assert.Null(await env.Import().PreviewAsync(id));
    }

    [Theory]
    [InlineData("evil.exe")]
    [InlineData("data.txt")]
    public async Task Bad_extensions_are_rejected(string name)
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        var s = Csv("a,b");
        Assert.False((await env.Import().StageAsync(s, name, s.Length, null)).Succeeded);
    }

    [Fact]
    public async Task Fake_xlsx_and_unknown_columns_are_rejected()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        var fake = new MemoryStream(Encoding.UTF8.GetBytes("this is not a zip"));
        Assert.False((await env.Import().StageAsync(fake, "a.xlsx", fake.Length, null)).Succeeded);
        var s = Csv("Name,Category,Hacker", "x,Switch,y");
        var r = await env.Import().StageAsync(s, "a.csv", s.Length, null);
        Assert.False(r.Succeeded);
        Assert.Contains("Unknown column", r.Error);
    }

    [Fact]
    public async Task Export_permissions_are_team_and_organization_scoped()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        await env.Assets().CreateAsync(env.NewInput(env.TeamA, "=EVIL()"));
        await env.Assets().CreateAsync(env.NewInput(env.TeamB, "Bee"));

        var org = await env.Import().ExportAsync("csv", null);
        Assert.True(org.Succeeded);
        var text = Encoding.UTF8.GetString(org.Value!.Data);
        Assert.Contains("Bee", text);
        Assert.DoesNotContain(",=EVIL()", text);      // formula neutralised
        Assert.Contains("'=EVIL()", text);

        await env.ActAsync(AppRoles.Viewer, env.TeamA);
        Assert.False((await env.Import().ExportAsync("csv", null)).Succeeded);               // org export denied
        Assert.False((await env.Import().ExportAsync("csv", env.TeamB)).Succeeded);          // other team denied
        var mine = await env.Import().ExportAsync("xlsx", env.TeamA);
        Assert.True(mine.Succeeded);
        Assert.Equal((byte)'P', mine.Value!.Data[0]);                                          // xlsx is a zip

        await env.ActAsync(AppRoles.CrossTeamViewer);
        Assert.False((await env.Import().ExportAsync("csv", env.TeamA)).Succeeded);          // cross-team viewers cannot export
    }

    [Fact]
    public async Task Templates_are_downloadable_in_both_formats()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        var csv = await env.Import().TemplateAsync("csv");
        Assert.StartsWith("\uFEFFName", Encoding.UTF8.GetString(csv.Data));
        var xlsx = await env.Import().TemplateAsync("xlsx");
        Assert.Equal((byte)'P', xlsx.Data[0]);
    }
}
