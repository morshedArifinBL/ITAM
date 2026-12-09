using System.Text.Json;
using ITAM.Domain;
using ITAM.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ITAM.Tests;

public class AssetServiceTests
{
    private static async Task<TestEnv> NewEnvAsync()
    {
        var env = new TestEnv();
        await env.SeedAsync();
        return env;
    }

    [Fact]
    public async Task Create_assigns_sequential_unique_ids_and_writes_audit()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.TeamEditor, env.TeamA);
        var r1 = await env.Assets().CreateAsync(env.NewInput(env.TeamA, "One"));
        var r2 = await env.Assets().CreateAsync(env.NewInput(env.TeamA, "Two"));
        Assert.True(r1.Succeeded, r1.Error);
        Assert.True(r2.Succeeded, r2.Error);
        Assert.NotEqual(r1.Value!.AssetId, r2.Value!.AssetId);
        Assert.StartsWith("AST-", r1.Value.AssetId);
        var log = await env.Db.AuditLogs.SingleAsync(l => l.EntityType == "Asset" && l.Action == "Create" && l.EntityId == r1.Value.Id.ToString());
        Assert.Equal(env.User.UserName, log.UserName);
        Assert.Contains("Name", log.Changes!);
    }

    [Fact]
    public async Task Editor_cannot_create_in_another_team()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.TeamEditor, env.TeamA);
        var r = await env.Assets().CreateAsync(env.NewInput(env.TeamB));
        Assert.False(r.Succeeded);
        Assert.Contains(r.Errors, e => e.Field == "TeamId");
        Assert.Equal(0, await env.Db.Assets.CountAsync());
    }

    [Fact]
    public async Task Viewer_cannot_create()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.Viewer, env.TeamA);
        var r = await env.Assets().CreateAsync(env.NewInput(env.TeamA));
        Assert.False(r.Succeeded);
    }

    [Fact]
    public async Task Rack_units_cannot_overlap_or_exceed_capacity()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        var a = env.NewInput(env.TeamA, "R1"); a.RackId = env.RackId; a.RackUnitPosition = 10; a.RackUnitSize = 2;
        Assert.True((await env.Assets().CreateAsync(a)).Succeeded);
        var b = env.NewInput(env.TeamA, "R2"); b.RackId = env.RackId; b.RackUnitPosition = 11; b.RackUnitSize = 1;
        var rb = await env.Assets().CreateAsync(b);
        Assert.False(rb.Succeeded);
        Assert.Contains(rb.Errors, e => e.Message.Contains("overlap"));
        var c = env.NewInput(env.TeamA, "R3"); c.RackId = env.RackId; c.RackUnitPosition = 42; c.RackUnitSize = 2;
        Assert.False((await env.Assets().CreateAsync(c)).Succeeded);
        var d = env.NewInput(env.TeamA, "R4"); d.RackId = env.RackId; d.RackUnitPosition = 12; d.RackUnitSize = 1;
        Assert.True((await env.Assets().CreateAsync(d)).Succeeded);
    }

    [Fact]
    public async Task Duplicate_asset_tag_is_rejected_but_shared_ip_is_allowed()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        var a = env.NewInput(env.TeamA, "T1"); a.AssetTag = "TAG-1";
        var b = env.NewInput(env.TeamB, "T2"); b.AssetTag = "TAG-1";
        Assert.True((await env.Assets().CreateAsync(a)).Succeeded);
        Assert.False((await env.Assets().CreateAsync(b)).Succeeded);
        b.AssetTag = "TAG-2"; // same IPv4 as first asset (10.0.0.1) - legitimate shared address
        Assert.True((await env.Assets().CreateAsync(b)).Succeeded);
    }

    [Fact]
    public async Task Search_enforces_team_isolation_and_cross_team_visibility()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        await env.Assets().CreateAsync(env.NewInput(env.TeamA, "Alpha-Router"));
        await env.Assets().CreateAsync(env.NewInput(env.TeamB, "Beta-Router"));

        await env.ActAsync(AppRoles.Viewer, env.TeamA);
        var own = await env.Assets().SearchAsync(new AssetSearchQuery { Q = "router" });
        Assert.Single(own.Items);
        Assert.Equal("Alpha-Router", own.Items[0].Name);

        await env.ActAsync(AppRoles.CrossTeamViewer);
        var all = await env.Assets().SearchAsync(new AssetSearchQuery { Q = "ROUTER" });
        Assert.Equal(2, all.Total);
        Assert.All(all.Items, i => Assert.False(string.IsNullOrEmpty(i.TeamName))); // owning team always shown
    }

    [Fact]
    public async Task Search_is_partial_case_insensitive_and_covers_ip_serial_owner()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        var i = env.NewInput(env.TeamA, "Edge-Firewall"); i.MacAddress = "aa:bb:cc:dd:ee:ff"; i.Hostname = "fw-edge-01";
        await env.Assets().CreateAsync(i);
        foreach (var term in new[] { "edge-fire", "10.0.0", "SN-Edge", "jane", "aabbcc", "FW-EDGE", "E100" })
        {
            var r = await env.Assets().SearchAsync(new AssetSearchQuery { Q = term });
            Assert.True(r.Total == 1, $"term '{term}' returned {r.Total}");
        }
        Assert.Equal(0, (await env.Assets().SearchAsync(new AssetSearchQuery { Q = "does-not-exist" })).Total);
        Assert.Equal(1, (await env.Assets().SearchAsync(new AssetSearchQuery { Q = "edge", Ip = "10.0.0.1", Owner = "Jane" })).Total); // combined filters
    }

    [Fact]
    public async Task Hidden_fields_are_masked_and_not_searchable_for_other_teams()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        var r = await env.Assets().CreateAsync(env.NewInput(env.TeamB, "Secret-Box"));
        await env.Settings.SetFieldVisibilityAsync(new Dictionary<string, bool> { ["SerialNumber"] = false, ["Notes"] = false, ["IPv4Address"] = true });

        await env.ActAsync(AppRoles.CrossTeamViewer);
        var search = await env.Assets().SearchAsync(new AssetSearchQuery { Q = "Secret-Box" });
        Assert.Null(search.Items[0].SerialNumber);              // masked
        Assert.Equal("10.0.0.1", search.Items[0].IPv4Address);   // still visible
        Assert.Equal(0, (await env.Assets().SearchAsync(new AssetSearchQuery { Q = "SN-Secret" })).Total);        // no leak by searching hidden value
        Assert.Equal(0, (await env.Assets().SearchAsync(new AssetSearchQuery { Serial = "SN-Secret" })).Total);

        var detail = await env.Assets().GetDetailAsync(r.Value!.Id);
        Assert.NotNull(detail);
        Assert.Null(detail!.SerialNumber); Assert.Null(detail.Notes); Assert.Empty(detail.History); Assert.Contains("Notes", detail.HiddenFields);

        await env.ActAsync(AppRoles.Viewer, env.TeamB); // owning team sees everything
        Assert.Equal(1, (await env.Assets().SearchAsync(new AssetSearchQuery { Serial = "SN-Secret" })).Total);
        var own = await env.Assets().GetDetailAsync(r.Value.Id);
        Assert.Equal("SN-Secret-Box", own!.SerialNumber);
        Assert.NotEmpty(own.History);
    }

    [Fact]
    public async Task Details_of_other_teams_assets_are_not_found_for_team_only_users()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        var r = await env.Assets().CreateAsync(env.NewInput(env.TeamB, "B-only"));
        await env.ActAsync(AppRoles.TeamAdmin, env.TeamA);
        Assert.Null(await env.Assets().GetDetailAsync(r.Value!.Id));
        Assert.Null(await env.Assets().GetInputForEditAsync(r.Value.Id));
        Assert.False((await env.Assets().UpdateAsync(r.Value.Id, env.NewInput(env.TeamB, "hack"))).Succeeded);
        Assert.False((await env.Assets().DeleteAsync(r.Value.Id)).Succeeded);
        Assert.False((await env.Assets().DecommissionAsync(r.Value.Id, "x")).Succeeded);
    }

    [Fact]
    public async Task Update_records_before_after_values_and_blocks_stale_edits()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.TeamEditor, env.TeamA);
        var created = (await env.Assets().CreateAsync(env.NewInput(env.TeamA, "Before"))).Value!;
        var input = (await env.Assets().GetInputForEditAsync(created.Id))!;
        input.Name = "After";
        var stale = input.ConcurrencyStamp;
        Assert.True((await env.Assets().UpdateAsync(created.Id, input)).Succeeded);

        var log = await env.Db.AuditLogs.Where(l => l.Action == "Update" && l.EntityId == created.Id.ToString()).SingleAsync();
        var changes = JsonSerializer.Deserialize<Dictionary<string, AuditChange>>(log.Changes!)!;
        Assert.Equal("Before", changes["Name"].Old);
        Assert.Equal("After", changes["Name"].New);

        env.Db.ChangeTracker.Clear();
        var again = (await env.Assets().GetInputForEditAsync(created.Id))!;
        again.Name = "Third"; again.ConcurrencyStamp = stale; // someone else already saved
        Assert.False((await env.Assets().UpdateAsync(created.Id, again)).Succeeded);
    }

    [Fact]
    public async Task Transfer_preserves_history_and_requires_permission()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        var asset = (await env.Assets().CreateAsync(env.NewInput(env.TeamA, "Movable"))).Value!;

        await env.ActAsync(AppRoles.TeamEditor, env.TeamA);
        Assert.False((await env.Assets().TransferAsync(new TransferInput { AssetId = asset.Id, ToTeamId = env.TeamB, ApprovedBy = "Boss" })).Succeeded);

        await env.ActAsync(AppRoles.TeamAdmin, env.TeamA);
        var ok = await env.Assets().TransferAsync(new TransferInput { AssetId = asset.Id, ToTeamId = env.TeamB, ApprovedBy = "Head of IT", Notes = "re-org" });
        Assert.True(ok.Succeeded, ok.Error);
        env.Db.ChangeTracker.Clear();

        Assert.Equal(env.TeamB, (await env.Db.Assets.SingleAsync(a => a.Id == asset.Id)).TeamId);
        var t = await env.Db.AssetTransfers.SingleAsync();
        Assert.Equal(env.TeamA, t.FromTeamId); Assert.Equal(env.TeamB, t.ToTeamId);
        Assert.Equal("Head of IT", t.ApprovedByName); Assert.Equal(env.User.UserName, t.TransferredByName); Assert.Equal("re-org", t.Notes);
        Assert.True(await env.Db.AuditLogs.AnyAsync(l => l.Action == "Transfer" && l.EntityId == asset.Id.ToString()));

        // previous owner lost access; cannot transfer again
        Assert.Null(await env.Assets().GetDetailAsync(asset.Id));
        Assert.False((await env.Assets().TransferAsync(new TransferInput { AssetId = asset.Id, ToTeamId = env.TeamA, ApprovedBy = "x" })).Succeeded);
    }

    [Fact]
    public async Task Relationships_can_be_added_and_removed_with_validation()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        var host = (await env.Assets().CreateAsync(env.NewInput(env.TeamA, "Hypervisor"))).Value!;
        var vm = (await env.Assets().CreateAsync(env.NewInput(env.TeamA, "VM"))).Value!;
        var other = (await env.Assets().CreateAsync(env.NewInput(env.TeamB, "Other"))).Value!;

        Assert.True((await env.Assets().AddRelationshipAsync(vm.Id, host.AssetId, RelationshipType.RunsOn, null)).Succeeded);
        Assert.False((await env.Assets().AddRelationshipAsync(vm.Id, host.AssetId, RelationshipType.RunsOn, null)).Succeeded);  // duplicate
        Assert.False((await env.Assets().AddRelationshipAsync(vm.Id, vm.AssetId, RelationshipType.RunsOn, null)).Succeeded);    // self
        Assert.False((await env.Assets().AddRelationshipAsync(vm.Id, "NOPE", RelationshipType.RunsOn, null)).Succeeded);        // unknown

        var onHost = (await env.Assets().GetDetailAsync(host.Id))!;
        Assert.Single(onHost.Relationships);
        Assert.Equal("Runs", onHost.Relationships[0].Label); // inverse label seen from the host

        // a team-A editor cannot link to an asset of a team they cannot view
        await env.ActAsync(AppRoles.TeamEditor, env.TeamA);
        Assert.False((await env.Assets().AddRelationshipAsync(vm.Id, other.AssetId, RelationshipType.ConnectedTo, null)).Succeeded);

        var relId = (await env.Assets().GetDetailAsync(vm.Id))!.Relationships.Single().RelationshipId;
        Assert.True((await env.Assets().RemoveRelationshipAsync(relId)).Succeeded);
        Assert.Empty((await env.Assets().GetDetailAsync(vm.Id))!.Relationships);
    }

    [Fact]
    public async Task Decommission_and_soft_delete_hide_assets_but_keep_records()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        var a = (await env.Assets().CreateAsync(env.NewInput(env.TeamA, "Old-One"))).Value!;
        var b = (await env.Assets().CreateAsync(env.NewInput(env.TeamA, "Gone-One"))).Value!;

        Assert.False((await env.Assets().DecommissionAsync(a.Id, "  ")).Succeeded);
        Assert.True((await env.Assets().DecommissionAsync(a.Id, "End of life")).Succeeded);
        Assert.Equal(1, (await env.Assets().SearchAsync(new AssetSearchQuery { Q = "One" })).Total);
        Assert.Equal(2, (await env.Assets().SearchAsync(new AssetSearchQuery { Q = "One", IncludeRetired = true })).Total);
        Assert.True(await env.Db.AuditLogs.AnyAsync(l => l.Action == "Decommission"));

        Assert.True((await env.Assets().DeleteAsync(b.Id)).Succeeded);
        Assert.Equal(0, (await env.Assets().SearchAsync(new AssetSearchQuery { Q = "Gone", IncludeRetired = true })).Total);
        Assert.True(await env.Db.Assets.IgnoreQueryFilters().AnyAsync(x => x.Id == b.Id && x.IsDeleted));   // soft-deleted, not removed
        Assert.True(await env.Db.AuditLogs.AnyAsync(l => l.Action == "Delete" && l.EntityId == b.Id.ToString()));
    }

    [Fact]
    public async Task Audit_log_entries_cannot_be_modified_or_deleted()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        await env.Assets().CreateAsync(env.NewInput(env.TeamA, "Audited"));
        var entry = await env.Db.AuditLogs.FirstAsync();
        entry.Action = "Tampered";
        await Assert.ThrowsAsync<InvalidOperationException>(() => env.Db.SaveChangesAsync());
        env.Db.ChangeTracker.Clear();
        var entry2 = await env.Db.AuditLogs.FirstAsync();
        env.Db.AuditLogs.Remove(entry2);
        await Assert.ThrowsAsync<InvalidOperationException>(() => env.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task Required_fields_setting_is_enforced()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        await env.Settings.SetManyAsync(new Dictionary<string, string> { [SettingKeys.RequiredFields] = "SerialNumber,Hostname" });
        var i = env.NewInput(env.TeamA, "NoHost");
        var r = await env.Assets().CreateAsync(i);
        Assert.False(r.Succeeded);
        Assert.Contains(r.Errors, e => e.Field == "Hostname");
        i.Hostname = "host-1";
        Assert.True((await env.Assets().CreateAsync(i)).Succeeded);
    }

    [Fact]
    public async Task Persistence_survives_a_new_context_on_the_same_store()
    {
        using var env = await NewEnvAsync();
        await env.ActAsync(AppRoles.OrgAdmin);
        var created = (await env.Assets().CreateAsync(env.NewInput(env.TeamA, "Persisted"))).Value!;
        env.Db.ChangeTracker.Clear();
        var reloaded = await env.Db.Assets.AsNoTracking().Include(a => a.Team).SingleAsync(a => a.Id == created.Id);
        Assert.Equal("Persisted", reloaded.Name);
        Assert.Equal("Team A", reloaded.Team.Name);
        Assert.NotEqual(default, reloaded.CreatedAtUtc);
        Assert.Equal(env.User.UserName, reloaded.CreatedBy);
    }
}
