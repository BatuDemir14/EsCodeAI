using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IAuditRepository
{
    Task LogAsync(AuditLogEntry entry, CancellationToken ct = default);
    Task<List<AuditLogEntry>> GetRecentLogsAsync(int limit = 100, CancellationToken ct = default);
}
