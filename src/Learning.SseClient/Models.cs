namespace Learning.SseClient;

// 教学版模型，只保留理解 SSE 合并所需的字段，并非真实 API 的完整契约。
public sealed class RegulatorsResponse
{
    public ResponseLinks Links { get; set; } = new();

    public ResponseMeta Meta { get; set; } = new();

    public List<Regulator> Data { get; set; } = [];
}

public sealed class ResponseLinks
{
    public string? Next { get; set; }
}

public sealed class ResponseMeta
{
    public int TotalCount { get; set; }
}

public sealed class Regulator
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
}
