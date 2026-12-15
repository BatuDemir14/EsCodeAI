using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public enum TerminalApprovalDecision
{
    ApproveOnce = 0,
    ApproveAndAllowAlways = 1,
    Reject = 2,

    /// <summary>Approves this call and every later call of the same MCP tool in this chat session.</summary>
    ApproveForSession = 3
}
