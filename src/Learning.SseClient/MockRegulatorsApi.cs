using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Learning.SseClient;

public static class MockRegulatorsApi
{
    public static WebApplication Create()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();

        // 使用本机随机可用端口，避免与现有学习项目争抢端口。
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.MapGet("/api/regulators", WriteEventsAsync);
        return app;
    }

    private static async Task WriteEventsAsync(HttpContext context)
    {
        var cancellationToken = context.RequestAborted;
        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-cache";

        var regulators = new List<Regulator>
        {
            new Regulator { Id = "reg-1", Name = "示例监管机构 A" },
            new Regulator { Id = "reg-2", Name = "示例监管机构 B" },
            new Regulator { Id = "reg-3", Name = "示例监管机构 C" }
        };
        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        foreach (var regulator in regulators)
        {
            // 模拟真实接口：每个事件都有 Links、Meta，Data 中只有一条记录。
            var part = new RegulatorsResponse
            {
                Links = new ResponseLinks { Next = null },
                Meta = new ResponseMeta { TotalCount = regulators.Count },
                Data = [regulator]
            };

            // SSE 的每个 data 行要有前缀；这里的 JSON 不缩进，保持在一行。
            var json = JsonSerializer.Serialize(part, jsonOptions);
            await context.Response.WriteAsync($"data: {json}\n\n", cancellationToken);
            await context.Response.Body.FlushAsync(cancellationToken);

            // 仅用于演示，让你能看到客户端逐条收到事件。
            await Task.Delay(500, cancellationToken);
        }

        // 不发送 complete 事件，与目前真实接口一样。
        // 方法返回后，ASP.NET Core 结束本次 HTTP 响应，客户端最终读到 EOF。
    }
}
