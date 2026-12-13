using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface ITerminalService
{
    bool IsReadOnlyCommand(string commandLine);
    bool IsSafeBuildOrCheckCommand(string commandLine);
    bool IsLongRunningDevServerCommand(string commandLine);
    bool IsDeniedCommand(string commandLine, AppSettings settings);
    Task<TerminalCommandResult> RunCommandAsync(string workspaceRoot, string commandLine, int timeoutSeconds = 60, CancellationToken ct = default);
}
