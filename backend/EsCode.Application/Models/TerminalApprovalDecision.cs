using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public enum TerminalApprovalDecision
{
    ApproveOnce = 0,
    ApproveAndAllowAlways = 1,
    Reject = 2
}
