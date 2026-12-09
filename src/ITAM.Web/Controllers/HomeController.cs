using System.Diagnostics;
using ITAM.Infrastructure;
using ITAM.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ITAM.Web.Controllers;

public class HomeController : AppController
{
    private readonly IDashboardService _dashboard;
    public HomeController(IDashboardService dashboard) { _dashboard = dashboard; }

    public async Task<IActionResult> Index() => View(await _dashboard.GetAsync());

    [AllowAnonymous]
    public IActionResult Error() { ViewBag.RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier; return View(); }

    [AllowAnonymous]
    public IActionResult HttpStatus(int code) { ViewBag.Code = code; return View(); }
}
