using ITAM.Domain;
using ITAM.Infrastructure;
using ITAM.Infrastructure.Data;
using ITAM.Web.Infrastructure;
using ITAM.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace ITAM.Web.Controllers;

public class TeamsController : AppController
{
    private readonly AppDbContext _db;
    private readonly IAccessService _access;
    private readonly IDashboardService _dashboard;
    private readonly IAuditService _audit;
    private readonly UserManager<ApplicationUser> _users;

    public TeamsController(AppDbContext db, IAccessService access, IDashboardService dashboard, IAuditService audit, UserManager<ApplicationUser> users)
    {
        _db = db; _access = access; _dashboard = dashboard; _audit = audit; _users = users;
    }

    /// <summary>Team directory - lets everyone find which team to contact.</summary>
    public async Task<IActionResult> Index()
    {
        var scope = await _access.GetScopeAsync();
        var teams = await _db.Teams.AsNoTracking().OrderBy(t => t.Name)
            .Select(t => new TeamRow
            {
                Id = t.Id, Name = t.Name, Code = t.Code, Department = t.Department, LeadName = t.LeadName, Email = t.Email, IsActive = t.IsActive,
                Assets = t.Assets.Count(a => a.Status != AssetStatus.Retired), Members = t.Members.Count
            }).ToListAsync();
        ViewBag.CanCreate = scope.IsAdmin;
        ViewBag.Scope = scope;
        return View(teams);
    }

    public async Task<IActionResult> Details(int id)
    {
        var scope = await _access.GetScopeAsync();
        if (!scope.CanView(id)) return NotFound();
        var team = await _db.Teams.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
        if (team == null) return NotFound();
        var vm = new TeamDetailsVm { Team = team, Dashboard = await _dashboard.GetAsync(id), CanManage = scope.CanManageTeam(id) };
        if (scope.SeesFullDetail(id))
        {
            var members = await _db.UserTeams.AsNoTracking().Where(m => m.TeamId == id)
                .Select(m => new { m.UserId, m.User.FullName, m.User.Email, m.User.IsActive }).OrderBy(m => m.FullName).ToListAsync();
            foreach (var m in members)
            {
                var u = await _users.FindByIdAsync(m.UserId);
                var roles = u == null ? new List<string>() : (await _users.GetRolesAsync(u)).ToList();
                vm.Members.Add((m.UserId, m.FullName, m.Email ?? "", string.Join(", ", roles.Select(AppRoles.Display)), m.IsActive));
            }
            if (vm.CanManage)
            {
                var memberIds = members.Select(m => m.UserId).ToList();
                vm.AvailableUsers = await _db.Users.AsNoTracking().Where(u => u.IsActive && !memberIds.Contains(u.Id)).OrderBy(u => u.FullName)
                    .Select(u => new SelectListItem(u.FullName + " (" + u.Email + ")", u.Id)).ToListAsync();
            }
        }
        return View(vm);
    }

    [Authorize(Roles = AppRoles.Admins), HttpGet]
    public IActionResult Create() => View("Edit", new TeamEditVm());

    [Authorize(Roles = AppRoles.Admins), HttpPost]
    public async Task<IActionResult> Create(TeamEditVm m)
    {
        if (await _db.Teams.AnyAsync(t => t.Code == m.Code)) ModelState.AddModelError(nameof(m.Code), "Team code is already in use.");
        if (!ModelState.IsValid) return View("Edit", m);
        var team = new Team { Name = m.Name.Trim(), Code = m.Code.Trim().ToUpperInvariant(), Description = m.Description, Department = m.Department, LeadName = m.LeadName, Email = m.Email, IsActive = m.IsActive };
        _db.Teams.Add(team);
        await _db.SaveChangesAsync();
        TempData.Success("Team created.");
        return RedirectToAction(nameof(Details), new { id = team.Id });
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var scope = await _access.GetScopeAsync();
        if (!scope.CanView(id)) return NotFound();
        if (!scope.CanManageTeam(id)) return Forbid();
        var t = await _db.Teams.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (t == null) return NotFound();
        return View(new TeamEditVm { Id = t.Id, Name = t.Name, Code = t.Code, Description = t.Description, Department = t.Department, LeadName = t.LeadName, Email = t.Email, IsActive = t.IsActive, ConcurrencyStamp = t.ConcurrencyStamp });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, TeamEditVm m)
    {
        var scope = await _access.GetScopeAsync();
        if (!scope.CanView(id)) return NotFound();
        if (!scope.CanManageTeam(id)) return Forbid();
        var t = await _db.Teams.FirstOrDefaultAsync(x => x.Id == id);
        if (t == null) return NotFound();
        if (await _db.Teams.AnyAsync(x => x.Code == m.Code && x.Id != id)) ModelState.AddModelError(nameof(m.Code), "Team code is already in use.");
        if (!ModelState.IsValid) return View(m);

        if (!string.IsNullOrEmpty(m.ConcurrencyStamp)) _db.Entry(t).Property(x => x.ConcurrencyStamp).OriginalValue = m.ConcurrencyStamp;
        t.Name = m.Name.Trim(); t.Description = m.Description; t.Department = m.Department; t.LeadName = m.LeadName; t.Email = m.Email;
        if (scope.IsAdmin) { t.Code = m.Code.Trim().ToUpperInvariant(); t.IsActive = m.IsActive; } // only admins change code / status
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { ModelState.AddModelError("", "The team was changed by someone else. Reload and try again."); return View(m); }
        TempData.Success("Team updated.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = AppRoles.Admins), HttpPost]
    public async Task<IActionResult> SetActive(int id, bool active)
    {
        var t = await _db.Teams.FirstOrDefaultAsync(x => x.Id == id);
        if (t == null) return NotFound();
        t.IsActive = active;
        await _db.SaveChangesAsync();
        TempData.Success(active ? "Team activated." : "Team deactivated. Its assets and history are preserved.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> AddMember(int id, string userId)
    {
        var scope = await _access.GetScopeAsync();
        if (!scope.CanView(id)) return NotFound();
        if (!scope.CanManageTeam(id)) return Forbid();
        var u = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId && x.IsActive);
        if (u == null) { TempData.Error("User not found."); return RedirectToAction(nameof(Details), new { id }); }
        if (!await _db.UserTeams.AnyAsync(x => x.TeamId == id && x.UserId == userId))
        {
            _db.UserTeams.Add(new UserTeam { TeamId = id, UserId = userId });
            await _db.SaveChangesAsync();
            await _audit.LogAsync("MemberAdded", nameof(Team), id.ToString(), $"{u.Email} added to team {id}");
        }
        TempData.Success("Member added.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> RemoveMember(int id, string userId)
    {
        var scope = await _access.GetScopeAsync();
        if (!scope.CanView(id)) return NotFound();
        if (!scope.CanManageTeam(id)) return Forbid();
        var m = await _db.UserTeams.Include(x => x.User).FirstOrDefaultAsync(x => x.TeamId == id && x.UserId == userId);
        if (m != null)
        {
            var email = m.User.Email;
            _db.UserTeams.Remove(m);
            await _db.SaveChangesAsync();
            await _audit.LogAsync("MemberRemoved", nameof(Team), id.ToString(), $"{email} removed from team {id}");
        }
        TempData.Success("Member removed.");
        return RedirectToAction(nameof(Details), new { id });
    }
}

public class TeamRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public string? Department { get; set; }
    public string? LeadName { get; set; }
    public string? Email { get; set; }
    public bool IsActive { get; set; }
    public int Assets { get; set; }
    public int Members { get; set; }
}
