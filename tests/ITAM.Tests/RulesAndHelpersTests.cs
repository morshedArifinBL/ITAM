using ITAM.Domain;
using ITAM.Infrastructure;
using ITAM.Infrastructure.Services;

namespace ITAM.Tests;

public class AssetRulesTests
{
    [Theory]
    [InlineData("aabbccddeeff", "AA:BB:CC:DD:EE:FF")]
    [InlineData("aa-bb-cc-dd-ee-ff", "AA:BB:CC:DD:EE:FF")]
    [InlineData("aabb.ccdd.eeff", "AA:BB:CC:DD:EE:FF")]
    public void Mac_is_normalised(string input, string expected) => Assert.Equal(expected, AssetRules.NormalizeMac(input));

    [Fact]
    public void Invalid_ip_mac_and_url_are_rejected()
    {
        var i = new AssetInput { Name = "x", CategoryId = 1, TeamId = 1, IPv4Address = "300.1.1.1", IPv6Address = "10.0.0.1", MacAddress = "zz", DocumentationUrl = "javascript:alert(1)" };
        AssetRules.Normalize(i);
        var errors = AssetRules.ValidateFormat(i, Array.Empty<string>());
        Assert.Contains(errors, e => e.Field == "IPv4Address");
        Assert.Contains(errors, e => e.Field == "IPv6Address");
        Assert.Contains(errors, e => e.Field == "MacAddress");
        Assert.Contains(errors, e => e.Field == "DocumentationUrl");
    }

    [Fact]
    public void Valid_values_pass()
    {
        var i = new AssetInput { Name = "x", CategoryId = 1, TeamId = 1, IPv4Address = "10.1.2.3", IPv6Address = "fe80::1", MacAddress = "aa:bb:cc:dd:ee:ff", DocumentationUrl = "https://docs.example.test/x" };
        AssetRules.Normalize(i);
        Assert.Empty(AssetRules.ValidateFormat(i, Array.Empty<string>()));
    }

    [Fact]
    public void Configurable_required_fields_are_enforced()
    {
        var i = new AssetInput { Name = "x", CategoryId = 1, TeamId = 1 };
        var errors = AssetRules.ValidateFormat(i, new[] { "SerialNumber", "OwnerName" });
        Assert.Equal(2, errors.Count);
    }

    [Fact]
    public void Warranty_before_purchase_is_rejected()
    {
        var i = new AssetInput { Name = "x", CategoryId = 1, TeamId = 1, PurchaseDate = new DateOnly(2024, 5, 1), WarrantyExpiration = new DateOnly(2024, 1, 1) };
        Assert.Contains(AssetRules.ValidateFormat(i, Array.Empty<string>()), e => e.Field == "WarrantyExpiration");
    }

    [Fact]
    public void Shared_ip_and_mac_are_not_unique_constraints()
    {
        // Documented design decision: only AssetId is unique. Verify via the EF model.
        using var env = new TestEnv();
        var entity = env.Db.Model.FindEntityType(typeof(Asset))!;
        var unique = entity.GetIndexes().Where(ix => ix.IsUnique).Select(ix => string.Join(",", ix.Properties.Select(p => p.Name))).ToList();
        Assert.Contains("AssetId", unique);
        Assert.DoesNotContain("IPv4Address", unique);
        Assert.DoesNotContain("MacAddress", unique);
        Assert.DoesNotContain("SerialNumber", unique);
    }
}

public class CsvHelperTests
{
    [Fact]
    public void Parses_quotes_commas_and_newlines()
    {
        var rows = CsvHelper.Parse("a,b,c\r\n\"x,1\",\"he said \"\"hi\"\"\",\"line1\nline2\"\r\n");
        Assert.Equal(2, rows.Count);
        Assert.Equal("x,1", rows[1][0]);
        Assert.Equal("he said \"hi\"", rows[1][1]);
        Assert.Equal("line1\nline2", rows[1][2]);
    }

    [Fact]
    public void Strips_bom_and_blank_rows()
    {
        var rows = CsvHelper.Parse("\uFEFFName,Tag\n\n,\nA,1\n");
        Assert.Equal(2, rows.Count);
        Assert.Equal("Name", rows[0][0]);
    }

    [Theory]
    [InlineData("=cmd|' /C calc'!A0", "'=cmd|' /C calc'!A0")]
    [InlineData("+1", "'+1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("plain", "plain")]
    public void Export_neutralises_formula_injection(string input, string expected)
    {
        var escaped = CsvHelper.Escape(input);
        Assert.Equal(expected.Contains(',') ? "\"" + expected + "\"" : expected, escaped);
    }
}

public class AccessScopeTests
{
    private static AccessScope Scope(string role, params int[] teams) => new("u", "u", new HashSet<string> { role }, new HashSet<int>(teams), false);

    [Fact]
    public void Admins_can_do_everything() { var s = Scope(AppRoles.OrgAdmin); Assert.True(s.CanEdit(9) && s.CanDelete(9) && s.CanTransfer(9) && s.CanExportOrganization && s.CanView(9)); }

    [Fact]
    public void Team_editor_is_limited_to_own_team()
    {
        var s = Scope(AppRoles.TeamEditor, 1);
        Assert.True(s.CanEdit(1)); Assert.False(s.CanEdit(2)); Assert.False(s.CanDelete(1)); Assert.False(s.CanTransfer(1));
        Assert.False(s.CanView(2)); Assert.False(s.CanExportOrganization);
    }

    [Fact]
    public void Team_admin_manages_own_team_only()
    {
        var s = Scope(AppRoles.TeamAdmin, 1);
        Assert.True(s.CanDelete(1) && s.CanTransfer(1) && s.CanManageTeam(1));
        Assert.False(s.CanManageTeam(2));
    }

    [Fact]
    public void Viewer_is_read_only()
    {
        var s = Scope(AppRoles.Viewer, 1);
        Assert.True(s.CanView(1)); Assert.False(s.CanEdit(1)); Assert.True(s.CanExportTeam(1)); Assert.False(s.CanExportTeam(2));
    }

    [Fact]
    public void Cross_team_viewer_sees_all_but_edits_and_exports_nothing()
    {
        var s = Scope(AppRoles.CrossTeamViewer);
        Assert.True(s.CanView(5)); Assert.False(s.SeesFullDetail(5)); Assert.False(s.CanEdit(5)); Assert.False(s.CanExportTeam(5));
    }
}
