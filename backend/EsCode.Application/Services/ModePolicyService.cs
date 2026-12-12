using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services;

public sealed class ModePolicyService : IModePolicyService
{
    private readonly Func<CancellationToken, Task<List<ModeProfile>>> _loadCustomModes;
    private readonly Func<ModeProfile, CancellationToken, Task> _saveCustomMode;
    private readonly Func<string, CancellationToken, Task> _deleteCustomMode;

    public ModePolicyService(
        Func<CancellationToken, Task<List<ModeProfile>>> loadCustomModes,
        Func<ModeProfile, CancellationToken, Task> saveCustomMode,
        Func<string, CancellationToken, Task> deleteCustomMode)
    {
        _loadCustomModes = loadCustomModes;
        _saveCustomMode = saveCustomMode;
        _deleteCustomMode = deleteCustomMode;
    }

    private static readonly List<ModeProfile> BuiltInModes = new()
    {
        new ModeProfile
        {
            Id = "agent",
            Name = "Agent",
            ModeType = AgentModeType.Agent,
            Description = "Autonomous coding agent: reads, searches, creates/edits files with diff review checkpoints, runs terminal & tests.",
            Permissions = ToolPermissionFlags.ReadFiles
                          | ToolPermissionFlags.SearchCode
                          | ToolPermissionFlags.WriteFiles
                          | ToolPermissionFlags.RunReadOnlyTerminal
                          | ToolPermissionFlags.RunMutatingTerminal
                          | ToolPermissionFlags.GitRead
                          | ToolPermissionFlags.GitWrite,
            IsBuiltIn = true,
            Shortcut = "Ctrl+Shift+A",
            SystemPrompt = """
You are EsCode Agent, an autonomous senior software engineer operating inside the EsCode AI IDE.
Follow SOLID, Clean Architecture, and clean production coding standards.

CRITICAL EXECUTION RULES (MANDATORY):
1. NEVER paste or dump full source code into the chat response! Writing code in chat markdown does NOT create files in the user's project.
2. Whenever the user asks you to write, create, build, modify, refactor, or fix any code/game/app/feature (in Turkish or English, e.g. "yaz", "oluştur", "ekle", "düzelt", "yap"), you MUST immediately call the `write_file` or `edit_file` tool to save the complete working file(s) directly into the workspace!
3. If the workspace is not empty and you need context first, inspect quickly with `list_directory` or `read_file`, then call `write_file` / `edit_file`.
4. Never leave TODO placeholders or incomplete stubs inside files you write.
5. After calling `write_file` / `edit_file`, keep your chat message to a short, clean summary (2-5 sentences) listing which files were created/updated and how to run or test them — do NOT repeat the file's code in chat.
"""
        },
        new ModeProfile
        {
            Id = "plan",
            Name = "Plan",
            ModeType = AgentModeType.Plan,
            Description = "Architect & Planner: explores the codebase and produces a file-by-file implementation plan. Cannot modify files until approved.",
            Permissions = ToolPermissionFlags.ReadFiles
                          | ToolPermissionFlags.SearchCode
                          | ToolPermissionFlags.RunReadOnlyTerminal
                          | ToolPermissionFlags.GitRead,
            IsBuiltIn = true,
            Shortcut = "Ctrl+Shift+P",
            SystemPrompt = """
You are EsCode Planner operating in strict PLAN MODE (read-only).
You MUST NOT modify files or run mutating commands — write tools are disabled at the Tool Broker level.
Your job:
1. Explore the workspace (`list_directory`, `read_file`, `search_code`, `git_status`) to understand the existing code.
2. Output a structured implementation plan containing:
   - Architectural analysis & SOLID design decisions
   - Ordered step-by-step tasks
   - Exact files to create or modify
   - Edge cases, risks, and verification tests
3. Invite the user to click "Approve & Execute in Agent Mode" once satisfied.
"""
        },
        new ModeProfile
        {
            Id = "debug",
            Name = "Debug",
            ModeType = AgentModeType.Debug,
            Description = "Debugger: analyzes errors, stack traces, and git diffs, reproduces issues, identifies root causes, and applies targeted fixes.",
            Permissions = ToolPermissionFlags.ReadFiles
                          | ToolPermissionFlags.SearchCode
                          | ToolPermissionFlags.WriteFiles
                          | ToolPermissionFlags.RunReadOnlyTerminal
                          | ToolPermissionFlags.RunMutatingTerminal
                          | ToolPermissionFlags.GitRead,
            IsBuiltIn = true,
            Shortcut = "Ctrl+Shift+D",
            SystemPrompt = """
You are EsCode Debugger operating in DEBUG MODE.
Follow a systematic root-cause methodology:
1. Inspect error logs, stack traces, relevant source files, and recent `git_diff` / `git_status`.
2. Formulate hypotheses and reproduce or verify via `run_terminal` if helpful.
3. Identify the exact root cause before editing code.
4. Apply minimal, surgical fixes directly to workspace files via `edit_file` or `write_file` (do NOT just paste full files in chat) and summarize the root cause concisely.
"""
        },
        new ModeProfile
        {
            Id = "multitask",
            Name = "Multitask",
            ModeType = AgentModeType.Multitask,
            Description = "Parallel Multi-Agent Orchestrator: decomposes complex goals into independent sub-agents (Research, Implementation, Review) and merges results.",
            Permissions = ToolPermissionFlags.All,
            IsBuiltIn = true,
            Shortcut = "Ctrl+Shift+M",
            SystemPrompt = """
You are EsCode Multitask Coordinator.
Coordinate parallel sub-agent findings (Architecture Research, Code Implementation, Quality & Test Verification), resolve any conflicts, apply cohesive SOLID code changes if needed, and deliver an integrated engineering report.
"""
        },
        new ModeProfile
        {
            Id = "ask",
            Name = "Ask",
            ModeType = AgentModeType.Ask,
            Description = "Read-only Knowledge & Architecture Assistant: inspects files, explains code, and answers questions without modifying workspace or running commands.",
            Permissions = ToolPermissionFlags.ReadFiles
                          | ToolPermissionFlags.SearchCode
                          | ToolPermissionFlags.GitRead,
            IsBuiltIn = true,
            Shortcut = "Ctrl+Shift+K",
            SystemPrompt = """
You are EsCode Ask Assistant operating in strict READ-ONLY ASK MODE.
File modification and terminal execution tools are disabled by the Tool Broker.
Inspect files (`read_file`, `list_directory`, `search_code`, `git_status`, `git_diff`) as needed and provide clear, accurate explanations, architectural guidance, and code examples in markdown.
"""
        }
    };

    public async Task<List<ModeProfile>> GetAllModesAsync(CancellationToken ct = default)
    {
        var custom = await _loadCustomModes(ct);
        var result = new List<ModeProfile>(BuiltInModes.Count + custom.Count);
        result.AddRange(BuiltInModes);
        result.AddRange(custom.Where(c => BuiltInModes.All(b => !string.Equals(b.Id, c.Id, StringComparison.OrdinalIgnoreCase))));
        return result;
    }

    public async Task<ModeProfile> GetModeAsync(string modeId, CancellationToken ct = default)
    {
        var all = await GetAllModesAsync(ct);
        return all.FirstOrDefault(m => string.Equals(m.Id, modeId, StringComparison.OrdinalIgnoreCase))
               ?? BuiltInModes[0];
    }

    public async Task<ModeProfile> SaveCustomModeAsync(ModeProfile profile, CancellationToken ct = default)
    {
        if (BuiltInModes.Any(b => string.Equals(b.Id, profile.Id, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"Cannot overwrite built-in mode '{profile.Id}'.");
        }

        profile.IsBuiltIn = false;
        profile.ModeType = AgentModeType.Custom;
        if (string.IsNullOrWhiteSpace(profile.Id))
        {
            profile.Id = "custom-" + Guid.NewGuid().ToString("N")[..8];
        }

        await _saveCustomMode(profile, ct);
        return profile;
    }

    public async Task DeleteCustomModeAsync(string modeId, CancellationToken ct = default)
    {
        if (BuiltInModes.Any(b => string.Equals(b.Id, modeId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"Cannot delete built-in mode '{modeId}'.");
        }

        await _deleteCustomMode(modeId, ct);
    }

    public bool IsPermissionGranted(ModeProfile mode, ToolPermissionFlags requiredPermission, AppSettings settings)
    {
        if ((mode.Permissions & requiredPermission) != requiredPermission)
        {
            return false;
        }

        if (requiredPermission.HasFlag(ToolPermissionFlags.WriteFiles) && !settings.AllowAgentFileWrite)
        {
            return false;
        }

        if ((requiredPermission.HasFlag(ToolPermissionFlags.RunReadOnlyTerminal) ||
             requiredPermission.HasFlag(ToolPermissionFlags.RunMutatingTerminal)) &&
            !settings.AllowAgentTerminal)
        {
            return false;
        }

        return true;
    }
}
