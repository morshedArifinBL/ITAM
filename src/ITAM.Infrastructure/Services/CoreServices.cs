using System.Net;
using System.Net.Mail;
using System.Text.Json;
using ITAM.Domain;
using ITAM.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ITAM.Infrastructure.Services;

public sealed class SettingsService : ISettingsService
{
    private const string CacheKey = "itam.settings";
    private const string HiddenKey = "itam.hiddenfields";
    private readonly AppDbContext _db;
    private readonly IMemoryCache _cache;

    public SettingsService(AppDbContext db, IMemoryCache cache) { _db = db; _cache = cache; }

    public async Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken ct = default)
    {
        if (_cache.TryGetValue(CacheKey, out Dictionary<string, string>? cached) && cached != null) return cached;
        var merged = new Dictionary<string, string>(SettingKeys.Defaults);
        var rows = await _db.SystemSettings.AsNoTracking().ToListAsync(ct);
        foreach (var r in rows) merged[r.Key] = r.Value;
        _cache.Set(CacheKey, merged, TimeSpan.FromSeconds(60));
        return merged;
    }

    public async Task<string> GetAsync(string key, string defaultValue = "", CancellationToken ct = default)
    {
        var all = await GetAllAsync(ct);
        return all.TryGetValue(key, out var v) ? v : defaultValue;
    }

    public async Task<bool> GetBoolAsync(string key, bool defaultValue, CancellationToken ct = default)
    {
        var v = await GetAsync(key, defaultValue.ToString(), ct);
        return bool.TryParse(v, out var b) ? b : defaultValue;
    }

    public async Task<int> GetIntAsync(string key, int defaultValue, CancellationToken ct = default)
    {
        var v = await GetAsync(key, defaultValue.ToString(), ct);
        return int.TryParse(v, out var i) ? i : defaultValue;
    }

    public async Task SetManyAsync(IDictionary<string, string> values, CancellationToken ct = default)
    {
        var keys = values.Keys.ToList();
        var existing = await _db.SystemSettings.Where(s => keys.Contains(s.Key)).ToListAsync(ct);
        foreach (var kv in values)
        {
            var row = existing.FirstOrDefault(e => e.Key == kv.Key);
            if (row == null) _db.SystemSettings.Add(new SystemSetting { Key = kv.Key, Value = kv.Value });
            else row.Value = kv.Value;
        }
        await _db.SaveChangesAsync(ct);
        _cache.Remove(CacheKey);
    }

    public async Task<HashSet<string>> GetHiddenFieldsAsync(CancellationToken ct = default)
    {
        if (_cache.TryGetValue(HiddenKey, out HashSet<string>? cached) && cached != null) return cached;
        var list = await _db.FieldVisibilityRules.AsNoTracking().Where(r => !r.VisibleToCrossTeam).Select(r => r.FieldName).ToListAsync(ct);
        var set = new HashSet<string>(list);
        _cache.Set(HiddenKey, set, TimeSpan.FromSeconds(60));
        return set;
    }

    public async Task SetFieldVisibilityAsync(IDictionary<string, bool> visibleToCrossTeam, CancellationToken ct = default)
    {
        var rules = await _db.FieldVisibilityRules.ToListAsync(ct);
        foreach (var kv in visibleToCrossTeam)
        {
            if (!AssetFieldCatalog.Sensitive.Contains(kv.Key)) continue;
            var r = rules.FirstOrDefault(x => x.FieldName == kv.Key);
            if (r == null) _db.FieldVisibilityRules.Add(new FieldVisibilityRule { FieldName = kv.Key, VisibleToCrossTeam = kv.Value });
            else r.VisibleToCrossTeam = kv.Value;
        }
        await _db.SaveChangesAsync(ct);
        _cache.Remove(HiddenKey);
    }
}

public sealed class AccessService : IAccessService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly ISettingsService _settings;
    private AccessScope? _scope;

    public AccessService(AppDbContext db, ICurrentUserContext user, ISettingsService settings)
    {
        _db = db; _user = user; _settings = settings;
    }

    public async Task<AccessScope> GetScopeAsync(CancellationToken ct = default)
    {
        if (_scope != null) return _scope;
        var teamIds = new HashSet<int>();
        var userId = _user.UserId;
        if (!string.IsNullOrEmpty(userId))
        {
            var ids = await _db.UserTeams.AsNoTracking().Where(ut => ut.UserId == userId).Select(ut => ut.TeamId).ToListAsync(ct);
            teamIds = new HashSet<int>(ids);
        }
        var allowGlobal = await _settings.GetBoolAsync(SettingKeys.AllowGlobalDiscovery, false, ct);
        _scope = new AccessScope(userId ?? "", _user.UserName ?? "", new HashSet<string>(_user.Roles), teamIds, allowGlobal);
        return _scope;
    }
}

public sealed class AuditService : IAuditService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _user;

    public AuditService(AppDbContext db, ICurrentUserContext user) { _db = db; _user = user; }

    public async Task LogAsync(string action, string entityType, string? entityId, string? label, object? changes = null,
        string? userId = null, string? userName = null, CancellationToken ct = default)
    {
        string? json = changes switch
        {
            null => null,
            string s => s,
            _ => JsonSerializer.Serialize(changes)
        };
        _db.AuditLogs.Add(new AuditLog
        {
            TimestampUtc = DateTime.UtcNow,
            UserId = userId ?? _user.UserId,
            UserName = userName ?? _user.UserName ?? "anonymous",
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            EntityLabel = label != null && label.Length > 300 ? label[..300] : label,
            Changes = json,
            IpAddress = _user.IpAddress
        });
        await _db.SaveChangesAsync(ct);
    }
}

public sealed class NotificationService : INotificationService
{
    private readonly AppDbContext _db;
    private readonly ISettingsService _settings;

    public NotificationService(AppDbContext db, ISettingsService settings) { _db = db; _settings = settings; }

    public async Task NotifyUsersAsync(IEnumerable<string> userIds, string title, string? message, string? link,
        NotificationType type, string? dedupKey = null, CancellationToken ct = default)
    {
        var enabled = await _settings.GetBoolAsync(SettingKeys.NotificationsEnabled, true, ct);
        if (!enabled && type != NotificationType.Security) return;
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0) return;
        var users = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.IsActive)
            .Select(u => new { u.Id, u.NotifyWarranty, u.NotifyTransfers }).ToListAsync(ct);
        foreach (var u in users)
        {
            if (type == NotificationType.Warranty && !u.NotifyWarranty) continue;
            if (type == NotificationType.Transfer && !u.NotifyTransfers) continue;
            if (dedupKey != null && await _db.Notifications.AnyAsync(n => n.UserId == u.Id && n.DedupKey == dedupKey, ct)) continue;
            _db.Notifications.Add(new Notification { UserId = u.Id, Title = title, Message = message, Link = link, Type = type, DedupKey = dedupKey });
        }
        await _db.SaveChangesAsync(ct);
    }

    public async Task NotifyTeamAsync(int teamId, string title, string? message, string? link, NotificationType type,
        string? dedupKey = null, CancellationToken ct = default)
    {
        var ids = await _db.UserTeams.AsNoTracking().Where(ut => ut.TeamId == teamId).Select(ut => ut.UserId).ToListAsync(ct);
        await NotifyUsersAsync(ids, title, message, link, type, dedupKey, ct);
    }

    /// <summary>Creates warranty-expiry and maintenance-due notifications for team members (de-duplicated).</summary>
    public async Task<int> RunWarrantyCheckAsync(CancellationToken ct = default)
    {
        if (!await _settings.GetBoolAsync(SettingKeys.NotificationsEnabled, true, ct)) return 0;
        var days = await _settings.GetIntAsync(SettingKeys.WarrantyAlertDays, 60, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var limit = today.AddDays(days);
        var maintLimit = today.AddDays(7);

        var assets = await _db.Assets.AsNoTracking()
            .Where(a => a.Status != AssetStatus.Retired &&
                        ((a.WarrantyExpiration != null && a.WarrantyExpiration <= limit) ||
                         (a.NextMaintenanceDate != null && a.NextMaintenanceDate <= maintLimit)))
            .OrderBy(a => a.WarrantyExpiration)
            .Take(1000)
            .Select(a => new { a.Id, a.AssetId, a.Name, a.TeamId, a.WarrantyExpiration, a.NextMaintenanceDate })
            .ToListAsync(ct);
        if (assets.Count == 0) return 0;

        var teamIds = assets.Select(a => a.TeamId).Distinct().ToList();
        var members = await _db.UserTeams.AsNoTracking()
            .Where(ut => teamIds.Contains(ut.TeamId) && ut.User.IsActive)
            .Select(ut => new { ut.TeamId, ut.UserId, ut.User.NotifyWarranty }).ToListAsync(ct);
        var existing = new HashSet<string>(await _db.Notifications.AsNoTracking()
            .Where(n => n.DedupKey != null && (n.DedupKey.StartsWith("warranty:") || n.DedupKey.StartsWith("maint:")))
            .Select(n => n.UserId + "|" + n.DedupKey).ToListAsync(ct));

        var created = 0;
        foreach (var a in assets)
        {
            foreach (var m in members.Where(x => x.TeamId == a.TeamId && x.NotifyWarranty))
            {
                if (a.WarrantyExpiration != null && a.WarrantyExpiration <= limit)
                {
                    var key = $"warranty:{a.Id}:{a.WarrantyExpiration:yyyyMMdd}";
                    if (existing.Add(m.UserId + "|" + key))
                    {
                        var expired = a.WarrantyExpiration < today;
                        _db.Notifications.Add(new Notification
                        {
                            UserId = m.UserId, Type = NotificationType.Warranty, DedupKey = key,
                            Title = expired ? $"Warranty expired: {a.AssetId}" : $"Warranty expiring: {a.AssetId}",
                            Message = $"{a.Name} - warranty {(expired ? "expired" : "ends")} {a.WarrantyExpiration:yyyy-MM-dd}.",
                            Link = $"/Assets/Details/{a.Id}"
                        });
                        created++;
                    }
                }
                if (a.NextMaintenanceDate != null && a.NextMaintenanceDate <= maintLimit)
                {
                    var key = $"maint:{a.Id}:{a.NextMaintenanceDate:yyyyMMdd}";
                    if (existing.Add(m.UserId + "|" + key))
                    {
                        _db.Notifications.Add(new Notification
                        {
                            UserId = m.UserId, Type = NotificationType.Maintenance, DedupKey = key,
                            Title = $"Maintenance due: {a.AssetId}",
                            Message = $"{a.Name} - maintenance due {a.NextMaintenanceDate:yyyy-MM-dd}.",
                            Link = $"/Assets/Details/{a.Id}"
                        });
                        created++;
                    }
                }
            }
        }
        if (created > 0) await _db.SaveChangesAsync(ct);
        return created;
    }
}

/// <summary>Runs the warranty / maintenance notification check once a day while the app is alive.</summary>
public sealed class WarrantyMonitorService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<WarrantyMonitorService> _log;

    public WarrantyMonitorService(IServiceScopeFactory scopes, ILogger<WarrantyMonitorService> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<INotificationService>();
                var n = await svc.RunWarrantyCheckAsync(stoppingToken);
                if (n > 0) _log.LogInformation("Warranty monitor created {Count} notifications", n);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { _log.LogError(ex, "Warranty monitor failed"); }
            try { await Task.Delay(TimeSpan.FromHours(24), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}

public sealed class AssetIdGenerator : IAssetIdGenerator
{
    private readonly AppDbContext _db;
    private readonly ISettingsService _settings;

    public AssetIdGenerator(AppDbContext db, ISettingsService settings) { _db = db; _settings = settings; }

    public async Task<string> NextAsync(CancellationToken ct = default)
    {
        var prefix = (await _settings.GetAsync(SettingKeys.AssetIdPrefix, "AST-", ct)).Trim();
        var pad = Math.Clamp(await _settings.GetIntAsync(SettingKeys.AssetIdPadding, 6, ct), 1, 12);
        long n;
        if (_db.Database.IsSqlServer())
        {
            await _db.Database.OpenConnectionAsync(ct);
            try
            {
                using var cmd = _db.Database.GetDbConnection().CreateCommand();
                cmd.CommandText = "SELECT NEXT VALUE FOR dbo.AssetNumbers";
                n = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
            }
            finally { await _db.Database.CloseConnectionAsync(); }
        }
        else
        {
            n = await _db.Assets.IgnoreQueryFilters().CountAsync(ct) + 1;
            while (await _db.Assets.IgnoreQueryFilters().AnyAsync(a => a.AssetId == prefix + n.ToString().PadLeft(pad, '0'), ct)) n++;
        }
        return prefix + n.ToString().PadLeft(pad, '0');
    }
}

public sealed class SmtpEmailSender : IAppEmailSender
{
    private readonly IConfiguration _cfg;
    private readonly ILogger<SmtpEmailSender> _log;

    public SmtpEmailSender(IConfiguration cfg, ILogger<SmtpEmailSender> log) { _cfg = cfg; _log = log; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_cfg["Email:Host"]);

    public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
    {
        if (!IsConfigured) { _log.LogWarning("Email not configured; message to {To} with subject '{Subject}' not sent.", to, subject); return; }
        using var client = new SmtpClient(_cfg["Email:Host"], _cfg.GetValue("Email:Port", 587))
        {
            EnableSsl = _cfg.GetValue("Email:EnableSsl", true)
        };
        var user = _cfg["Email:User"];
        if (!string.IsNullOrEmpty(user)) client.Credentials = new NetworkCredential(user, _cfg["Email:Password"]);
        var from = _cfg["Email:From"] ?? user ?? "noreply@localhost";
        using var msg = new MailMessage(from, to, subject, htmlBody) { IsBodyHtml = true };
        await client.SendMailAsync(msg, ct);
    }
}
