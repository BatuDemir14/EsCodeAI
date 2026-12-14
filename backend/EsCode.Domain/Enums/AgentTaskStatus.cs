namespace EsCode.Domain.Enums;

public enum AgentTaskStatus
{
    Pending = 0,
    Running = 1,
    WaitingForApproval = 2,
    Paused = 3,
    Completed = 4,
    Failed = 5,
    Cancelled = 6
}
