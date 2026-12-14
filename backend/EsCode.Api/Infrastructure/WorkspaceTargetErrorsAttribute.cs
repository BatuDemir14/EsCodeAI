using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EsCode.Api.Infrastructure;

/// <summary>
/// Maps the failures of <see cref="WorkspaceRootResolver"/> to responses: an unknown workspace or root id is
/// <c>404</c>, a request that names no usable folder is <c>400</c>. Other exceptions are left alone.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class WorkspaceTargetErrorsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        switch (context.Exception)
        {
            case KeyNotFoundException notFound:
                context.Result = new NotFoundObjectResult(new ApiError(notFound.Message));
                context.ExceptionHandled = true;
                break;
            case ArgumentException invalid:
                context.Result = new BadRequestObjectResult(new ApiError(invalid.Message));
                context.ExceptionHandled = true;
                break;
        }
    }
}
