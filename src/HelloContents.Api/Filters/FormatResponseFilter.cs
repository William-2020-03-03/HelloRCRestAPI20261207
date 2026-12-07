using System.Text.Json;
using System.Xml.Serialization;
using HelloContents.Api.Models;
using HelloContents.Api.Serialization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace HelloContents.Api.Filters;

public sealed class FormatResponseFilter : IAsyncResultFilter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (context.Result is not ObjectResult { Value: ContentsResponse contents } result)
        {
            await next();
            return;
        }

        var request = context.HttpContext.Request;
        var response = context.HttpContext.Response;
        var ct = context.HttpContext.RequestAborted;
        var accept = request.Headers.Accept.ToString();
        var format = request.Headers["X-Response-Format"].ToString().ToLowerInvariant();
        if (string.IsNullOrEmpty(format))
        {
            format = accept.Contains("text/csv", StringComparison.OrdinalIgnoreCase) ? "csv" : accept.Contains("application/xml", StringComparison.OrdinalIgnoreCase) ? "xml" : "json";
        }

        if (format is not ("json" or "xml" or "csv"))
        {
            throw new Middleware.ApiException(400, "X-Response-Format must be json, xml or csv.");
        }

        // CSV 优先：该分支直接写 ZIP 响应，不进入 SSE 或 MVC 默认序列化。
        if (format == "csv")
        {
            response.ContentType = "application/zip";
            response.Headers.ContentDisposition = "attachment; filename=contents.zip";
            // ZIP 内部关闭 entry 时仍可能同步写尾部；PipeWriter 的 Stream 适配器兼容这部分写入。
            await using var output = response.BodyWriter.AsStream(leaveOpen: true);
            await CsvZipWriter.WriteAsync(contents, output, ct);
            return;
        }

        if (accept.Contains("text/event-stream", StringComparison.OrdinalIgnoreCase))
        {
            response.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache";
            context.HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            // 先聚合，再按 Topic 发事件；不是边查询下游边发数据。
            foreach (var topic in contents.Topics)
            {
                var chunk = new ContentsResponse
                {
                    LnSku = contents.LnSku,
                    Title = contents.Title,
                    Topics = [topic]
                };
                var payload = format == "xml" ? SerializeXml(chunk) : JsonSerializer.Serialize(chunk, JsonOptions);
                await response.WriteAsync("event: topic\n", ct);
                foreach (var line in payload.Replace("\r", "").Split('\n'))
                {
                    await response.WriteAsync($"data: {line}\n", ct);
                }

                await response.WriteAsync("\n", ct);
                await response.Body.FlushAsync(ct);
            }

            await response.WriteAsync("event: complete\ndata: done\n\n", ct);
            await response.Body.FlushAsync(ct);
            return;
        }

        if (format == "xml")
        {
            response.ContentType = "application/xml; charset=utf-8";
            // XML 教学示例先在内存序列化，再异步写 HTTP 响应。
            await response.WriteAsync(SerializeXml(contents), ct);
            return;
        }

        result.ContentTypes.Clear();
        result.ContentTypes.Add("application/json");
        await next(); // 交给 MVC 的 JSON Formatter 执行结果。
    }

    private static string SerializeXml(ContentsResponse value)
    {
        using var writer = new Utf8StringWriter();
        new XmlSerializer(typeof(ContentsResponse)).Serialize(writer, value);
        return writer.ToString();
    }

    private sealed class Utf8StringWriter : StringWriter
    {
        public override System.Text.Encoding Encoding
        {
            get
            {
                return System.Text.Encoding.UTF8;
            }
        }
    }
}
