using ITAM.Infrastructure;
using ITAM.Web.Infrastructure;
using ITAM.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace ITAM.Web.Controllers;

public class SearchController : AppController
{
    private readonly IAssetService _assets;
    private readonly IAccessService _access;
    private readonly Lookups _lookups;

    public SearchController(IAssetService assets, IAccessService access, Lookups lookups) { _assets = assets; _access = access; _lookups = lookups; }

    /// <summary>Global search across every team the user is authorized to discover.</summary>
    public async Task<IActionResult> Index([FromQuery] AssetSearchQuery q)
    {
        var scope = await _access.GetScopeAsync();
        q.MineOnly = false;
        var sub = scope.CanViewAllTeams ? "Searching all teams" : "Searching your team(s) - ask an administrator for the Cross-Team Viewer role to search the whole organization";
        var vm = await SearchVm.BuildAsync(_assets, _lookups, scope, q, "Index", "Search", "Global search", sub);
        return View("~/Views/Shared/SearchPage.cshtml", vm);
    }

    [HttpGet]
    public async Task<IActionResult> Suggest(string q) => Json(await _assets.SuggestAsync(q ?? ""));
}
