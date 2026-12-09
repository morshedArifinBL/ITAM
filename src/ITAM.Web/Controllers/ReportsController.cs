using ITAM.Infrastructure;
using ITAM.Infrastructure.Services;
using ITAM.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace ITAM.Web.Controllers;

public class ReportsController : AppController
{
    private readonly IReportService _reports;
    private readonly IAccessService _access;
    private readonly Lookups _lookups;

    public ReportsController(IReportService reports, IAccessService access, Lookups lookups) { _reports = reports; _access = access; _lookups = lookups; }

    public IActionResult Index() => View(ReportService.Catalog);

    public async Task<IActionResult> Run([FromQuery] ReportParameters p)
    {
        var scope = await _access.GetScopeAsync();
        ViewBag.Teams = (await _lookups.TeamsAsync(scope, false, true)).Where(t => scope.IsAdmin || scope.IsMemberOf(int.Parse(t.Value!))).ToList();
        ViewBag.Params = p;
        return View(await _reports.RunAsync(p));
    }

    public async Task<IActionResult> Export([FromQuery] ReportParameters p)
    {
        var r = await _reports.RunAsync(p);
        return File(_reports.ToCsv(r), "text/csv", $"report-{p.Type}-{DateTime.UtcNow:yyyyMMdd}.csv");
    }
}
