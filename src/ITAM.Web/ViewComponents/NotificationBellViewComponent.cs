using ITAM.Domain;
using ITAM.Infrastructure;
using ITAM.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITAM.Web.ViewComponents;

public class NotificationBellViewComponent : ViewComponent
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _user;
    public NotificationBellViewComponent(AppDbContext db, ICurrentUserContext user) { _db = db; _user = user; }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        var uid = _user.UserId;
        if (uid == null) return Content("");
        var unread = await _db.Notifications.AsNoTracking().CountAsync(n => n.UserId == uid && !n.IsRead);
        var latest = await _db.Notifications.AsNoTracking().Where(n => n.UserId == uid).OrderByDescending(n => n.CreatedAtUtc).Take(5).ToListAsync();
        return View((unread, latest));
    }
}
