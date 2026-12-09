using System.Linq.Expressions;
using System.Text.Json;
using System.Text.RegularExpressions;
using ITAM.Domain;
using ITAM.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ITAM.Infrastructure.Services;

public sealed class AssetService : IAssetService
{
    private readonly AppDbContext _db;
    private readonly IAccessService _access;
    private readonly ISettingsService _settings;
    private readonly IAssetIdGenerator _ids;
    private readonly IAuditService _audit;
    private readonly INotificationService _notify;
    private readonly ICurrentUserContext _user;

    public AssetService(AppDbContext db, IAccessService access, ISettingsService settings, IAssetIdGenerator ids,
        IAuditService audit, INotificationService notify, ICurrentUserContext user)
    {
        _db = db; _access = access; _settings = settings; _ids = ids; _audit = audit; _notify = notify; _user = user;
    }

    // ------------------------------------------------------------------ search

    private static readonly Dictionary<string, Expression<Func<Asset, string?>>> Selectors = new()
    {
        ["AssetId"] = a => a.AssetId,
        ["Name"] = a => a.Name,
        ["AssetTag"] = a => a.AssetTag,
        ["ModelNumber"] = a => a.ModelNumber,
        ["Category"] = a => a.Category.Name,
        ["Type"] = a => a.Type!.Name,
        ["Vendor"] = a => a.Vendor!.Name,
        ["Team"] = a => a.Team.Name,
        ["TeamCode"] = a => a.Team.Code,
        ["Location"] = a => a.Location!.Name,
        ["Building"] = a => a.Location!.Building,
        ["Floor"] = a => a.Floor,
        ["Room"] = a => a.Room,
        ["DataCenter"] = a => a.DataCenter!.Name,
        ["Rack"] = a => a.Rack!.Name,
        ["RackNumber"] = a => a.Rack!.RackNumber,
        // fields whose cross-team visibility is configurable
        ["Hostname"] = a => a.Hostname,
        ["SerialNumber"] = a => a.SerialNumber,
        ["MacAddress"] = a => a.MacAddress,
        ["IPv4Address"] = a => a.IPv4Address,
        ["IPv6Address"] = a => a.IPv6Address,
        ["OwnerName"] = a => a.OwnerName,
        ["EmployeeId"] = a => a.EmployeeId,
        ["ResponsibleContact"] = a => a.ResponsibleContact,
        ["OsFirmwareVersion"] = a => a.OsFirmwareVersion,
        ["Supplier"] = a => a.Supplier,
    };

    private sealed class StrBox { public string Value { get; set; } = ""; }

    private sealed class ParamReplacer : ExpressionVisitor
    {
        private readonly ParameterExpression _from, _to;
        public ParamReplacer(ParameterExpression from, ParameterExpression to) { _from = from; _to = to; }
        protected override Expression VisitParameter(ParameterExpression node) => node == _from ? _to : base.VisitParameter(node);
    }

    private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");

    private static string? MacAlternative(string term)
    {
        if (!Regex.IsMatch(term, "^[0-9A-Fa-f:.\\-]+$")) return null;
        var hex = Regex.Replace(term, "[^0-9A-Fa-f]", "");
        if (hex.Length < 2) return null;
        var parts = Enumerable.Range(0, (hex.Length + 1) / 2).Select(i => hex.Substring(i * 2, Math.Min(2, hex.Length - i * 2)));
        return Esc(string.Join(":", parts).ToUpperInvariant());
    }

    private static Expression<Func<Asset, bool>>? BuildPredicate(string term, IEnumerable<string> fields)
    {
        var param = Expression.Parameter(typeof(Asset), "a");
        var like = typeof(DbFunctionsExtensions).GetMethod(nameof(DbFunctionsExtensions.Like),
            new[] { typeof(DbFunctions), typeof(string), typeof(string), typeof(string) })!;
        var macAlt = MacAlternative(term);
        Expression? body = null;
        foreach (var f in fields)
        {
            if (!Selectors.TryGetValue(f, out var sel)) continue;
            var member = new ParamReplacer(sel.Parameters[0], param).Visit(sel.Body);
            var patterns = new List<string> { "%" + Esc(term) + "%" };
            if (f == "MacAddress" && macAlt != null) patterns.Add("%" + macAlt + "%");
            foreach (var pat in patterns)
            {
                var patExpr = Expression.Property(Expression.Constant(new StrBox { Value = pat }), nameof(StrBox.Value));
                var call = Expression.Call(null, like, Expression.Constant(EF.Functions, typeof(DbFunctions)), member, patExpr, Expression.Constant("\\"));
                body = body == null ? call : Expression.OrElse(body, call);
            }
        }
        return body == null ? null : Expression.Lambda<Func<Asset, bool>>(body, param);
    }

    private static Expression<Func<Asset, bool>> Combine(Expression<Func<Asset, bool>> l, Expression<Func<Asset, bool>> r, bool and)
    {
        var p = Expression.Parameter(typeof(Asset), "a");
        var lb = new ParamReplacer(l.Parameters[0], p).Visit(l.Body)!;
        var rb = new ParamReplacer(r.Parameters[0], p).Visit(r.Body)!;
        return Expression.Lambda<Func<Asset, bool>>(and ? Expression.AndAlso(lb, rb) : Expression.OrElse(lb, rb), p);
    }

    /// <summary>Predicate for a term over a set of fields; restricted fields only match on assets of the user's own teams.</summary>
    private static Expression<Func<Asset, bool>> TermPredicate(string term, IEnumerable<string> fields, HashSet<string> hidden, AccessScope scope, int[] ownTeams)
    {
        var fieldList = fields.ToList();
        var restricted = scope.IsAdmin ? new List<string>() : fieldList.Where(hidden.Contains).ToList();
        var open = fieldList.Except(restricted).ToList();
        var openPred = BuildPredicate(term, open);
        var restrictedPred = restricted.Count > 0 ? BuildPredicate(term, restricted) : null;
        Expression<Func<Asset, bool>> none = a => false;
        if (restrictedPred != null)
        {
            Expression<Func<Asset, bool>> own = a => ownTeams.Contains(a.TeamId);
            restrictedPred = Combine(own, restrictedPred, true);
        }
        if (openPred == null && restrictedPred == null) return none;
        if (openPred == null) return restrictedPred!;
        if (restrictedPred == null) return openPred;
        return Combine(openPred, restrictedPred, false);
    }

    private static IOrderedQueryable<Asset> Order<T>(IQueryable<Asset> q, Expression<Func<Asset, T>> key, bool desc)
        => desc ? q.OrderByDescending(key) : q.OrderBy(key);

    public async Task<AssetSearchResult> SearchAsync(AssetSearchQuery q, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        var hidden = await _settings.GetHiddenFieldsAsync(ct);
        var own = scope.TeamIds.ToArray();

        IQueryable<Asset> query = _db.Assets.AsNoTracking();
        if (q.MineOnly || !scope.CanViewAllTeams) query = query.Where(a => own.Contains(a.TeamId));

        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var terms = q.Q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(8);
            var all = Selectors.Keys.ToList();
            foreach (var t in terms) query = query.Where(TermPredicate(t, all, hidden, scope, own));
        }

        if (q.TeamId != null) query = query.Where(a => a.TeamId == q.TeamId);
        if (q.CategoryId != null) query = query.Where(a => a.CategoryId == q.CategoryId);
        if (q.LocationId != null) query = query.Where(a => a.LocationId == q.LocationId);
        if (q.DataCenterId != null) query = query.Where(a => a.DataCenterId == q.DataCenterId);
        if (q.RackId != null) query = query.Where(a => a.RackId == q.RackId);
        if (q.VendorId != null) query = query.Where(a => a.VendorId == q.VendorId);
        if (q.Criticality != null) query = query.Where(a => a.Criticality == q.Criticality);
        if (q.Environment != null) query = query.Where(a => a.Environment == q.Environment);
        if (q.Status != null) query = query.Where(a => a.Status == q.Status);
        else if (!q.IncludeRetired) query = query.Where(a => a.Status != AssetStatus.Retired);

        if (!string.IsNullOrWhiteSpace(q.Ip)) query = query.Where(TermPredicate(q.Ip.Trim(), new[] { "IPv4Address", "IPv6Address" }, hidden, scope, own));
        if (!string.IsNullOrWhiteSpace(q.Mac)) query = query.Where(TermPredicate(q.Mac.Trim(), new[] { "MacAddress" }, hidden, scope, own));
        if (!string.IsNullOrWhiteSpace(q.Hostname)) query = query.Where(TermPredicate(q.Hostname.Trim(), new[] { "Hostname" }, hidden, scope, own));
        if (!string.IsNullOrWhiteSpace(q.Serial)) query = query.Where(TermPredicate(q.Serial.Trim(), new[] { "SerialNumber" }, hidden, scope, own));
        if (!string.IsNullOrWhiteSpace(q.Owner)) query = query.Where(TermPredicate(q.Owner.Trim(), new[] { "OwnerName", "EmployeeId" }, hidden, scope, own));

        var total = await query.CountAsync(ct);

        var desc = q.Desc;
        IOrderedQueryable<Asset> ordered = (q.Sort ?? "name").ToLowerInvariant() switch
        {
            "assetid" => Order(query, a => a.AssetId, desc),
            "team" => Order(query, a => a.Team.Name, desc),
            "category" => Order(query, a => a.Category.Name, desc),
            "status" => Order(query, a => a.Status, desc),
            "criticality" => Order(query, a => a.Criticality, desc),
            "environment" => Order(query, a => a.Environment, desc),
            "hostname" => Order(query, a => a.Hostname, desc),
            "ip" => Order(query, a => a.IPv4Address, desc),
            "location" => Order(query, a => a.Location!.Name, desc),
            "warranty" => Order(query, a => a.WarrantyExpiration, desc),
            "modified" => Order(query, a => a.ModifiedAtUtc ?? a.CreatedAtUtc, desc),
            _ => Order(query, a => a.Name, desc),
        };

        var size = Math.Clamp(q.PageSize, 5, 200);
        var page = Math.Max(1, q.Page);
        var items = await ordered.ThenBy(a => a.Id).Skip((page - 1) * size).Take(size).Select(AssetProjections.ListItem).ToListAsync(ct);
        AssetProjections.Mask(items, scope, hidden);

        return new AssetSearchResult { Items = items, Total = total, Page = page, PageSize = size, HiddenFields = hidden };
    }

    public async Task<List<AssetSuggestion>> SuggestAsync(string term, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(term) || term.Trim().Length < 2) return new();
        var r = await SearchAsync(new AssetSearchQuery { Q = term, PageSize = 8, Page = 1 }, ct);
        return r.Items.Select(i => new AssetSuggestion { Id = i.Id, AssetId = i.AssetId, Name = i.Name, Team = i.TeamName, Ip = i.IPv4Address }).ToList();
    }

    // ------------------------------------------------------------------ details

    public async Task<AssetDetail?> GetDetailAsync(int id, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        var d = await _db.Assets.AsNoTracking().Where(a => a.Id == id).Select(a => new AssetDetail
        {
            Id = a.Id, AssetId = a.AssetId, Name = a.Name, AssetTag = a.AssetTag, Hostname = a.Hostname,
            CategoryName = a.Category.Name, TypeName = a.Type != null ? a.Type.Name : null,
            VendorName = a.Vendor != null ? a.Vendor.Name : null, ModelNumber = a.ModelNumber, SerialNumber = a.SerialNumber,
            MacAddress = a.MacAddress, IPv4Address = a.IPv4Address, IPv6Address = a.IPv6Address,
            OwnerName = a.OwnerName, EmployeeId = a.EmployeeId, TeamId = a.TeamId, TeamName = a.Team.Name, TeamCode = a.Team.Code,
            ResponsibleContact = a.ResponsibleContact,
            LocationName = a.Location != null ? a.Location.Name : null, Building = a.Location != null ? a.Location.Building : null,
            Floor = a.Floor, Room = a.Room,
            DataCenterName = a.DataCenter != null ? a.DataCenter.Name : null,
            RackId = a.RackId, RackName = a.Rack != null ? a.Rack.Name : null,
            RackUnitPosition = a.RackUnitPosition, RackUnitSize = a.RackUnitSize,
            Status = a.Status, Criticality = a.Criticality, Environment = a.Environment, OsFirmwareVersion = a.OsFirmwareVersion,
            PurchaseDate = a.PurchaseDate, WarrantyExpiration = a.WarrantyExpiration, Supplier = a.Supplier,
            DocumentationUrl = a.DocumentationUrl, Notes = a.Notes,
            LastMaintenanceDate = a.LastMaintenanceDate, NextMaintenanceDate = a.NextMaintenanceDate,
            DecommissionedAtUtc = a.DecommissionedAtUtc, DecommissionReason = a.DecommissionReason,
            CreatedBy = a.CreatedBy, CreatedAtUtc = a.CreatedAtUtc, ModifiedBy = a.ModifiedBy, ModifiedAtUtc = a.ModifiedAtUtc
        }).FirstOrDefaultAsync(ct);

        if (d == null || !scope.CanView(d.TeamId)) return null; // 404 for both: do not disclose existence

        d.CanEdit = scope.CanEdit(d.TeamId);
        d.CanDelete = scope.CanDelete(d.TeamId);
        d.CanTransfer = scope.CanTransfer(d.TeamId);
        d.SeesFullDetail = scope.SeesFullDetail(d.TeamId);

        if (!d.SeesFullDetail)
        {
            var hidden = await _settings.GetHiddenFieldsAsync(ct);
            d.HiddenFields = hidden;
            foreach (var f in hidden)
            {
                var p = typeof(AssetDetail).GetProperty(f);
                if (p != null && p.CanWrite) p.SetValue(d, null);
            }
        }

        // relationships
        var rels = await _db.AssetRelationships.AsNoTracking().Where(r => r.SourceAssetId == id || r.TargetAssetId == id)
            .Select(r => new
            {
                r.Id, r.Type, r.Notes, r.SourceAssetId, r.TargetAssetId,
                SrcAid = r.SourceAsset.AssetId, SrcName = r.SourceAsset.Name, SrcTeamId = r.SourceAsset.TeamId, SrcTeam = r.SourceAsset.Team.Name,
                TgtAid = r.TargetAsset.AssetId, TgtName = r.TargetAsset.Name, TgtTeamId = r.TargetAsset.TeamId, TgtTeam = r.TargetAsset.Team.Name
            }).ToListAsync(ct);
        foreach (var r in rels)
        {
            var outgoing = r.SourceAssetId == id;
            var otherTeamId = outgoing ? r.TgtTeamId : r.SrcTeamId;
            var canOpen = scope.CanView(otherTeamId);
            d.Relationships.Add(new RelatedAssetItem
            {
                RelationshipId = r.Id,
                Label = outgoing ? EnumText.Label(r.Type) : EnumText.Inverse(r.Type),
                OtherId = outgoing ? r.TargetAssetId : r.SourceAssetId,
                OtherAssetId = canOpen ? (outgoing ? r.TgtAid : r.SrcAid) : "Restricted",
                OtherName = canOpen ? (outgoing ? r.TgtName : r.SrcName) : "Asset owned by another team",
                OtherTeam = outgoing ? r.TgtTeam : r.SrcTeam,
                Notes = r.Notes,
                CanOpen = canOpen,
                CanRemove = scope.CanEdit(d.TeamId) || scope.CanEdit(otherTeamId)
            });
        }

        if (d.SeesFullDetail)
        {
            d.Transfers = await _db.AssetTransfers.AsNoTracking().Where(t => t.AssetId == id).OrderByDescending(t => t.TransferredAtUtc)
                .Select(t => new TransferItem
                {
                    TransferredAtUtc = t.TransferredAtUtc, FromTeam = t.FromTeam.Name, ToTeam = t.ToTeam.Name,
                    TransferredBy = t.TransferredByName, ApprovedBy = t.ApprovedByName, Notes = t.Notes
                }).ToListAsync(ct);

            var key = id.ToString();
            var logs = await _db.AuditLogs.AsNoTracking().Where(l => l.EntityType == nameof(Asset) && l.EntityId == key)
                .OrderByDescending(l => l.TimestampUtc).Take(100).ToListAsync(ct);
            foreach (var l in logs)
            {
                var h = new HistoryItem { TimestampUtc = l.TimestampUtc, UserName = l.UserName, Action = l.Action };
                if (!string.IsNullOrEmpty(l.Changes))
                {
                    try
                    {
                        var dict = JsonSerializer.Deserialize<Dictionary<string, AuditChange>>(l.Changes);
                        if (dict != null) h.Changes = dict.Select(kv => new ChangeLine { Field = kv.Key, Old = kv.Value.Old, New = kv.Value.New }).ToList();
                    }
                    catch (JsonException) { /* non-asset-change payload, ignore */ }
                }
                d.History.Add(h);
            }

            d.CustomFields = await _db.CustomFieldValues.AsNoTracking()
                .Where(v => v.AssetId == id && v.Definition.IsActive && !v.Definition.IsDeleted)
                .OrderBy(v => v.Definition.SortOrder).ThenBy(v => v.Definition.Label)
                .Select(v => new CustomFieldItem { Label = v.Definition.Label, Value = v.Value }).ToListAsync(ct);
        }
        return d;
    }

    public async Task<AssetInput?> GetInputForEditAsync(int id, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        var a = await _db.Assets.AsNoTracking().Include(x => x.CustomFieldValues).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a == null || !scope.CanEdit(a.TeamId)) return null;
        return new AssetInput
        {
            Id = a.Id, ConcurrencyStamp = a.ConcurrencyStamp, Name = a.Name, AssetTag = a.AssetTag, Hostname = a.Hostname,
            CategoryId = a.CategoryId, TypeId = a.TypeId, VendorId = a.VendorId, ModelNumber = a.ModelNumber, SerialNumber = a.SerialNumber,
            MacAddress = a.MacAddress, IPv4Address = a.IPv4Address, IPv6Address = a.IPv6Address, OwnerName = a.OwnerName,
            EmployeeId = a.EmployeeId, TeamId = a.TeamId, ResponsibleContact = a.ResponsibleContact, LocationId = a.LocationId,
            Floor = a.Floor, Room = a.Room, DataCenterId = a.DataCenterId, RackId = a.RackId, RackUnitPosition = a.RackUnitPosition,
            RackUnitSize = a.RackUnitSize, Status = a.Status, Criticality = a.Criticality, Environment = a.Environment,
            OsFirmwareVersion = a.OsFirmwareVersion, PurchaseDate = a.PurchaseDate, WarrantyExpiration = a.WarrantyExpiration,
            Supplier = a.Supplier, DocumentationUrl = a.DocumentationUrl, Notes = a.Notes,
            LastMaintenanceDate = a.LastMaintenanceDate, NextMaintenanceDate = a.NextMaintenanceDate,
            CustomFields = a.CustomFieldValues.ToDictionary(v => v.DefinitionId, v => v.Value)
        };
    }

    // ------------------------------------------------------------------ validation

    public async Task<HashSet<string>> GetRequiredFieldsAsync(CancellationToken ct = default)
    {
        return AssetRules.ParseRequired(await _settings.GetAsync(SettingKeys.RequiredFields, "", ct));
    }

    public async Task<List<ValidationError>> ValidateAsync(AssetInput i, int? existingId, AccessScope scope, CancellationToken ct = default)
    {
        AssetRules.Normalize(i);
        var required = await GetRequiredFieldsAsync(ct);
        var errors = AssetRules.ValidateFormat(i, required);

        if (!await _db.AssetCategories.AnyAsync(c => c.Id == i.CategoryId, ct))
            errors.Add(new ValidationError("CategoryId", "Category does not exist."));
        else if (i.TypeId != null && !await _db.AssetTypes.AnyAsync(t => t.Id == i.TypeId && t.CategoryId == i.CategoryId, ct))
            errors.Add(new ValidationError("TypeId", "Type does not belong to the selected category."));

        if (i.VendorId != null && !await _db.Vendors.AnyAsync(v => v.Id == i.VendorId, ct))
            errors.Add(new ValidationError("VendorId", "Vendor does not exist."));
        if (i.LocationId != null && !await _db.Locations.AnyAsync(l => l.Id == i.LocationId, ct))
            errors.Add(new ValidationError("LocationId", "Location does not exist."));
        if (i.DataCenterId != null && !await _db.DataCenters.AnyAsync(l => l.Id == i.DataCenterId, ct))
            errors.Add(new ValidationError("DataCenterId", "Data center does not exist."));

        var team = await _db.Teams.AsNoTracking().FirstOrDefaultAsync(t => t.Id == i.TeamId, ct);
        if (team == null) errors.Add(new ValidationError("TeamId", "Owning team does not exist."));
        else if (existingId == null && (!team.IsActive || !scope.CanEdit(team.Id)))
            errors.Add(new ValidationError("TeamId", "You are not allowed to add assets to this team."));

        if (i.RackId != null)
        {
            var rack = await _db.Racks.AsNoTracking().FirstOrDefaultAsync(r => r.Id == i.RackId, ct);
            if (rack == null) errors.Add(new ValidationError("RackId", "Rack does not exist."));
            else
            {
                if (i.DataCenterId != null && i.DataCenterId != rack.DataCenterId)
                    errors.Add(new ValidationError("RackId", "The selected rack is not in the selected data center."));
                if (i.RackUnitPosition != null && i.Status != AssetStatus.Retired)
                {
                    var size = i.RackUnitSize ?? 1;
                    var start = i.RackUnitPosition.Value;
                    var end = start + size - 1;
                    if (end > rack.TotalUnits)
                        errors.Add(new ValidationError("RackUnitPosition", $"Rack units {start}-{end} exceed the rack capacity of {rack.TotalUnits}U."));
                    else
                    {
                        var others = await _db.Assets.AsNoTracking()
                            .Where(a => a.RackId == i.RackId && a.RackUnitPosition != null && a.Status != AssetStatus.Retired && (existingId == null || a.Id != existingId))
                            .Select(a => new { a.AssetId, a.RackUnitPosition, a.RackUnitSize }).ToListAsync(ct);
                        foreach (var o in others)
                        {
                            var os = o.RackUnitPosition!.Value; var oe = os + (o.RackUnitSize ?? 1) - 1;
                            if (start <= oe && end >= os)
                            {
                                errors.Add(new ValidationError("RackUnitPosition", $"Rack units {start}-{end} overlap with {o.AssetId} (U{os}-U{oe})."));
                                break;
                            }
                        }
                    }
                }
            }
        }

        if (i.AssetTag != null)
        {
            var tag = i.AssetTag;
            if (await _db.Assets.AnyAsync(a => a.AssetTag == tag && (existingId == null || a.Id != existingId), ct))
                errors.Add(new ValidationError("AssetTag", "This asset tag is already used by another asset."));
        }

        // custom fields
        var defs = await _db.CustomFieldDefinitions.AsNoTracking().Where(d => d.IsActive && (d.CategoryId == null || d.CategoryId == i.CategoryId)).ToListAsync(ct);
        foreach (var def in defs)
        {
            i.CustomFields.TryGetValue(def.Id, out var raw);
            var v = AssetRules.Clean(raw);
            var fieldKey = $"CustomFields[{def.Id}]";
            if (v == null) { if (def.IsRequired) errors.Add(new ValidationError(fieldKey, $"{def.Label} is required.")); continue; }
            switch (def.FieldType)
            {
                case CustomFieldType.Number when !decimal.TryParse(v, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out _):
                    errors.Add(new ValidationError(fieldKey, $"{def.Label} must be a number.")); break;
                case CustomFieldType.Date when !DateOnly.TryParse(v, out _):
                    errors.Add(new ValidationError(fieldKey, $"{def.Label} must be a valid date.")); break;
                case CustomFieldType.Dropdown:
                    var opts = (def.Options ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (!opts.Contains(v)) errors.Add(new ValidationError(fieldKey, $"{def.Label}: choose one of the listed options."));
                    break;
            }
            if (v.Length > 2000) errors.Add(new ValidationError(fieldKey, $"{def.Label} is too long."));
        }
        return errors;
    }

    private async Task ApplyCustomFieldsAsync(Asset asset, AssetInput input, CancellationToken ct)
    {
        var defs = await _db.CustomFieldDefinitions.AsNoTracking()
            .Where(d => d.IsActive && (d.CategoryId == null || d.CategoryId == input.CategoryId)).ToListAsync(ct);
        foreach (var def in defs)
        {
            input.CustomFields.TryGetValue(def.Id, out var raw);
            var v = AssetRules.Clean(raw);
            if (def.FieldType == CustomFieldType.Boolean && v != null) v = (v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "on") ? "true" : "false";
            var existing = asset.CustomFieldValues.FirstOrDefault(x => x.DefinitionId == def.Id);
            if (v == null) { if (existing != null) { asset.CustomFieldValues.Remove(existing); _db.CustomFieldValues.Remove(existing); } }
            else if (existing == null) asset.CustomFieldValues.Add(new CustomFieldValue { DefinitionId = def.Id, Value = v });
            else existing.Value = v;
        }
    }

    private async Task<int?> RackDataCenterAsync(int? rackId, CancellationToken ct)
        => rackId == null ? null : await _db.Racks.AsNoTracking().Where(r => r.Id == rackId).Select(r => (int?)r.DataCenterId).FirstOrDefaultAsync(ct);

    // ------------------------------------------------------------------ commands

    public async Task<ServiceResult<Asset>> CreateAsync(AssetInput input, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        if (!scope.CanEditAnyTeam) return ServiceResult<Asset>.Fail("You do not have permission to create assets.");
        var errors = await ValidateAsync(input, null, scope, ct);
        if (errors.Count > 0) return ServiceResult<Asset>.Fail(errors);

        var asset = new Asset { AssetId = await _ids.NextAsync(ct) };
        AssetRules.Apply(asset, input, await RackDataCenterAsync(input.RackId, ct));
        await ApplyCustomFieldsAsync(asset, input, ct);
        _db.Assets.Add(asset);
        await _db.SaveChangesAsync(ct);
        return ServiceResult<Asset>.Ok(asset);
    }

    public async Task<ServiceResult> UpdateAsync(int id, AssetInput input, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        var asset = await _db.Assets.Include(a => a.CustomFieldValues).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (asset == null || !scope.CanView(asset.TeamId)) return ServiceResult.Fail("Asset not found.");
        if (!scope.CanEdit(asset.TeamId)) return ServiceResult.Fail("You do not have permission to edit this asset.");

        input.TeamId = asset.TeamId; // ownership changes only through the transfer workflow
        var errors = await ValidateAsync(input, id, scope, ct);
        if (errors.Count > 0) return ServiceResult.Fail(errors);

        if (!string.IsNullOrEmpty(input.ConcurrencyStamp))
            _db.Entry(asset).Property(a => a.ConcurrencyStamp).OriginalValue = input.ConcurrencyStamp;

        AssetRules.Apply(asset, input, await RackDataCenterAsync(input.RackId, ct));
        await ApplyCustomFieldsAsync(asset, input, ct);
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return ServiceResult.Fail("This asset was changed by someone else while you were editing. Reload the page and try again."); }
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DecommissionAsync(int id, string reason, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        var asset = await _db.Assets.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (asset == null || !scope.CanView(asset.TeamId)) return ServiceResult.Fail("Asset not found.");
        if (!scope.CanEdit(asset.TeamId)) return ServiceResult.Fail("You do not have permission to decommission this asset.");
        if (asset.Status == AssetStatus.Retired) return ServiceResult.Fail("Asset is already decommissioned.");
        reason = (reason ?? "").Trim();
        if (reason.Length == 0) return ServiceResult.Fail("A decommission reason is required.");
        if (reason.Length > 500) reason = reason[..500];

        asset.Status = AssetStatus.Retired;
        asset.DecommissionedAtUtc = DateTime.UtcNow;
        asset.DecommissionReason = reason;
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync("Decommission", nameof(Asset), asset.Id.ToString(), asset.AuditLabel, new Dictionary<string, AuditChange> { ["Reason"] = new(null, reason) }, ct: ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeleteAsync(int id, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        var asset = await _db.Assets.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (asset == null || !scope.CanView(asset.TeamId)) return ServiceResult.Fail("Asset not found.");
        if (!scope.CanDelete(asset.TeamId)) return ServiceResult.Fail("You do not have permission to delete this asset.");
        var rels = await _db.AssetRelationships.Where(r => r.SourceAssetId == id || r.TargetAssetId == id).ToListAsync(ct);
        _db.AssetRelationships.RemoveRange(rels);
        _db.Assets.Remove(asset); // soft delete; history is preserved
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> TransferAsync(TransferInput input, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        var asset = await _db.Assets.Include(a => a.Team).FirstOrDefaultAsync(a => a.Id == input.AssetId, ct);
        if (asset == null || !scope.CanView(asset.TeamId)) return ServiceResult.Fail("Asset not found.");
        if (!scope.CanTransfer(asset.TeamId)) return ServiceResult.Fail("You do not have permission to transfer this asset.");
        var to = await _db.Teams.FirstOrDefaultAsync(t => t.Id == input.ToTeamId, ct);
        if (to == null || !to.IsActive) return ServiceResult.Fail("Destination team does not exist or is inactive.");
        if (to.Id == asset.TeamId) return ServiceResult.Fail("The asset already belongs to that team.");
        var approved = (input.ApprovedBy ?? "").Trim();
        if (approved.Length == 0) return ServiceResult.Fail("Approver is required.");

        var from = asset.Team;
        _db.AssetTransfers.Add(new AssetTransfer
        {
            AssetId = asset.Id, FromTeamId = from.Id, ToTeamId = to.Id,
            TransferredByUserId = _user.UserId, TransferredByName = _user.UserName ?? "unknown",
            ApprovedByName = approved.Length > 256 ? approved[..256] : approved,
            Notes = AssetRules.Clean(input.Notes), TransferredAtUtc = DateTime.UtcNow
        });
        asset.TeamId = to.Id;
        await _db.SaveChangesAsync(ct);

        await _audit.LogAsync("Transfer", nameof(Asset), asset.Id.ToString(), asset.AuditLabel, new Dictionary<string, AuditChange>
        {
            ["Owning team"] = new(from.AuditLabel, to.AuditLabel),
            ["Approved by"] = new(null, approved)
        }, ct: ct);

        var link = $"/Assets/Details/{asset.Id}";
        await _notify.NotifyTeamAsync(from.Id, $"Asset transferred out: {asset.AssetId}", $"{asset.Name} moved to {to.Name}.", null, NotificationType.Transfer, ct: ct);
        await _notify.NotifyTeamAsync(to.Id, $"Asset transferred in: {asset.AssetId}", $"{asset.Name} moved from {from.Name}.", link, NotificationType.Transfer, ct: ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> AddRelationshipAsync(int sourceId, string targetAssetId, RelationshipType type, string? notes, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        var src = await _db.Assets.AsNoTracking().Where(a => a.Id == sourceId).Select(a => new { a.Id, a.TeamId }).FirstOrDefaultAsync(ct);
        if (src == null || !scope.CanView(src.TeamId)) return ServiceResult.Fail("Asset not found.");
        if (!scope.CanEdit(src.TeamId)) return ServiceResult.Fail("You do not have permission to change this asset's relationships.");
        var tid = (targetAssetId ?? "").Trim();
        if (tid.Length == 0) return ServiceResult.Fail("Enter the Asset ID of the related asset.");
        var tgt = await _db.Assets.AsNoTracking().Where(a => a.AssetId == tid).Select(a => new { a.Id, a.TeamId }).FirstOrDefaultAsync(ct);
        if (tgt == null || !scope.CanView(tgt.TeamId)) return ServiceResult.Fail("No visible asset was found with that Asset ID.");
        if (tgt.Id == src.Id) return ServiceResult.Fail("An asset cannot be related to itself.");
        if (await _db.AssetRelationships.AnyAsync(r => r.SourceAssetId == src.Id && r.TargetAssetId == tgt.Id && r.Type == type, ct))
            return ServiceResult.Fail("This relationship already exists.");
        _db.AssetRelationships.Add(new AssetRelationship { SourceAssetId = src.Id, TargetAssetId = tgt.Id, Type = type, Notes = AssetRules.Clean(notes) });
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> RemoveRelationshipAsync(int relationshipId, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        var rel = await _db.AssetRelationships.Include(r => r.SourceAsset).Include(r => r.TargetAsset).FirstOrDefaultAsync(r => r.Id == relationshipId, ct);
        if (rel == null) return ServiceResult.Fail("Relationship not found.");
        var canSee = scope.CanView(rel.SourceAsset.TeamId) || scope.CanView(rel.TargetAsset.TeamId);
        if (!canSee) return ServiceResult.Fail("Relationship not found.");
        if (!(scope.CanEdit(rel.SourceAsset.TeamId) || scope.CanEdit(rel.TargetAsset.TeamId)))
            return ServiceResult.Fail("You do not have permission to change this relationship.");
        _db.AssetRelationships.Remove(rel);
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }
}
