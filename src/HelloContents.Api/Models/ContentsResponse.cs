

namespace HelloContents.Api.Models;

// 每种对象只保留几个字段，重点是调用链和父子关系。
public class ContentsResponse
{
    public string LnSku { get; set; } = "";
    public string Title { get; set; } = "";
    public List<Topic> Topics { get; set; } = [];
}

public class Topic
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public List<Obligation> Obligations { get; set; } = [];
}

public class Obligation
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public List<ContentItem> SubObligations { get; set; } = [];
    public List<ContentItem> Alerts { get; set; } = [];
    public List<ContentItem> Tools { get; set; } = [];
}

public class ContentItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string ParentId { get; set; } = "";
}

public record PageResponse(List<ContentItem> Items, int TotalCount);
