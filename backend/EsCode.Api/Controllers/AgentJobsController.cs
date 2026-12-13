using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class AgentJobsController : ControllerBase
{
    private readonly IMultiAgentManager _multiAgentManager;

    public AgentJobsController(
        IMultiAgentManager multiAgentManager)
    {
        _multiAgentManager = multiAgentManager;
    }

    [HttpGet("agents/jobs")]
    public ActionResult<IReadOnlyList<AgentJob>> GetAgentJobs()
        => Ok(_multiAgentManager.GetJobs());

    [HttpPost("agents/jobs/{id}/cancel")]
    public IActionResult CancelAgentJob(string id)
        => Ok(new { cancelled = _multiAgentManager.CancelJob(id) });
}
