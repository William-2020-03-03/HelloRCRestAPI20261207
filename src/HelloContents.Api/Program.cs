using System.Threading.RateLimiting;
using HelloContents.Api.Clients;
using HelloContents.Api.Filters;
using HelloContents.Api.Middleware;
using HelloContents.Api.Options;
using HelloContents.Api.RateLimiting;
using HelloContents.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOptions<FrequencyOptions>().BindConfiguration("Frequency").Validate(x =>
{
    return x.Store is "Memory" or "Redis";
}, "Store must be Memory or Redis.").Validate(x =>
{
    return x.WindowSeconds > 0 && x.IpLimit > 0 && x.CustomerLimit > 0;
}, "Frequency values must be positive.").ValidateOnStart();
builder.Services.AddOptions<FetchOptions>().BindConfiguration("Downstream").Validate(x =>
{
    return new[]
    {
        "obligations",
        "subobligations",
        "alerts",
        "tools"
    }.All(key =>
    {
        return x.Resources.TryGetValue(key, out var limit) && limit.BatchSize > 0 && limit.ConcurrencyLimit > 0;
    });
}, "Each downstream resource needs positive batch and concurrency limits.").ValidateOnStart();
var concurrency = builder.Configuration.GetSection("HttpConcurrency").Get<HttpConcurrencyOptions>() ?? new();
if (concurrency.PermitLimit < 1 || concurrency.QueueLimit < 0)
{
    throw new InvalidOperationException("Invalid HTTP concurrency configuration.");
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IFrequencyStore>(services =>
{
    return services.GetRequiredService<IOptions<FrequencyOptions>>().Value.Store == "Redis" ? ActivatorUtilities.CreateInstance<RedisFrequencyStore>(services) : ActivatorUtilities.CreateInstance<MemoryFrequencyStore>(services);
});
builder.Services.AddScoped<DemoIdentity>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<DownstreamTaskGate>();
builder.Services.AddScoped<SubscribedContentsService>();
builder.Services.AddHttpClient<DownstreamClient>((services, client) =>
{
    client.BaseAddress = new Uri(services.GetRequiredService<IOptions<FetchOptions>>().Value.BaseUrl);
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddControllers(options =>
{
    options.Conventions.Add(new FeatureAuthorizationConvention());
    options.Filters.Add<RequestValidationFilter>();
    options.Filters.Add<FormatResponseFilter>();
});
builder.Services.Configure<ApiBehaviorOptions>(x =>
{
    x.SuppressModelStateInvalidFilter = true;
});
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("contents-concurrency", _ =>
    {
        return RateLimitPartition.GetConcurrencyLimiter("contents", _ =>
        {
            return new ConcurrencyLimiterOptions
            {
                PermitLimit = concurrency.PermitLimit,
                QueueLimit = concurrency.QueueLimit,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst
            };
        });
    });
    options.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.StatusCode = 503;
        await context.HttpContext.Response.WriteAsJsonAsync(new { message = "HTTP concurrency queue is full." }, ct);
    };
});
var app = builder.Build();
// 注册顺序就是请求进入的执行顺序。
app.UseMiddleware<ExceptionMiddleware>();
app.UseRouting();
app.UseMiddleware<FrequencyMiddleware>(false); // IP：认证之前。
app.UseRateLimiter(); // HTTP 并发槽位持有到后续处理结束。
app.UseMiddleware<DemoAuthenticationMiddleware>();
app.UseMiddleware<FrequencyMiddleware>(true); // CustomerId：认证之后。
app.MapGet("/health", () =>
{
    return Results.Ok(new { status = "ok" });
});
app.MapGet("/api/stats", (DemoIdentity identity, DownstreamTaskGate gate) =>
{
    return identity.CustomerId == "demo-user" ? Results.Ok(gate.Snapshot()) : Results.StatusCode(403);
});
app.MapControllers().RequireRateLimiting("contents-concurrency");
app.Run();
public partial class Program
{
}
