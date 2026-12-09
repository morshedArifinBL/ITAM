using ITAM.Domain;
using ITAM.Infrastructure;
using ITAM.Web.Infrastructure;
using ITAM.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ITAM.Web.Controllers;

public class ImportExportController : AppController
{
    private readonly IImportExportService _svc;
    private readonly IAccessService _access;
    private readonly Lookups _lookups;

    public ImportExportController(IImportExportService svc, IAccessService access, Lookups lookups) { _svc = svc; _access = access; _lookups = lookups; }

    public async Task<IActionResult> Index()
    {
        var scope = await _access.GetScopeAsync();
        var teams = await _lookups.TeamsAsync(scope, false);
        return View(new ImportIndexVm
        {
            CanImport = scope.CanEditAnyTeam, CanExportOrg = scope.CanExportOrganization,
            Teams = await _lookups.TeamsAsync(scope, true),
            ExportTeams = teams.Where(t => scope.CanExportTeam(int.Parse(t.Value!))).ToList()
        });
    }

    [HttpGet]
    public async Task<IActionResult> Template(string format = "csv")
    {
        var f = await _svc.TemplateAsync(format);
        return File(f.Data, f.ContentType, f.FileName);
    }

    [Authorize(Roles = AppRoles.AssetEditors), HttpPost, RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Upload(IFormFile? file, int? defaultTeamId)
    {
        if (file == null || file.Length == 0) { TempData.Error("Choose a CSV or XLSX file to upload."); return RedirectToAction(nameof(Index)); }
        await using var stream = file.OpenReadStream();
        var res = await _svc.StageAsync(stream, file.FileName, file.Length, defaultTeamId);
        if (!res.Succeeded) { TempData.Error(res.Error ?? "Upload failed."); return RedirectToAction(nameof(Index)); }
        return RedirectToAction(nameof(Preview), new { id = res.Value });
    }

    [Authorize(Roles = AppRoles.AssetEditors)]
    public async Task<IActionResult> Preview(Guid id)
    {
        var p = await _svc.PreviewAsync(id);
        if (p == null) return NotFound();
        return View(p);
    }

    [Authorize(Roles = AppRoles.AssetEditors), HttpPost]
    public async Task<IActionResult> Commit(Guid id)
    {
        var p = await _svc.CommitAsync(id);
        if (p == null) return NotFound();
        return View("Result", p);
    }

    [Authorize(Roles = AppRoles.AssetEditors)]
    public async Task<IActionResult> ErrorReport(Guid id)
    {
        var p = await _svc.PreviewAsync(id);
        if (p == null) return NotFound();
        return File(_svc.ErrorReportCsv(p), "text/csv", "import-error-report.csv");
    }

    [HttpGet]
    public async Task<IActionResult> Export(string format = "csv", int? teamId = null)
    {
        var res = await _svc.ExportAsync(format, teamId);
        if (!res.Succeeded) { TempData.Error(res.Error ?? "Export failed."); return RedirectToAction(nameof(Index)); }
        return File(res.Value!.Data, res.Value.ContentType, res.Value.FileName);
    }
}
