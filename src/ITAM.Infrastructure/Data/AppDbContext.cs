using System.Linq.Expressions;
using System.Text.Json;
using ITAM.Domain;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

namespace ITAM.Infrastructure.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser>, IDataProtectionKeyContext
{
    private readonly ICurrentUserContext? _current;

    public AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUserContext? current = null) : base(options)
    {
        _current = current;
    }

    public DbSet<Team> Teams => Set<Team>();
    public DbSet<UserTeam> UserTeams => Set<UserTeam>();
    public DbSet<AssetCategory> AssetCategories => Set<AssetCategory>();
    public DbSet<AssetType> AssetTypes => Set<AssetType>();
    public DbSet<Vendor> Vendors => Set<Vendor>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<DataCenter> DataCenters => Set<DataCenter>();
    public DbSet<Rack> Racks => Set<Rack>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<AssetRelationship> AssetRelationships => Set<AssetRelationship>();
    public DbSet<AssetTransfer> AssetTransfers => Set<AssetTransfer>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<CustomFieldDefinition> CustomFieldDefinitions => Set<CustomFieldDefinition>();
    public DbSet<CustomFieldValue> CustomFieldValues => Set<CustomFieldValue>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<FieldVisibilityRule> FieldVisibilityRules => Set<FieldVisibilityRule>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.HasSequence<int>("AssetNumbers").StartsAt(1).IncrementsBy(1);

        b.Entity<ApplicationUser>(e => { e.HasIndex(u => u.IsActive); });

        b.Entity<Team>(e =>
        {
            e.HasIndex(t => t.Code).IsUnique();
            e.HasIndex(t => t.Name);
        });

        b.Entity<UserTeam>(e =>
        {
            e.HasKey(x => new { x.UserId, x.TeamId });
            e.HasOne(x => x.User).WithMany(u => u.Teams).HasForeignKey(x => x.UserId);
            e.HasOne(x => x.Team).WithMany(t => t.Members).HasForeignKey(x => x.TeamId);
        });

        b.Entity<AssetCategory>(e => { e.HasIndex(c => c.Name); });
        b.Entity<AssetType>(e =>
        {
            e.HasOne(t => t.Category).WithMany(c => c.Types).HasForeignKey(t => t.CategoryId);
            e.HasIndex(t => new { t.CategoryId, t.Name });
        });
        b.Entity<Vendor>(e => { e.HasIndex(v => v.Name); });
        b.Entity<Location>(e => { e.HasIndex(l => l.Name); });
        b.Entity<DataCenter>(e => { e.HasOne(d => d.Location).WithMany().HasForeignKey(d => d.LocationId); });
        b.Entity<Rack>(e =>
        {
            e.HasOne(r => r.DataCenter).WithMany(d => d.Racks).HasForeignKey(r => r.DataCenterId);
            e.HasIndex(r => new { r.DataCenterId, r.Name });
        });

        b.Entity<Asset>(e =>
        {
            e.HasOne(a => a.Category).WithMany().HasForeignKey(a => a.CategoryId);
            e.HasOne(a => a.Type).WithMany().HasForeignKey(a => a.TypeId);
            e.HasOne(a => a.Vendor).WithMany().HasForeignKey(a => a.VendorId);
            e.HasOne(a => a.Team).WithMany(t => t.Assets).HasForeignKey(a => a.TeamId);
            e.HasOne(a => a.Location).WithMany().HasForeignKey(a => a.LocationId);
            e.HasOne(a => a.DataCenter).WithMany().HasForeignKey(a => a.DataCenterId);
            e.HasOne(a => a.Rack).WithMany(r => r.Assets).HasForeignKey(a => a.RackId);

            // Only the Asset ID is unique. IP / MAC / serial are intentionally NOT unique (clusters, VIPs, shared NICs).
            e.HasIndex(a => a.AssetId).IsUnique();
            e.HasIndex(a => a.Name);
            e.HasIndex(a => a.Hostname);
            e.HasIndex(a => a.SerialNumber);
            e.HasIndex(a => a.AssetTag);
            e.HasIndex(a => a.MacAddress);
            e.HasIndex(a => a.IPv4Address);
            e.HasIndex(a => a.IPv6Address);
            e.HasIndex(a => a.OwnerName);
            e.HasIndex(a => new { a.TeamId, a.Status });
            e.HasIndex(a => a.CategoryId);
            e.HasIndex(a => a.LocationId);
            e.HasIndex(a => a.DataCenterId);
            e.HasIndex(a => a.RackId);
            e.HasIndex(a => a.WarrantyExpiration);
            e.HasIndex(a => a.Criticality);
        });

        b.Entity<AssetRelationship>(e =>
        {
            e.HasOne(r => r.SourceAsset).WithMany().HasForeignKey(r => r.SourceAssetId);
            e.HasOne(r => r.TargetAsset).WithMany().HasForeignKey(r => r.TargetAssetId);
            e.HasIndex(r => r.SourceAssetId);
            e.HasIndex(r => r.TargetAssetId);
        });

        b.Entity<AssetTransfer>(e =>
        {
            e.HasOne(t => t.Asset).WithMany().HasForeignKey(t => t.AssetId);
            e.HasOne(t => t.FromTeam).WithMany().HasForeignKey(t => t.FromTeamId);
            e.HasOne(t => t.ToTeam).WithMany().HasForeignKey(t => t.ToTeamId);
            e.HasIndex(t => t.AssetId);
        });

        b.Entity<CustomFieldDefinition>(e => { e.HasOne(c => c.Category).WithMany().HasForeignKey(c => c.CategoryId); });
        b.Entity<CustomFieldValue>(e =>
        {
            e.HasOne(v => v.Asset).WithMany(a => a.CustomFieldValues).HasForeignKey(v => v.AssetId);
            e.HasOne(v => v.Definition).WithMany().HasForeignKey(v => v.DefinitionId);
            e.HasIndex(v => new { v.AssetId, v.DefinitionId }).IsUnique();
        });

        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(a => a.TimestampUtc);
            e.HasIndex(a => new { a.EntityType, a.EntityId });
            e.HasIndex(a => a.UserId);
        });

        b.Entity<Notification>(e =>
        {
            e.HasIndex(n => new { n.UserId, n.IsRead });
            e.HasIndex(n => new { n.UserId, n.DedupKey }).IsUnique().HasFilter("[DedupKey] IS NOT NULL");
        });

        // Soft-delete query filter for every BaseEntity.
        foreach (var et in b.Model.GetEntityTypes().Where(t => typeof(BaseEntity).IsAssignableFrom(t.ClrType)).ToList())
        {
            var p = Expression.Parameter(et.ClrType, "e");
            var body = Expression.Equal(Expression.Property(p, nameof(BaseEntity.IsDeleted)), Expression.Constant(false));
            et.SetQueryFilter(Expression.Lambda(body, p));
        }

        // Never cascade-delete business data (history must be preserved).
        foreach (var fk in b.Model.GetEntityTypes()
                     .Where(t => t.ClrType.Namespace == "ITAM.Domain" && t.ClrType != typeof(ApplicationUser))
                     .SelectMany(t => t.GetForeignKeys())
                     .Where(f => f.DeleteBehavior == DeleteBehavior.Cascade || f.DeleteBehavior == DeleteBehavior.ClientCascade))
        {
            fk.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }

    // ---------- Auditing, timestamps, soft delete ----------

    private static readonly HashSet<string> ExcludedAuditProps = new()
    {
        nameof(BaseEntity.ModifiedAtUtc), nameof(BaseEntity.ModifiedBy), nameof(BaseEntity.ConcurrencyStamp),
        nameof(BaseEntity.CreatedAtUtc), nameof(BaseEntity.CreatedBy), nameof(BaseEntity.DeletedAtUtc)
    };

    private sealed class PendingAudit
    {
        public EntityEntry Entry = null!;
        public string Action = "";
        public string? Key;
        public string Label = "";
        public string EntityType = "";
        public Dictionary<string, AuditChange> Changes = new();
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
        => SaveChangesAsync(acceptAllChangesOnSuccess).GetAwaiter().GetResult();

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ChangeTracker.DetectChanges();

        if (ChangeTracker.Entries<AuditLog>().Any(e => e.State == EntityState.Modified || e.State == EntityState.Deleted))
            throw new InvalidOperationException("Audit log entries are immutable.");

        ApplyTimestampsAndSoftDelete();
        var pending = CollectAudit();

        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);

        if (pending.Count > 0)
        {
            var now = DateTime.UtcNow;
            foreach (var p in pending)
            {
                AuditLogs.Add(new AuditLog
                {
                    TimestampUtc = now,
                    UserId = _current?.UserId,
                    UserName = _current?.UserName ?? "system",
                    Action = p.Action,
                    EntityType = p.EntityType,
                    EntityId = p.Key ?? KeyOf(p.Entry),
                    EntityLabel = Trunc(p.Label, 300),
                    Changes = p.Changes.Count == 0 ? null : JsonSerializer.Serialize(p.Changes),
                    IpAddress = _current?.IpAddress
                });
            }
            await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        return result;
    }

    private void ApplyTimestampsAndSoftDelete()
    {
        var now = DateTime.UtcNow;
        var who = _current?.UserName ?? "system";
        foreach (var e in ChangeTracker.Entries<BaseEntity>().ToList())
        {
            switch (e.State)
            {
                case EntityState.Added:
                    e.Entity.CreatedAtUtc = now;
                    e.Entity.CreatedBy ??= who;
                    break;
                case EntityState.Modified:
                    e.Property(x => x.CreatedAtUtc).IsModified = false;
                    e.Property(x => x.CreatedBy).IsModified = false;
                    e.Entity.ModifiedAtUtc = now;
                    e.Entity.ModifiedBy = who;
                    e.Property(x => x.ConcurrencyStamp).CurrentValue = Guid.NewGuid().ToString("N");
                    break;
                case EntityState.Deleted:
                    e.State = EntityState.Modified;
                    e.Entity.IsDeleted = true;
                    e.Entity.DeletedAtUtc = now;
                    e.Entity.ModifiedAtUtc = now;
                    e.Entity.ModifiedBy = who;
                    e.Property(x => x.ConcurrencyStamp).CurrentValue = Guid.NewGuid().ToString("N");
                    break;
            }
        }
    }

    private List<PendingAudit> CollectAudit()
    {
        var list = new List<PendingAudit>();
        var entries = ChangeTracker.Entries().Where(x => x.Entity is IAuditedEntity &&
                     (x.State == EntityState.Added || x.State == EntityState.Modified || x.State == EntityState.Deleted)).ToList();
        foreach (var e in entries)
        {
            var p = new PendingAudit
            {
                Entry = e,
                EntityType = e.Metadata.ClrType.Name,
                Label = ((IAuditedEntity)e.Entity).AuditLabel
            };

            if (e.State == EntityState.Added)
            {
                p.Action = "Create";
                foreach (var prop in e.Properties)
                {
                    if (ExcludedAuditProps.Contains(prop.Metadata.Name)) continue;
                    if (prop.Metadata.IsPrimaryKey() && prop.Metadata.ValueGenerated != ValueGenerated.Never) continue;
                    var c = prop.CurrentValue;
                    if (c == null) continue;
                    if (c is bool bb && !bb) continue;
                    if (c is string s && s.Length == 0) continue;
                    p.Changes[prop.Metadata.Name] = new AuditChange(null, Fmt(c));
                }
            }
            else if (e.State == EntityState.Deleted)
            {
                p.Action = "Delete";
                p.Key = KeyOf(e);
            }
            else
            {
                p.Key = KeyOf(e);
                var hasFlag = e.Metadata.FindProperty(nameof(BaseEntity.IsDeleted)) != null;
                var wasDeleted = hasFlag
                                 && Equals(e.Property(nameof(BaseEntity.IsDeleted)).OriginalValue, false)
                                 && Equals(e.Property(nameof(BaseEntity.IsDeleted)).CurrentValue, true);
                p.Action = wasDeleted ? "Delete" : "Update";
                foreach (var prop in e.Properties)
                {
                    if (!prop.IsModified || ExcludedAuditProps.Contains(prop.Metadata.Name)) continue;
                    if (Equals(prop.OriginalValue, prop.CurrentValue)) continue;
                    p.Changes[prop.Metadata.Name] = new AuditChange(Fmt(prop.OriginalValue), Fmt(prop.CurrentValue));
                }
                if (!wasDeleted && p.Changes.Count == 0) continue;
            }
            list.Add(p);
        }
        return list;
    }

    private static string KeyOf(EntityEntry e) =>
        string.Join("-", e.Properties.Where(x => x.Metadata.IsPrimaryKey()).Select(x => x.CurrentValue ?? x.OriginalValue));

    private static string? Fmt(object? v) => v switch
    {
        null => null,
        DateOnly d => d.ToString("yyyy-MM-dd"),
        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss"),
        _ => Trunc(v.ToString(), 300)
    };

    private static string? Trunc(string? s, int max) => s == null ? null : (s.Length <= max ? s : s.Substring(0, max));
}
