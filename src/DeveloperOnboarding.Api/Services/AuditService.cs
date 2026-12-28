using System.Text.Json;
using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

public class AuditService
{
    public const int PageSize = 50;

    private readonly IRepository<AuditEntry> _entries;
    private readonly IHttpContextAccessor _http;

    public AuditService(IRepository<AuditEntry> entries, IHttpContextAccessor http)
    {
        _entries = entries;
        _http = http;
    }

    public async Task RecordViewAsync(string type, int id, string target)
    {
        _entries.Add(AuditTrail.Create(_http.HttpContext, AuditEntry.Viewed, type, id.ToString(), target));
        await _entries.SaveAsync();
    }

    public async Task<AuditPageDto> GetAsync(string? type, string? search, int page)
    {
        if (page is < 1 or > 100_000)
        {
            throw AppException.Invalid("page", "Page must be between 1 and 100000.");
        }

        var query = _entries.Query().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(type))
        {
            if (!AuditTrail.EntityTypes.Contains(type))
            {
                throw AppException.Invalid("type", "Unknown audit type.");
            }

            query = query.Where(entry => entry.EntityType == type);
        }

        var term = search?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            if (term.Length > 100)
            {
                throw AppException.Invalid("search", "Search can be at most 100 characters.");
            }

            query = query.Where(entry => entry.Actor.Contains(term) || entry.Target.Contains(term));
        }

        var total = await query.CountAsync();
        var entries = await query.OrderByDescending(entry => entry.AuditEntryId).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();
        return new AuditPageDto(entries.Select(ToDto).ToList(), total, page, PageSize, AuditTrail.EntityTypes.ToList());
    }

    private static AuditEntryDto ToDto(AuditEntry entry) => new(entry.AuditEntryId, entry.OccurredAt, entry.Actor, entry.Action,
        entry.EntityType, entry.EntityId, entry.Target, JsonSerializer.Deserialize<List<AuditChange>>(entry.Changes, AuditTrail.Json) ?? [],
        entry.IpAddress);
}
