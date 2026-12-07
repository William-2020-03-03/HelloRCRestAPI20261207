using HelloContents.Api.Clients;
using HelloContents.Api.Models;
using HelloContents.Api.Options;
using Microsoft.Extensions.Options;

namespace HelloContents.Api.Services;

public sealed class SubscribedContentsService(DownstreamClient client, DownstreamTaskGate gate, IOptions<FetchOptions> options)
{
    public async Task<ContentsResponse> GetAsync(string sku, CancellationToken cancellationToken)
    {
        // 调用异步方法就开始执行；WhenAll 负责等待，不负责创建线程。
        var obligations = FetchPagedDataAsync("obligations", sku, cancellationToken);
        var subObligations = FetchPagedDataAsync("subobligations", sku, cancellationToken);
        var alerts = FetchPagedDataAsync("alerts", sku, cancellationToken);
        var tools = FetchPagedDataAsync("tools", sku, cancellationToken);
        await Task.WhenAll(obligations, subObligations, alerts, tools);
        // 全部查询完成后，按 ParentId 组装返回对象。
        var subsByParent = (await subObligations).ToLookup(x =>
        {
            return x.ParentId;
        });
        var alertsByParent = (await alerts).ToLookup(x =>
        {
            return x.ParentId;
        });
        var toolsByParent = (await tools).ToLookup(x =>
        {
            return x.ParentId;
        });
        return new ContentsResponse
        {
            LnSku = sku,
            Title = "Hello Contents",
            Topics = (await obligations).GroupBy(x =>
            {
                return x.ParentId;
            }).Select(topic =>
            {
                return new Topic
                {
                    Id = topic.Key,
                    Title = $"Topic {topic.Key}",
                    Obligations = topic.Select(item =>
                    {
                        return new Obligation
                        {
                            Id = item.Id,
                            Title = item.Title,
                            SubObligations = subsByParent[item.Id].ToList(),
                            Alerts = alertsByParent[item.Id].ToList(),
                            Tools = toolsByParent[item.Id].ToList()
                        };
                    }).ToList()
                };
            }).ToList()
        };
    }

    private async Task<List<ContentItem>> FetchPagedDataAsync(string resource, string sku, CancellationToken ct)
    {
        var batchSize = options.Value.Resources[resource].BatchSize;
        Task<PageResponse> Fetch(int page)
        {
            return gate.RunAsync(resource, () =>
            {
                return client.GetPageAsync(resource, sku, page, batchSize, ct);
            }, ct);
        }

        // 第一页告诉我们总数；之后的分页任务可以同时推进。
        var first = await Fetch(1);
        var pageCount = (int)Math.Ceiling((double)first.TotalCount / batchSize);
        var remainingTasks = Enumerable.Range(2, Math.Max(0, pageCount - 1)).Select(Fetch);
        var remaining = await Task.WhenAll(remainingTasks);
        return first.Items.Concat(remaining.SelectMany(x =>
        {
            return x.Items;
        })).ToList();
    }
}
