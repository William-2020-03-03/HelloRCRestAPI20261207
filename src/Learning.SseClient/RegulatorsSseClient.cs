using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Learning.SseClient;

public sealed class RegulatorsSseClient
{
    private readonly HttpClient _httpClient;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    public RegulatorsSseClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<RegulatorsResponse> ReadAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/regulators");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        // 拿到响应头就开始读，不先把整份响应缓存在内存里。
        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentType?.MediaType != "text/event-stream")
        {
            throw new InvalidDataException("服务端没有返回 SSE 响应。");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var eventData = new StringBuilder();
        RegulatorsResponse? merged = null;

        while (true)
        {
            // 这里读的是一行文本，不是“一次网络收包”。StreamReader 会处理跨包的行。
            var line = await reader.ReadLineAsync(cancellationToken);

            if (line == null)
            {
                // null 表示整个响应流读完；空字符串则只是 SSE 事件的分隔空行。
                if (eventData.Length > 0)
                {
                    throw new InvalidDataException("响应已结束，但最后一个 SSE 事件缺少结尾空行。");
                }

                Console.WriteLine("[客户端] 读到 EOF：本次 HTTP 响应流读取结束。");
                break;
            }

            if (line.Length == 0)
            {
                if (eventData.Length > 0)
                {
                    var part = JsonSerializer.Deserialize<RegulatorsResponse>(
                        eventData.ToString(), _jsonOptions)
                        ?? throw new InvalidDataException("SSE 事件不是有效的响应对象。");

                    if (merged == null)
                    {
                        // Links、Meta 保留第一份，Data 则创建自己的合并集合。
                        merged = new RegulatorsResponse
                        {
                            Links = part.Links,
                            Meta = part.Meta
                        };
                    }

                    merged.Data.AddRange(part.Data);
                    Console.WriteLine($"[客户端] 收到完整事件：新增 {part.Data.Count} 条，累计 {merged.Data.Count} 条。");
                    eventData.Clear();
                }

                continue;
            }

            // 本例只需要 data 字段；注释心跳、event、id 等行会被忽略。
            // 同一个事件若有多个 data 行，需要用换行符把它们连接起来。
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                var value = line[5..];

                if (value.StartsWith(' '))
                {
                    value = value[1..];
                }

                eventData.Append(value);
                eventData.Append('\n');
            }
        }

        // 没有任何事件时返回空结果。EOF 本身不能证明业务数据一定完整。
        return merged ?? new RegulatorsResponse();
    }
}
