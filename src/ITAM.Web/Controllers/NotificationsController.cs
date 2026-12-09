using ITAM.Domain;
using ITAM.Infrastructure;
using ITAM.Infrastructure.Data;
using ITAM.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITAM.Web.Controllers;

public class NotificationsController : AppController
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly INotificationService _svc;

    public NotificationsController(AppDbContext db, ICurrentUserContext user, INotificationService svc) { _db = db; _user = user; _svc = svc; }

    public async Task<IActionResult> Index()
    {
        var uid = _user.UserId;
        var list = await _db.Notifications.AsNoTracking().Where(n => n.UserId == uid).OrderByDescending(n => n.CreatedAtUtc).Take(100).ToListAsync();
        return View(list);
    }

    /// <summary>Marks a notification as read and follows its (local) link.</summary>
    public async Task<IActionResult> Open(int id)
    {
        var uid = _user.UserId;
        var n = await _db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == uid);
        if (n == null) return NotFound();
        n.IsRead = true;
        await _db.SaveChangesAsync();
        return !string.IsNullOrEmpty(n.Link) && Url.IsLocalUrl(n.Link) ? LocalRedirect(n.Link) : RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> MarkAllRead()
    {
        var uid = _user.UserId;
        var items = await _db.Notifications.Where(n => n.UserId == uid && !n.IsRead).ToListAsync();
        foreach (var n in items) n.IsRead = true;
        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = AppRoles.Admins), HttpPost]
    public async Task<IActionResult> RunCheck()
    {
        var n = await _svc.RunWarrantyCheckAsync();
        TempData.Success($"Warranty / maintenance check complete: {n} new notification(s).");
        return RedirectToAction(nameof(Index));
    }
}
