using ITAM.Domain;
using ITAM.Infrastructure;
using ITAM.Infrastructure.Data;
using ITAM.Web.Infrastructure;
using ITAM.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITAM.Web.Controllers;

public class AssetsController : AppController
{
    private readonly IAssetService _assets;
    private readonly IAccessService _access;
    private readonly Lookups _lookups;
    private readonly AppDbContext _db;

    public AssetsController(IAssetService assets, IAccessService access, Lookups lookups, AppDbContext db)
    {
        _assets = assets; _access = access; _lookups = lookups; _db = db;
    }

    /// <summary>Team inventory: the assets of the user's own teams (administrators see everything).</summary>
    public async Task<IActionResult> Index([FromQuery] AssetSearchQuery q)
    {
        var scope = await _access.GetScopeAsync();
        q.MineOnly = !scope.IsAdmin && !scope.IsCrossTeamViewer;
        var vm = await SearchVm.BuildAsync(_assets, _lookups, scope, q, "Index", "Assets", "Inventory",
            scope.IsAdmin ? "All assets in the organization" : "Assets owned by your team(s)");
        return View("~/Views/Shared/SearchPage.cshtml", vm);
    }

    public async Task<IActionResult> Details(int id)
    {
        var d = await _assets.GetDetailAsync(id);
        if (d == null) return NotFound();
        return View(new AssetDetailsVm { Asset = d });
    }

    // ---------------- create / edit

    [Authorize(Roles = AppRoles.AssetEditors), HttpGet]
    public async Task<IActionResult> Create(int? teamId)
    {
        var scope = await _access.GetScopeAsync();
        var vm = new AssetFormVm { Input = new AssetInput() };
        vm.Teams = await _lookups.TeamsAsync(scope, true);
        if (teamId != null && vm.Teams.Any(t => t.Value == teamId.ToString())) vm.Input.TeamId = teamId.Value;
        else if (vm.Teams.Count == 1) vm.Input.TeamId = int.Parse(vm.Teams[0].Value!);
        await FillFormAsync(vm);
        return View("Form", vm);
    }

    [Authorize(Roles = AppRoles.AssetEditors), HttpPost]
    public async Task<IActionResult> Create([Bind(Prefix = "Input")] AssetInput input)
    {
        var scope = await _access.GetScopeAsync();
        if (ModelState.IsValid)
        {
            var res = await _assets.CreateAsync(input);
            if (res.Succeeded) { TempData.Success($"Asset {res.Value!.AssetId} created."); return RedirectToAction(nameof(Details), new { id = res.Value.Id }); }
            AddErrors(res, "Input.");
        }
        var vm = new AssetFormVm { Input = input, Teams = await _lookups.TeamsAsync(scope, true) };
        await FillFormAsync(vm);
        return View("Form", vm);
    }

    [Authorize(Roles = AppRoles.AssetEditors), HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var input = await _assets.GetInputForEditAsync(id);
        if (input == null) return NotFound();
        var vm = new AssetFormVm { Input = input, IsEdit = true };
        await FillFormAsync(vm);
        return View("Form", vm);
    }

    [Authorize(Roles = AppRoles.AssetEditors), HttpPost]
    public async Task<IActionResult> Edit(int id, [Bind(Prefix = "Input")] AssetInput input)
    {
        if (ModelState.IsValid)
        {
            var res = await _assets.UpdateAsync(id, input);
            if (res.Succeeded) { TempData.Success("Asset updated."); return RedirectToAction(nameof(Details), new { id }); }
            if (res.Error == "Asset not found.") return NotFound();
            AddErrors(res, "Input.");
        }
        input.Id = id;
        var current = await _assets.GetInputForEditAsync(id);
        if (current == null) return NotFound();
        input.TeamId = current.TeamId;
        var vm = new AssetFormVm { Input = input, IsEdit = true };
        await FillFormAsync(vm);
        return View("Form", vm);
    }

    private async Task FillFormAsync(AssetFormVm vm)
    {
        vm.Required = await _assets.GetRequiredFieldsAsync();
        vm.Categories = await _lookups.CategoriesAsync();
        vm.Types = vm.Input.CategoryId > 0 ? await _lookups.TypesAsync(vm.Input.CategoryId) : new();
        vm.Vendors = await _lookups.VendorsAsync();
        vm.Locations = await _lookups.LocationsAsync();
        vm.DataCenters = await _lookups.DataCentersAsync();
        vm.Racks = await _lookups.RacksAsync();
        vm.CustomFieldDefs = await _db.CustomFieldDefinitions.AsNoTracking().Where(d => d.IsActive).OrderBy(d => d.SortOrder).ThenBy(d => d.Label).ToListAsync();
        if (vm.IsEdit)
        {
            var team = await _db.Teams.AsNoTracking().FirstOrDefaultAsync(t => t.Id == vm.Input.TeamId);
            vm.TeamName = team == null ? "" : $"{team.Name} ({team.Code})";
            vm.AssetIdText = await _db.Assets.AsNoTracking().Where(a => a.Id == vm.Input.Id).Select(a => a.AssetId).FirstOrDefaultAsync();
        }
    }

    // ---------------- lifecycle

    [Authorize(Roles = AppRoles.AssetEditors), HttpPost]
    public async Task<IActionResult> Decommission(int id, string reason)
    {
        var res = await _assets.DecommissionAsync(id, reason);
        if (res.Succeeded) TempData.Success("Asset decommissioned."); else TempData.Error(res.Error ?? "Could not decommission the asset.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = AppRoles.TeamManagers), HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var res = await _assets.DeleteAsync(id);
        if (res.Succeeded) { TempData.Success("Asset deleted (history is retained in the audit log)."); return RedirectToAction(nameof(Index)); }
        TempData.Error(res.Error ?? "Could not delete the asset.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = AppRoles.TeamManagers), HttpGet]
    public async Task<IActionResult> Transfer(int id)
    {
        var d = await _assets.GetDetailAsync(id);
        if (d == null) return NotFound();
        if (!d.CanTransfer) return Forbid();
        var scope = await _access.GetScopeAsync();
        var teams = (await _lookups.TeamsAsync(scope, false)).Where(t => t.Value != d.TeamId.ToString()).ToList();
        return View(new TransferVm { Asset = d, Teams = teams, Input = new TransferInput { AssetId = id, ApprovedBy = User.Identity?.Name ?? "" } });
    }

    [Authorize(Roles = AppRoles.TeamManagers), HttpPost]
    public async Task<IActionResult> Transfer(int id, [Bind(Prefix = "Input")] TransferInput input)
    {
        input.AssetId = id;
        if (ModelState.IsValid)
        {
            var res = await _assets.TransferAsync(input);
            if (res.Succeeded) { TempData.Success("Ownership transferred."); return RedirectToAction(nameof(Details), new { id }); }
            AddErrors(res, "Input.");
        }
        var d = await _assets.GetDetailAsync(id);
        if (d == null) return NotFound();
        if (!d.CanTransfer) return Forbid();
        var scope = await _access.GetScopeAsync();
        var teams = (await _lookups.TeamsAsync(scope, false)).Where(t => t.Value != d.TeamId.ToString()).ToList();
        return View(new TransferVm { Asset = d, Teams = teams, Input = input });
    }

    // ---------------- relationships

    [Authorize(Roles = AppRoles.AssetEditors), HttpPost]
    public async Task<IActionResult> AddRelationship(int id, RelationshipForm form)
    {
        var res = await _assets.AddRelationshipAsync(id, form.TargetAssetId, form.Type, form.Notes);
        if (res.Succeeded) TempData.Success("Relationship added."); else TempData.Error(res.Error ?? "Could not add the relationship.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = AppRoles.AssetEditors), HttpPost]
    public async Task<IActionResult> RemoveRelationship(int id, int relationshipId)
    {
        var res = await _assets.RemoveRelationshipAsync(relationshipId);
        if (res.Succeeded) TempData.Success("Relationship removed."); else TempData.Error(res.Error ?? "Could not remove the relationship.");
        return RedirectToAction(nameof(Details), new { id });
    }

    // ---------------- lookups for the form

    [HttpGet]
    public async Task<IActionResult> Types(int categoryId) =>
        Json((await _lookups.TypesAsync(categoryId)).Select(t => new { id = t.Value, name = t.Text }));

    [HttpGet]
    public async Task<IActionResult> Racks(int? dataCenterId) =>
        Json((await _lookups.RacksAsync(dataCenterId)).Select(t => new { id = t.Value, name = t.Text }));
}

public static class SearchVm
{
    public static async Task<SearchPageVm> BuildAsync(IAssetService assets, Lookups lookups, AccessScope scope, AssetSearchQuery q,
        string action, string controller, string heading, string sub)
    {
        var result = await assets.SearchAsync(q);
        return new SearchPageVm
        {
            Query = q, Result = result, FormAction = action, FormController = controller, Heading = heading, Subheading = sub,
            Teams = await lookups.TeamsAsync(scope, false, true), Categories = await lookups.CategoriesAsync(),
            Locations = await lookups.LocationsAsync(), DataCenters = await lookups.DataCentersAsync(), Vendors = await lookups.VendorsAsync(),
            CanCreate = scope.CanEditAnyTeam
        };
    }
}
