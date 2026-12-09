using System.ComponentModel.DataAnnotations;
using ITAM.Domain;
using ITAM.Infrastructure;
using ITAM.Infrastructure.Data;
using ITAM.Web.Infrastructure;
using ITAM.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace ITAM.Web.Controllers;

public class CustomFieldVm
{
    [Required, StringLength(150)] public string Label { get; set; } = "";
    public CustomFieldType FieldType { get; set; }
    [StringLength(1000)] public string? Options { get; set; }
    public bool IsRequired { get; set; }
    public int? CategoryId { get; set; }
}

public class FieldVisibilityVm { public Dictionary<string, bool> Visible { get; set; } = new(); }

[Authorize(Roles = AppRoles.Admins)]
public class SettingsController : AppController
{
    private readonly ISettingsService _settings;
    private readonly AppDbContext _db;
    private readonly IAuditService _audit;
    private readonly Lookups _lookups;

    public SettingsController(ISettingsService settings, AppDbContext db, IAuditService audit, Lookups lookups)
    {
        _settings = settings; _db = db; _audit = audit; _lookups = lookups;
    }

    // ---------------- organization / asset id / notifications / access

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var s = await _settings.GetAllAsync();
        return View(new SettingsVm
        {
            OrganizationName = s[SettingKeys.OrganizationName], OrganizationShortName = s[SettingKeys.OrganizationShortName], Tagline = s[SettingKeys.Tagline],
            AssetIdPrefix = s[SettingKeys.AssetIdPrefix], AssetIdPadding = int.TryParse(s[SettingKeys.AssetIdPadding], out var p) ? p : 6,
            WarrantyAlertDays = int.TryParse(s[SettingKeys.WarrantyAlertDays], out var w) ? w : 60,
            NotificationsEnabled = s[SettingKeys.NotificationsEnabled] == "true", AllowGlobalDiscovery = s[SettingKeys.AllowGlobalDiscovery] == "true",
            RequiredFields = s[SettingKeys.RequiredFields].Split(',', StringSplitOptions.RemoveEmptyEntries).ToList(),
            HasLogo = s.TryGetValue(SettingKeys.LogoBase64, out var logo) && !string.IsNullOrEmpty(logo)
        });
    }

    [HttpPost]
    public async Task<IActionResult> Index(SettingsVm m, IFormFile? logo, bool removeLogo = false)
    {
        if (!ModelState.IsValid) return View(m);
        var values = new Dictionary<string, string>
        {
            [SettingKeys.OrganizationName] = m.OrganizationName.Trim(),
            [SettingKeys.OrganizationShortName] = (m.OrganizationShortName ?? "").Trim(),
            [SettingKeys.Tagline] = (m.Tagline ?? "").Trim(),
            [SettingKeys.AssetIdPrefix] = (m.AssetIdPrefix ?? "").Trim(),
            [SettingKeys.AssetIdPadding] = m.AssetIdPadding.ToString(),
            [SettingKeys.WarrantyAlertDays] = m.WarrantyAlertDays.ToString(),
            [SettingKeys.NotificationsEnabled] = m.NotificationsEnabled ? "true" : "false",
            [SettingKeys.AllowGlobalDiscovery] = m.AllowGlobalDiscovery ? "true" : "false",
            [SettingKeys.RequiredFields] = string.Join(",", m.RequiredFields.Where(f => AssetFieldCatalog.Optional.Contains(f)).Distinct())
        };
        if (!System.Text.RegularExpressions.Regex.IsMatch(values[SettingKeys.AssetIdPrefix], "^[A-Za-z0-9_-]*$"))
        { ModelState.AddModelError(nameof(m.AssetIdPrefix), "Prefix may contain letters, digits, '-' and '_' only."); return View(m); }

        if (logo != null && logo.Length > 0)
        {
            if (logo.Length > 200 * 1024) { ModelState.AddModelError("", "Logo must be 200 KB or smaller."); return View(m); }
            using var ms = new MemoryStream();
            await logo.CopyToAsync(ms);
            var b = ms.ToArray();
            string? ct = null;
            if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) ct = "image/png";
            else if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) ct = "image/jpeg";
            if (ct == null) { ModelState.AddModelError("", "Logo must be a PNG or JPEG image."); return View(m); }
            values[SettingKeys.LogoBase64] = Convert.ToBase64String(b);
            values[SettingKeys.LogoContentType] = ct;
        }
        else if (removeLogo) { values[SettingKeys.LogoBase64] = ""; values[SettingKeys.LogoContentType] = ""; }

        var before = await _settings.GetAllAsync();
        var changes = new Dictionary<string, AuditChange>();
        foreach (var kv in values.Where(kv => kv.Key != SettingKeys.LogoBase64 && kv.Key != SettingKeys.LogoContentType))
            if (before.TryGetValue(kv.Key, out var old) && old != kv.Value) changes[kv.Key] = new AuditChange(old, kv.Value);
        if (values.ContainsKey(SettingKeys.LogoBase64)) changes["Logo"] = new AuditChange(null, removeLogo ? "removed" : "updated");

        await _settings.SetManyAsync(values);
        if (changes.Count > 0) await _audit.LogAsync("SettingsChanged", "Settings", null, "System settings", changes);
        TempData.Success("Settings saved.");
        return RedirectToAction(nameof(Index));
    }

    [AllowAnonymous]
    public async Task<IActionResult> Logo()
    {
        var b64 = await _settings.GetAsync(SettingKeys.LogoBase64);
        var ct = await _settings.GetAsync(SettingKeys.LogoContentType);
        if (string.IsNullOrEmpty(b64) || (ct != "image/png" && ct != "image/jpeg")) return NotFound();
        Response.Headers.CacheControl = "public,max-age=300";
        return File(Convert.FromBase64String(b64), ct);
    }

    // ---------------- field visibility

    [HttpGet]
    public async Task<IActionResult> FieldVisibility()
    {
        var hidden = await _settings.GetHiddenFieldsAsync();
        return View(new FieldVisibilityVm { Visible = AssetFieldCatalog.Sensitive.ToDictionary(f => f, f => !hidden.Contains(f)) });
    }

    [HttpPost]
    public async Task<IActionResult> FieldVisibility(List<string>? visibleFields)
    {
        visibleFields ??= new List<string>();
        var map = AssetFieldCatalog.Sensitive.ToDictionary(f => f, f => visibleFields.Contains(f));
        var before = await _settings.GetHiddenFieldsAsync();
        await _settings.SetFieldVisibilityAsync(map);
        var changes = map.Where(kv => before.Contains(kv.Key) == kv.Value)
            .ToDictionary(kv => kv.Key, kv => new AuditChange(kv.Value ? "hidden" : "visible", kv.Value ? "visible" : "hidden"));
        if (changes.Count > 0) await _audit.LogAsync("FieldVisibilityChanged", "Settings", null, "Cross-team field visibility", changes);
        TempData.Success("Field visibility saved.");
        return RedirectToAction(nameof(FieldVisibility));
    }

    // ---------------- categories & types

    public async Task<IActionResult> Categories()
    {
        var cats = await _db.AssetCategories.AsNoTracking().Include(c => c.Types).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
        ViewBag.Counts = await _db.Assets.AsNoTracking().GroupBy(a => a.CategoryId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return View(cats);
    }

    [HttpPost]
    public async Task<IActionResult> AddCategory([Required, StringLength(100)] string name, [StringLength(300)] string? description)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(name)) { TempData.Error("Category name is required (max 100 characters)."); return RedirectToAction(nameof(Categories)); }
        if (await _db.AssetCategories.AnyAsync(c => c.Name == name.Trim())) { TempData.Error("A category with that name already exists."); return RedirectToAction(nameof(Categories)); }
        var order = (await _db.AssetCategories.MaxAsync(c => (int?)c.SortOrder) ?? 0) + 1;
        _db.AssetCategories.Add(new AssetCategory { Name = name.Trim(), Description = description, SortOrder = order });
        await _db.SaveChangesAsync();
        TempData.Success("Category added.");
        return RedirectToAction(nameof(Categories));
    }

    [HttpPost]
    public async Task<IActionResult> ToggleCategory(int id)
    {
        var c = await _db.AssetCategories.FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound();
        c.IsActive = !c.IsActive;
        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Categories));
    }

    [HttpPost]
    public async Task<IActionResult> AddType(int categoryId, [Required, StringLength(100)] string name)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(name)) { TempData.Error("Type name is required (max 100 characters)."); return RedirectToAction(nameof(Categories)); }
        if (!await _db.AssetCategories.AnyAsync(c => c.Id == categoryId)) return NotFound();
        if (await _db.AssetTypes.AnyAsync(t => t.CategoryId == categoryId && t.Name == name.Trim())) { TempData.Error("That type already exists."); return RedirectToAction(nameof(Categories)); }
        _db.AssetTypes.Add(new AssetType { CategoryId = categoryId, Name = name.Trim() });
        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Categories));
    }

    [HttpPost]
    public async Task<IActionResult> DeleteType(int id)
    {
        if (await _db.Assets.AnyAsync(a => a.TypeId == id)) { TempData.Error("This type is used by assets and cannot be deleted."); return RedirectToAction(nameof(Categories)); }
        var t = await _db.AssetTypes.FirstOrDefaultAsync(x => x.Id == id);
        if (t != null) { _db.AssetTypes.Remove(t); await _db.SaveChangesAsync(); }
        return RedirectToAction(nameof(Categories));
    }

    // ---------------- custom fields

    public async Task<IActionResult> CustomFields()
    {
        ViewBag.Categories = await _lookups.CategoriesAsync();
        var list = await _db.CustomFieldDefinitions.AsNoTracking().Include(d => d.Category).OrderBy(d => d.SortOrder).ThenBy(d => d.Label).ToListAsync();
        return View(list);
    }

    [HttpPost]
    public async Task<IActionResult> AddCustomField(CustomFieldVm m)
    {
        if (!ModelState.IsValid) { TempData.Error("Label is required."); return RedirectToAction(nameof(CustomFields)); }
        if (m.FieldType == CustomFieldType.Dropdown && string.IsNullOrWhiteSpace(m.Options)) { TempData.Error("Dropdown fields need a comma-separated list of options."); return RedirectToAction(nameof(CustomFields)); }
        var order = (await _db.CustomFieldDefinitions.MaxAsync(d => (int?)d.SortOrder) ?? 0) + 1;
        _db.CustomFieldDefinitions.Add(new CustomFieldDefinition { Label = m.Label.Trim(), FieldType = m.FieldType, Options = m.Options, IsRequired = m.IsRequired, CategoryId = m.CategoryId, SortOrder = order });
        await _db.SaveChangesAsync();
        TempData.Success("Custom field added.");
        return RedirectToAction(nameof(CustomFields));
    }

    [HttpPost]
    public async Task<IActionResult> ToggleCustomField(int id)
    {
        var d = await _db.CustomFieldDefinitions.FirstOrDefaultAsync(x => x.Id == id);
        if (d == null) return NotFound();
        d.IsActive = !d.IsActive;
        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(CustomFields));
    }

    [HttpPost]
    public async Task<IActionResult> DeleteCustomField(int id)
    {
        var d = await _db.CustomFieldDefinitions.FirstOrDefaultAsync(x => x.Id == id);
        if (d != null) { _db.CustomFieldDefinitions.Remove(d); await _db.SaveChangesAsync(); TempData.Success("Custom field removed (stored values are preserved)."); }
        return RedirectToAction(nameof(CustomFields));
    }

    // ---------------- vendors

    public async Task<IActionResult> Vendors()
    {
        ViewBag.Counts = await _db.Assets.AsNoTracking().Where(a => a.VendorId != null).GroupBy(a => a.VendorId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return View(await _db.Vendors.AsNoTracking().OrderBy(v => v.Name).ToListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> AddVendor([Required, StringLength(150)] string name, [StringLength(300)] string? website)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(name)) { TempData.Error("Vendor name is required."); return RedirectToAction(nameof(Vendors)); }
        if (await _db.Vendors.AnyAsync(v => v.Name == name.Trim())) { TempData.Error("That vendor already exists."); return RedirectToAction(nameof(Vendors)); }
        _db.Vendors.Add(new Vendor { Name = name.Trim(), Website = website });
        await _db.SaveChangesAsync();
        TempData.Success("Vendor added.");
        return RedirectToAction(nameof(Vendors));
    }

    [HttpPost]
    public async Task<IActionResult> DeleteVendor(int id)
    {
        if (await _db.Assets.AnyAsync(a => a.VendorId == id)) { TempData.Error("This vendor is used by assets and cannot be deleted."); return RedirectToAction(nameof(Vendors)); }
        var v = await _db.Vendors.FirstOrDefaultAsync(x => x.Id == id);
        if (v != null) { _db.Vendors.Remove(v); await _db.SaveChangesAsync(); }
        return RedirectToAction(nameof(Vendors));
    }
}
