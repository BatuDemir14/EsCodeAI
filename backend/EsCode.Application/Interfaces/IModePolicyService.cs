using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IModePolicyService
{
    Task<List<ModeProfile>> GetAllModesAsync(CancellationToken ct = default);
    Task<ModeProfile> GetModeAsync(string modeId, CancellationToken ct = default);
    Task<ModeProfile> SaveCustomModeAsync(ModeProfile profile, CancellationToken ct = default);
    Task DeleteCustomModeAsync(string modeId, CancellationToken ct = default);
    bool IsPermissionGranted(ModeProfile mode, ToolPermissionFlags requiredPermission, AppSettings settings);
}
