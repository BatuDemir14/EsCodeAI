using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public sealed record PendingTerminalApprovalDto(
    string ApprovalId,
    string Command,
    string WorkingDirectory,
    string Reason);
