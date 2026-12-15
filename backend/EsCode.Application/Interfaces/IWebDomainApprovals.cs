namespace EsCode.Application.Interfaces;

/// <summary>Session-scoped <c>web_fetch</c> domain approvals, which end with the chat session.</summary>
public interface IWebDomainApprovals
{
    /// <summary>Forgets every domain the user allowed for this session ("this session").</summary>
    void ForgetSession(string sessionId);
}
