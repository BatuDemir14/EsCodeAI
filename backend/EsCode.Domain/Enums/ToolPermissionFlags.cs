namespace EsCode.Domain.Enums;

[Flags]
public enum ToolPermissionFlags
{
    None = 0,
    ReadFiles = 1 << 0,
    SearchCode = 1 << 1,
    WriteFiles = 1 << 2,
    RunReadOnlyTerminal = 1 << 3,
    RunMutatingTerminal = 1 << 4,
    GitRead = 1 << 5,
    GitWrite = 1 << 6,
    SpawnSubAgents = 1 << 7,
    All = ReadFiles | SearchCode | WriteFiles | RunReadOnlyTerminal | RunMutatingTerminal | GitRead | GitWrite | SpawnSubAgents
}
