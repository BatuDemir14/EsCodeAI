using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public sealed record VerificationResult(
    bool Executed,
    bool Passed,
    string CheckerName,
    string Summary,
    long DurationMs);
