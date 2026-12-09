using System.ComponentModel.DataAnnotations;
using ITAM.Domain;
using ITAM.Infrastructure;
using ITAM.Infrastructure.Data;
using ITAM.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace ITAM.Web.Controllers;

public class LocationVm
{
    public int? Id { get; set; }
    [Required, StringLength(150)] public string Name { get; set; } = "";
    [StringLength(100)] public string? Building { get; set; }
    [StringLength(300)] public string? Address { get; set; }
    [StringLength(100)] public string? City { get; set; }
    [StringLength(100)] public string? Country { get; set; }
    [StringLength(500)] public string? Notes { get; set; }
}

public class DataCenterVm
{
    public int? Id { get; set; }
    [Required, StringLength(150)] public string Name { get; set; } = "";
    [StringLength(20)] public string? Code { get; set; }
    [Display(Name = "Location")] public int? LocationId { get; set; }
    [StringLength(300)] public string? Address { get; set; }
    [StringLength(20)] public string? Tier { get; set; }
    [StringLength(500)] public string? Notes { get; set; }
    public List<SelectListItem> Locations { get; set; } = new();
}

public class RackVm
{
    public int? Id { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Select a data center."), Display(Name = "Data center")] public int DataCenterId { get; set; }
    [Required, StringLength(100)] public string Name { get; set; } = "";
    [StringLength(30), Display(Name = "Rack number")] public string? RackNumber { get; set; }
    [StringLength(50)] public string? Row { get; set; }
    [Range(1, 60), Display(Name = "Total rack units (U)")] public int TotalUnits { get; set; } = 42;
    [StringLength(500)] public string? Notes { get; set; }
    public List<SelectListItem> DataCenters { get; set; } = new();
}

public class RackRow { public int Id { get; set; } public string DataCenter { get; set; } = ""; public string Name { get; set; } = ""; public string? RackNumber { get; set; } public int TotalUnits { get; set; } public int UsedUnits { get; set; } public int AssetCount { get; set; } }
public class DataCenterRow { public int Id { get; set; } public string Name { get; set; } = ""; public string? Code { get; set; } public string? Tier { get; set; } public string? Location { get; set; } public int Racks { get; set; } public int Assets { get; set; } }
public class LocationRow { public int Id { get; set; } public string Name { get; set; } = ""; public string? Building { get; set; } public string? City { get; set; } public string? Country { get; set; } public int Assets { get; set; } }

public class RackSlot { public int Position { get; set; } public int Size { get; set; } public int? AssetDbId { get; set; } public string Label { get; set; } = ""; public string? Team { get; set; } public bool CanOpen { get; set; } }
public class RackDetailsVm { public Rack Rack { get; set; } = null!; public string DataCenterName { get; set; } = ""; public List<RackSlot> Slots { get; set; } = new(); public int Used { get; set; } public List<string> Unplaced { get; set; } = new(); }

/// <summary>Locations, data centers and racks. Everyone can browse; administrators maintain them.</summary>
public class FacilitiesController : AppController
{
    private readonly AppDbContext _db;
    private readonly IAccessService _access;
    private readonly Lookups _lookups;

    public FacilitiesController(AppDbContext db, IAccessService access, Lookups lookups) { _db = db; _access = access; _lookups = lookups; }

    // ---------------- locations
    public async Task<IActionResult> Locations()
    {
        var rows = await _db.Locations.AsNoTracking().OrderBy(l => l.Name).ThenBy(l => l.Building)
            .Select(l => new LocationRow { Id = l.Id, Name = l.Name, Building = l.Building, City = l.City, Country = l.Country, Assets = _db.Assets.Count(a => a.LocationId == l.Id) }).ToListAsync();
        return View(rows);
    }

    [Authorize(Roles = AppRoles.Admins), HttpGet]
    public async Task<IActionResult> EditLocation(int? id)
    {
        if (id == null) return View(new LocationVm());
        var l = await _db.Locations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (l == null) return NotFound();
        return View(new LocationVm { Id = l.Id, Name = l.Name, Building = l.Building, Address = l.Address, City = l.City, Country = l.Country, Notes = l.Notes });
    }

    [Authorize(Roles = AppRoles.Admins), HttpPost]
    public async Task<IActionResult> EditLocation(LocationVm m)
    {
        if (!ModelState.IsValid) return View(m);
        Location? l;
        if (m.Id == null) { l = new Location(); _db.Locations.Add(l); }
        else { l = await _db.Locations.FirstOrDefaultAsync(x => x.Id == m.Id); if (l == null) return NotFound(); }
        l.Name = m.Name.Trim(); l.Building = m.Building; l.Address = m.Address; l.City = m.City; l.Country = m.Country; l.Notes = m.Notes;
        await _db.SaveChangesAsync();
        TempData.Success("Location saved.");
        return RedirectToAction(nameof(Locations));
    }

    [Authorize(Roles = AppRoles.Admins), HttpPost]
    public async Task<IActionResult> DeleteLocation(int id)
    {
        if (await _db.Assets.AnyAsync(a => a.LocationId == id) || await _db.DataCenters.AnyAsync(d => d.LocationId == id))
        { TempData.Error("This location is in use by assets or data centers and cannot be deleted."); return RedirectToAction(nameof(Locations)); }
        var l = await _db.Locations.FirstOrDefaultAsync(x => x.Id == id);
        if (l != null) { _db.Locations.Remove(l); await _db.SaveChangesAsync(); TempData.Success("Location deleted."); }
        return RedirectToAction(nameof(Locations));
    }

    // ---------------- data centers
    public async Task<IActionResult> DataCenters()
    {
        var rows = await _db.DataCenters.AsNoTracking().OrderBy(d => d.Name)
            .Select(d => new DataCenterRow
            {
                Id = d.Id, Name = d.Name, Code = d.Code, Tier = d.Tier, Location = d.Location != null ? d.Location.Name : null,
                Racks = d.Racks.Count(r => !r.IsDeleted), Assets = _db.Assets.Count(a => a.DataCenterId == d.Id)
            }).ToListAsync();
        return View(rows);
    }

    [Authorize(Roles = AppRoles.Admins), HttpGet]
    public async Task<IActionResult> EditDataCenter(int? id)
    {
        var vm = new DataCenterVm { Locations = await _lookups.LocationsAsync() };
        if (id == null) return View(vm);
        var d = await _db.DataCenters.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (d == null) return NotFound();
        vm.Id = d.Id; vm.Name = d.Name; vm.Code = d.Code; vm.LocationId = d.LocationId; vm.Address = d.Address; vm.Tier = d.Tier; vm.Notes = d.Notes;
        return View(vm);
    }

    [Authorize(Roles = AppRoles.Admins), HttpPost]
    public async Task<IActionResult> EditDataCenter(DataCenterVm m)
    {
        if (!ModelState.IsValid) { m.Locations = await _lookups.LocationsAsync(); return View(m); }
        DataCenter? d;
        if (m.Id == null) { d = new DataCenter(); _db.DataCenters.Add(d); }
        else { d = await _db.DataCenters.FirstOrDefaultAsync(x => x.Id == m.Id); if (d == null) return NotFound(); }
        d.Name = m.Name.Trim(); d.Code = m.Code; d.LocationId = m.LocationId; d.Address = m.Address; d.Tier = m.Tier; d.Notes = m.Notes;
        await _db.SaveChangesAsync();
        TempData.Success("Data center saved.");
        return RedirectToAction(nameof(DataCenters));
    }

    [Authorize(Roles = AppRoles.Admins), HttpPost]
    public async Task<IActionResult> DeleteDataCenter(int id)
    {
        if (await _db.Racks.AnyAsync(r => r.DataCenterId == id) || await _db.Assets.AnyAsync(a => a.DataCenterId == id))
        { TempData.Error("This data center still has racks or assets and cannot be deleted."); return RedirectToAction(nameof(DataCenters)); }
        var d = await _db.DataCenters.FirstOrDefaultAsync(x => x.Id == id);
        if (d != null) { _db.DataCenters.Remove(d); await _db.SaveChangesAsync(); TempData.Success("Data center deleted."); }
        return RedirectToAction(nameof(DataCenters));
    }

    // ---------------- racks
    public async Task<IActionResult> Racks(int? dataCenterId)
    {
        var q = _db.Racks.AsNoTracking().AsQueryable();
        if (dataCenterId != null) q = q.Where(r => r.DataCenterId == dataCenterId);
        var racks = await q.OrderBy(r => r.DataCenter.Name).ThenBy(r => r.Name).Select(r => new
        {
            r.Id, DataCenter = r.DataCenter.Name, r.Name, r.RackNumber, r.TotalUnits
        }).ToListAsync();
        var usage = await _db.Assets.AsNoTracking().Where(a => a.RackId != null && a.Status != AssetStatus.Retired)
            .GroupBy(a => a.RackId!.Value).Select(g => new { RackId = g.Key, Count = g.Count(), Units = g.Sum(a => a.RackUnitPosition != null ? (a.RackUnitSize ?? 1) : 0) }).ToListAsync();
        var rows = racks.Select(r =>
        {
            var u = usage.FirstOrDefault(x => x.RackId == r.Id);
            return new RackRow { Id = r.Id, DataCenter = r.DataCenter, Name = r.Name, RackNumber = r.RackNumber, TotalUnits = r.TotalUnits, UsedUnits = u?.Units ?? 0, AssetCount = u?.Count ?? 0 };
        }).ToList();
        ViewBag.DataCenters = await _lookups.DataCentersAsync();
        ViewBag.Selected = dataCenterId;
        return View(rows);
    }

    public async Task<IActionResult> RackDetails(int id)
    {
        var scope = await _access.GetScopeAsync();
        var rack = await _db.Racks.AsNoTracking().Include(r => r.DataCenter).FirstOrDefaultAsync(r => r.Id == id);
        if (rack == null) return NotFound();
        var items = await _db.Assets.AsNoTracking().Where(a => a.RackId == id && a.Status != AssetStatus.Retired)
            .Select(a => new { a.Id, a.AssetId, a.Name, a.TeamId, Team = a.Team.Code, a.RackUnitPosition, a.RackUnitSize }).ToListAsync();
        var vm = new RackDetailsVm { Rack = rack, DataCenterName = rack.DataCenter.Name };
        foreach (var a in items)
        {
            var canOpen = scope.CanView(a.TeamId);
            if (a.RackUnitPosition == null) { vm.Unplaced.Add(canOpen ? $"{a.AssetId} {a.Name}" : $"Asset of {a.Team}"); continue; }
            var size = a.RackUnitSize ?? 1;
            vm.Used += size;
            vm.Slots.Add(new RackSlot { Position = a.RackUnitPosition.Value, Size = size, AssetDbId = canOpen ? a.Id : null, Label = canOpen ? $"{a.AssetId} - {a.Name}" : "Occupied", Team = a.Team, CanOpen = canOpen });
        }
        vm.Slots = vm.Slots.OrderByDescending(s => s.Position).ToList();
        return View(vm);
    }

    [Authorize(Roles = AppRoles.Admins), HttpGet]
    public async Task<IActionResult> EditRack(int? id, int? dataCenterId)
    {
        var vm = new RackVm { DataCenters = await _lookups.DataCentersAsync(), DataCenterId = dataCenterId ?? 0 };
        if (id == null) return View(vm);
        var r = await _db.Racks.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (r == null) return NotFound();
        vm.Id = r.Id; vm.DataCenterId = r.DataCenterId; vm.Name = r.Name; vm.RackNumber = r.RackNumber; vm.Row = r.Row; vm.TotalUnits = r.TotalUnits; vm.Notes = r.Notes;
        return View(vm);
    }

    [Authorize(Roles = AppRoles.Admins), HttpPost]
    public async Task<IActionResult> EditRack(RackVm m)
    {
        if (m.Id != null && ModelState.IsValid)
        {
            var maxUsed = await _db.Assets.Where(a => a.RackId == m.Id && a.Status != AssetStatus.Retired && a.RackUnitPosition != null)
                .Select(a => (int?)(a.RackUnitPosition + (a.RackUnitSize ?? 1) - 1)).MaxAsync() ?? 0;
            if (m.TotalUnits < maxUsed) ModelState.AddModelError(nameof(m.TotalUnits), $"Assets already occupy up to U{maxUsed}; capacity cannot be lower.");
        }
        if (!ModelState.IsValid) { m.DataCenters = await _lookups.DataCentersAsync(); return View(m); }
        Rack? r;
        if (m.Id == null) { r = new Rack(); _db.Racks.Add(r); }
        else { r = await _db.Racks.FirstOrDefaultAsync(x => x.Id == m.Id); if (r == null) return NotFound(); }
        if (m.Id != null && r.DataCenterId != m.DataCenterId && await _db.Assets.AnyAsync(a => a.RackId == r.Id))
        { ModelState.AddModelError(nameof(m.DataCenterId), "A rack that holds assets cannot be moved to another data center."); m.DataCenters = await _lookups.DataCentersAsync(); return View(m); }
        r.DataCenterId = m.DataCenterId; r.Name = m.Name.Trim(); r.RackNumber = m.RackNumber; r.Row = m.Row; r.TotalUnits = m.TotalUnits; r.Notes = m.Notes;
        await _db.SaveChangesAsync();
        TempData.Success("Rack saved.");
        return RedirectToAction(nameof(Racks), new { dataCenterId = r.DataCenterId });
    }

    [Authorize(Roles = AppRoles.Admins), HttpPost]
    public async Task<IActionResult> DeleteRack(int id)
    {
        if (await _db.Assets.AnyAsync(a => a.RackId == id))
        { TempData.Error("This rack still has assets and cannot be deleted."); return RedirectToAction(nameof(Racks)); }
        var r = await _db.Racks.FirstOrDefaultAsync(x => x.Id == id);
        if (r != null) { _db.Racks.Remove(r); await _db.SaveChangesAsync(); TempData.Success("Rack deleted."); }
        return RedirectToAction(nameof(Racks));
    }
}
