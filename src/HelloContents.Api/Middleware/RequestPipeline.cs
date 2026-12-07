using Microsoft.Extensions.Options;
using HelloContents.Api.Options;
using HelloContents.Api.RateLimiting;

namespace HelloContents.Api.Middleware;

public sealed class DemoIdentity
{
    public string? CustomerId { get; set; }

    public bool IsAuthenticated
    {
        get
        {
            return CustomerId != null;
        }
    }
}

public static class RequestScope
{
    public static bool IsContents(HttpContext context)
    {
        return string.Equals(context.Request.Path.Value?.TrimEnd('/'), "/api/contents", StringComparison.OrdinalIgnoreCase);
    }
}

public class ApiException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException)when (context.RequestAborted.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Request failed: {Path}", context.Request.Path);
            if (context.Response.HasStarted)
            {
                throw;
            }

            context.Response.Clear();
            context.Response.StatusCode = exception switch
            {
                ApiException api => api.StatusCode,
                HttpRequestException => StatusCodes.Status502BadGateway,
                TimeoutException or TaskCanceledException => StatusCodes.Status504GatewayTimeout,
                _ => StatusCodes.Status500InternalServerError
            };
            await context.Response.WriteAsJsonAsync(new { message = exception is ApiException ? exception.Message : "Request failed. See server logs.", traceId = context.TraceIdentifier });
        }
    }
}

// 教学用身份认证，不是生产级 token 校验。
public sealed class DemoAuthenticationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, DemoIdentity identity)
    {
        if (!context.Request.Path.StartsWithSegments("/api"))
        {
            await next(context);
            return;
        }

        var customer = context.Request.Headers["X-Customer-Id"].ToString();
        var token = context.Request.Headers.Authorization.ToString();
        var valid = (customer == "demo-user" && token == "Bearer demo-token") || (customer == "limited-user" && token == "Bearer limited-token");
        if (!valid)
        {
            throw new ApiException(401, "Invalid demo credentials.");
        }

        identity.CustomerId = customer;
        await next(context);
    }
}

public sealed class FrequencyMiddleware(RequestDelegate next, bool authenticatedStage)
{
    public async Task InvokeAsync(HttpContext context, DemoIdentity identity, IFrequencyStore store, IOptions<FrequencyOptions> options, ILogger<FrequencyMiddleware> logger)
    {
        var config = options.Value;
        if (!RequestScope.IsContents(context) || !config.Enabled)
        {
            await next(context);
            return;
        }

        if (authenticatedStage && (!identity.IsAuthenticated || config.BypassedCustomers.Contains(identity.CustomerId)))
        {
            await next(context);
            return;
        }

        var dimension = authenticatedStage ? "CustomerId" : "IP";
        var value = authenticatedStage ? identity.CustomerId! : context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var limit = authenticatedStage ? config.CustomerLimit : config.IpLimit;
        var count = await store.IncrementAsync($"contents:{dimension}:{value}", TimeSpan.FromSeconds(config.WindowSeconds));
        if (count > limit)
        {
            // IP 阶段身份尚未验证；日志中的 header 只作为线索，不能当成可信身份。
            logger.LogWarning("Frequency rejected: {Dimension}={Identity}; claimed customer={ClaimedCustomer}", dimension, value, context.Request.Headers["X-Customer-Id"].ToString());
            context.Response.StatusCode = 429;
            await context.Response.WriteAsJsonAsync(new { message = $"{dimension} frequency limit reached." });
            return; // 不调用 next，后续中间件不执行。
        }

        await next(context);
    }
}
