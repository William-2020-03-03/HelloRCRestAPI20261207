using HelloContents.Api.Middleware;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Filters;

namespace HelloContents.Api.Filters;

public sealed class FeatureAuthorizationFilter(DemoIdentity identity) : IAsyncAuthorizationFilter
{
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (identity.CustomerId != "demo-user")
        {
            context.Result = new ObjectResult(new { message = "Customer has no Contents feature access." })
            {
                StatusCode = 403
            };
        }

        return Task.CompletedTask;
    }
}

// Convention 在启动时给指定 Controller 挂 Filter，本身不是请求过滤器。
public sealed class FeatureAuthorizationConvention : IControllerModelConvention
{
    public void Apply(ControllerModel controller)
    {
        if (controller.ControllerName == "Contents")
        {
            controller.Filters.Add(new TypeFilterAttribute(typeof(FeatureAuthorizationFilter)));
        }
    }
}

public sealed class RequestValidationFilter : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.Controller is Controllers.ContentsController && (!context.ActionArguments.TryGetValue("lnSku", out var sku) || sku is not string value || string.IsNullOrWhiteSpace(value)))
        {
            context.Result = new BadRequestObjectResult(new { message = "ln_sku is required." });
            return;
        }

        await next();
    }
}
