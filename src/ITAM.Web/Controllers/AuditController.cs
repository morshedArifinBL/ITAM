using ITAM.Domain;
using ITAM.Infrastructure;
using ITAM.Infrastructure.Data;
using ITAM.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ITAM.Web.Controllers;

public class AuditPageVm
{
    public List<AuditLog> Items { get; set; } = new();
    public int Total { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
    public string? Q { get; set; }
    public string? User { get; set; }
    public string? Action { get; set; }
    public string? EntityType { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public List<string> Actions { get; set; } = new();
    public List<string> EntityTypes { get; set; } = new();
}

/// <summary>Read-only audit trail. There are deliberately no edit or delete actions.</summary>
[Authorize(Roles = AppRoles.Admins)]
public class AuditController : AppController
{
    private readonly AppDbContext _db;
    public AuditController(AppDbContext db) { _db = db; }

    public async Task<IActionResult> Index(string? q, string? user, [FromQuery(Name = "action")] string? auditAction, string? entityType, DateOnly? from, DateOnly? to, int page = 1)
    {
        var query = _db.AuditLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(user)) { var u = user.Trim(); query = query.Where(a => a.UserName != null && a.UserName.Contains(u)); }
        if (!string.IsNullOrWhiteSpace(auditAction)) query = query.Where(a => a.Action == auditAction);
        if (!string.IsNullOrWhiteSpace(entityType)) query = query.Where(a => a.EntityType == entityType);
        if (!string.IsNullOrWhiteSpace(q)) { var t = q.Trim(); query = query.Where(a => (a.EntityLabel != null && a.EntityLabel.Contains(t)) || (a.EntityId != null && a.EntityId == t) || (a.Changes != null && a.Changes.Contains(t))); }
        if (from != null) { var f = from.Value.ToDateTime(TimeOnly.MinValue); query = query.Where(a => a.TimestampUtc >= f); }
        if (to != null) { var tt = to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue); query = query.Where(a => a.TimestampUtc < tt); }

        var vm = new AuditPageVm { Q = q, User = user, Action = auditAction, EntityType = entityType, From = from, To = to, Page = Math.Max(1, page) };
        vm.Total = await query.CountAsync();
        vm.Items = await query.OrderByDescending(a => a.TimestampUtc).ThenByDescending(a => a.Id).Skip((vm.Page - 1) * vm.PageSize).Take(vm.PageSize).ToListAsync();
        vm.Actions = await _db.AuditLogs.AsNoTracking().Select(a => a.Action).Distinct().OrderBy(a => a).ToListAsync();
        vm.EntityTypes = await _db.AuditLogs.AsNoTracking().Select(a => a.EntityType).Distinct().OrderBy(a => a).ToListAsync();
        return View(vm);
    }
}
