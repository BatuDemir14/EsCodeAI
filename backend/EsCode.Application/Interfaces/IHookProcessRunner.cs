using EsCode.Application.Models;

namespace EsCode.Application.Interfaces;

/// <summary>Starts one hook process, feeds it stdin, caps its output and kills its process tree on timeout or cancellation.</summary>
public interface IHookProcessRunner
{
    Task<HookProcessResult> RunAsync(HookProcessSpec spec, CancellationToken ct = default);
}
