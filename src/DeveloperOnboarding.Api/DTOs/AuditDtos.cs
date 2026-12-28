using DeveloperOnboarding.Api.Data;

namespace DeveloperOnboarding.Api.DTOs;

public record AuditEntryDto(long AuditEntryId, DateTime OccurredAt, string Actor, string Action, string EntityType, string EntityId,
    string Target, List<AuditChange> Changes, string? IpAddress);

public record AuditPageDto(List<AuditEntryDto> Entries, int Total, int Page, int PageSize, List<string> EntityTypes);
