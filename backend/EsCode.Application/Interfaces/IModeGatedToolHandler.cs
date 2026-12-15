using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>A tool whose availability depends on the mode in a way permission flags cannot express (MCP tools).</summary>
public interface IModeGatedToolHandler : IToolHandler
{
    bool IsAvailableIn(ModeProfile mode);
}
