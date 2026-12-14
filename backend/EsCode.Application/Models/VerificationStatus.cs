using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public enum VerificationStatus
{
    Passed = 0,
    Failed = 1,
    NotRun = 2,
    NeedsApproval = 3,
    TimedOut = 4
}
