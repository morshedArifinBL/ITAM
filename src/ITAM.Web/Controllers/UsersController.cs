using System.Text;
using ITAM.Domain;
using ITAM.Infrastructure;
using ITAM.Infrastructure.Data;
using ITAM.Web.Infrastructure;
using ITAM.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace ITAM.Web.Controllers;

[Authorize(Roles = AppRoles.Admins)]
public class UsersController : AppController
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly AppDbContext _db;
    private readonly IAuditService _audit;
    private readonly IAccessService _access;
    private readonly Lookups _lookups;

    public UsersController(UserManager<ApplicationUser> users, AppDbContext db, IAuditService audit, IAccessService access, Lookups lookups)
    {
        _users = users; _db = db; _audit = audit; _access = access; _lookups = lookups;
    }

    public async Task<IActionResult> Index(string? q)
    {
        var query = _db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q)) { var t = q.Trim(); query = query.Where(u => u.Email!.Contains(t) || u.FullName.Contains(t)); }
        var users = await query.OrderBy(u => u.FullName).Take(500).ToListAsync();
        var roleMap = await (from ur in _db.UserRoles join r in _db.Roles on ur.RoleId equals r.Id select new { ur.UserId, r.Name }).ToListAsync();
        var teamMap = await _db.UserTeams.AsNoTracking().Select(t => new { t.UserId, t.Team.Code }).ToListAsync();
        var list = users.Select(u => new UserListItem
        {
            Id = u.Id, Email = u.Email ?? "", FullName = u.FullName, IsActive = u.IsActive, LastLoginUtc = u.LastLoginUtc,
            Locked = u.LockoutEnd != null && u.LockoutEnd > DateTimeOffset.UtcNow,
            Role = AppRoles.Display(roleMap.FirstOrDefault(r => r.UserId == u.Id)?.Name ?? ""),
            Teams = string.Join(", ", teamMap.Where(t => t.UserId == u.Id).Select(t => t.Code))
        }).ToList();
        ViewBag.Q = q;
        return View(list);
    }

    private async Task<List<SelectListItem>> RoleOptionsAsync()
    {
        var scope = await _access.GetScopeAsync();
        return AppRoles.All.Where(r => r != AppRoles.SuperAdmin || scope.IsSuperAdmin).Select(r => new SelectListItem(AppRoles.Display(r), r)).ToList();
    }

    private async Task FillAsync(UserEditVm vm)
    {
        var scope = await _access.GetScopeAsync();
        vm.AllTeams = await _lookups.TeamsAsync(scope, false, true);
        vm.Roles = await RoleOptionsAsync();
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var vm = new UserEditVm();
        await FillAsync(vm);
        return View("Edit", vm);
    }

    [HttpPost]
    public async Task<IActionResult> Create(UserEditVm m)
    {
        var scope = await _access.GetScopeAsync();
        if (m.Role == AppRoles.SuperAdmin && !scope.IsSuperAdmin) ModelState.AddModelError(nameof(m.Role), "Only a Super Admin can create Super Admins.");
        if (!AppRoles.All.Contains(m.Role)) ModelState.AddModelError(nameof(m.Role), "Unknown role.");
        if (string.IsNullOrWhiteSpace(m.Password)) ModelState.AddModelError(nameof(m.Password), "An initial password is required.");
        if (!ModelState.IsValid) { await FillAsync(m); return View("Edit", m); }

        var user = new ApplicationUser { UserName = m.Email.Trim(), Email = m.Email.Trim(), EmailConfirmed = true, FullName = m.FullName.Trim(), EmployeeId = m.EmployeeId, Department = m.Department, IsActive = m.IsActive };
        var res = await _users.CreateAsync(user, m.Password!);
        if (!res.Succeeded)
        {
            foreach (var e in res.Errors) ModelState.AddModelError(e.Code.Contains("Password") ? nameof(m.Password) : "", e.Description);
            await FillAsync(m); return View("Edit", m);
        }
        await _users.AddToRoleAsync(user, m.Role);
        foreach (var tid in m.TeamIds.Distinct()) _db.UserTeams.Add(new UserTeam { UserId = user.Id, TeamId = tid });
        await _db.SaveChangesAsync();
        await _audit.LogAsync("UserCreated", "User", user.Id, user.Email, new Dictionary<string, AuditChange> { ["Role"] = new(null, m.Role), ["Teams"] = new(null, string.Join(",", m.TeamIds)) });
        TempData.Success("User created.");
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(string id)
    {
        var user = await _users.FindByIdAsync(id);
        if (user == null) return NotFound();
        var scope = await _access.GetScopeAsync();
        var roles = await _users.GetRolesAsync(user);
        if (roles.Contains(AppRoles.SuperAdmin) && !scope.IsSuperAdmin) return Forbid();
        var vm = new UserEditVm
        {
            Id = user.Id, Email = user.Email ?? "", FullName = user.FullName, EmployeeId = user.EmployeeId, Department = user.Department,
            IsActive = user.IsActive, Role = roles.FirstOrDefault() ?? AppRoles.Viewer,
            TeamIds = await _db.UserTeams.AsNoTracking().Where(t => t.UserId == id).Select(t => t.TeamId).ToListAsync()
        };
        await FillAsync(vm);
        ViewBag.ResetLink = TempData["ResetLink"];
        ViewBag.Locked = user.LockoutEnd != null && user.LockoutEnd > DateTimeOffset.UtcNow;
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(string id, UserEditVm m)
    {
        var user = await _users.FindByIdAsync(id);
        if (user == null) return NotFound();
        var scope = await _access.GetScopeAsync();
        var oldRoles = await _users.GetRolesAsync(user);
        if (oldRoles.Contains(AppRoles.SuperAdmin) && !scope.IsSuperAdmin) return Forbid();
        if (m.Role == AppRoles.SuperAdmin && !scope.IsSuperAdmin) ModelState.AddModelError(nameof(m.Role), "Only a Super Admin can assign the Super Admin role.");
        if (!AppRoles.All.Contains(m.Role)) ModelState.AddModelError(nameof(m.Role), "Unknown role.");
        var isSelf = user.Id == scope.UserId;
        if (isSelf && (!m.IsActive || !oldRoles.Contains(m.Role))) ModelState.AddModelError("", "You cannot deactivate your own account or change your own role.");
        ModelState.Remove(nameof(m.Password));
        if (!ModelState.IsValid) { m.Id = id; await FillAsync(m); ViewBag.Locked = false; return View(m); }

        var changes = new Dictionary<string, AuditChange>();
        void Track(string f, string? o, string? n) { if (o != n) changes[f] = new AuditChange(o, n); }
        Track("Email", user.Email, m.Email.Trim()); Track("FullName", user.FullName, m.FullName.Trim()); Track("Active", user.IsActive.ToString(), m.IsActive.ToString());
        var oldRole = oldRoles.FirstOrDefault();
        Track("Role", oldRole, m.Role);

        user.UserName = m.Email.Trim(); user.Email = m.Email.Trim(); user.FullName = m.FullName.Trim(); user.EmployeeId = m.EmployeeId; user.Department = m.Department;
        var wasActive = user.IsActive;
        user.IsActive = m.IsActive;
        var res = await _users.UpdateAsync(user);
        if (!res.Succeeded) { foreach (var e in res.Errors) ModelState.AddModelError("", e.Description); m.Id = id; await FillAsync(m); ViewBag.Locked = false; return View(m); }

        if (oldRole != m.Role)
        {
            if (oldRoles.Count > 0) await _users.RemoveFromRolesAsync(user, oldRoles);
            await _users.AddToRoleAsync(user, m.Role);
        }
        if (oldRole != m.Role || wasActive != m.IsActive) await _users.UpdateSecurityStampAsync(user); // forces re-validation of existing sessions

        var current = await _db.UserTeams.Where(t => t.UserId == id).ToListAsync();
        var wanted = m.TeamIds.Distinct().ToHashSet();
        var removed = current.Where(c => !wanted.Contains(c.TeamId)).ToList();
        _db.UserTeams.RemoveRange(removed);
        foreach (var tid in wanted.Where(t => current.All(c => c.TeamId != t))) _db.UserTeams.Add(new UserTeam { UserId = id, TeamId = tid });
        Track("Teams", string.Join(",", current.Select(c => c.TeamId).OrderBy(x => x)), string.Join(",", wanted.OrderBy(x => x)));
        await _db.SaveChangesAsync();

        if (changes.Count > 0)
        {
            var action = changes.ContainsKey("Role") ? "RoleChanged" : (changes.ContainsKey("Active") ? (m.IsActive ? "UserActivated" : "UserDeactivated") : "UserUpdated");
            await _audit.LogAsync(action, "User", user.Id, user.Email, changes);
        }
        TempData.Success("User updated.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Generates a one-time password-reset link the administrator can hand to the user.</summary>
    [HttpPost]
    public async Task<IActionResult> ResetLink(string id)
    {
        var user = await _users.FindByIdAsync(id);
        if (user == null) return NotFound();
        var token = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(await _users.GeneratePasswordResetTokenAsync(user)));
        TempData["ResetLink"] = Url.Action("ResetPassword", "Account", new { email = user.Email, token }, Request.Scheme);
        await _audit.LogAsync("PasswordResetLinkIssued", "User", user.Id, user.Email);
        return RedirectToAction(nameof(Edit), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Unlock(string id)
    {
        var user = await _users.FindByIdAsync(id);
        if (user == null) return NotFound();
        await _users.SetLockoutEndDateAsync(user, null);
        await _users.ResetAccessFailedCountAsync(user);
        await _audit.LogAsync("AccountUnlocked", "User", user.Id, user.Email);
        TempData.Success("Account unlocked.");
        return RedirectToAction(nameof(Edit), new { id });
    }
}
