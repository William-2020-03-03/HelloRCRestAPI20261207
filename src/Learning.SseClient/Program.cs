using System.Text;
using System.Text.Json;
using Learning.SseClient;

Console.OutputEncoding = Encoding.UTF8;

// Ctrl+C 会取消 HTTP 请求和正在进行的读取。
using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

// 一个控制台进程同时启动 mock 服务端和客户端，无需启动其他项目。
await using var mockApi = MockRegulatorsApi.Create();

try
{
    await mockApi.StartAsync(cancellation.Token);
    var address = mockApi.Urls.Single();
    Console.WriteLine($"[Mock] Regulators API 已启动：{address}/api/regulators");

    using var httpClient = new HttpClient
    {
        BaseAddress = new Uri(address),
        Timeout = TimeSpan.FromSeconds(30)
    };
    var client = new RegulatorsSseClient(httpClient);
    var result = await client.ReadAsync(cancellation.Token);

    Console.WriteLine("\n[客户端] 合并后的结果：");
    var displayOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    Console.WriteLine(JsonSerializer.Serialize(result, displayOptions));

    // 仅因这份 mock 固定为单页三条，才可以这样验证演示结果。
    // 真实分页 API 的 TotalCount 可能是所有页的总数，不能照搬来校验单页。
    if (result.Data.Count != 3)
    {
        throw new InvalidDataException("演示结果不符合预期：应收到三条监管机构记录。");
    }
}
catch (OperationCanceledException)
{
    Console.WriteLine("[客户端] 请求或读取已取消，不能当成完整结果。");
    Environment.ExitCode = 1;
}
catch (Exception exception)
{
    Console.WriteLine($"[客户端] 读取失败：{exception.Message}");
    Environment.ExitCode = 1;
}
finally
{
    await mockApi.StopAsync(CancellationToken.None);
}
