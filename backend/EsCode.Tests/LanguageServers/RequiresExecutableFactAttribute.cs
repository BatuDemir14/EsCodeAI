using EsCode.Infrastructure.LanguageServers;

namespace EsCode.Tests.LanguageServers;

/// <summary>A fact that is skipped, with the reason shown, when an external tool is not installed on this machine.</summary>
public sealed class RequiresExecutableFactAttribute : FactAttribute
{
    public RequiresExecutableFactAttribute(string executable, string installHint)
    {
        if (ExecutableLocator.Find(executable) is null)
        {
            Skip = $"'{executable}' is not installed on this machine (install with: {installHint}); CI installs it in the backend job.";
        }
    }
}
