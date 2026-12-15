using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EsCode.Api.Infrastructure;

/// <summary>
/// Turns any exception thrown by the action into <c>400 { "error": message }</c>.
/// Apply to actions whose failures are caused by the request (bad path, git refusing an operation,
/// unknown id) so the desktop client can show the message. Replaces per-action try/catch blocks.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class BadRequestOnErrorAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is OperationCanceledException)
        {
            return;
        }

        context.Result = new BadRequestObjectResult(new ApiError(context.Exception.Message));
        context.ExceptionHandled = true;
    }
}
