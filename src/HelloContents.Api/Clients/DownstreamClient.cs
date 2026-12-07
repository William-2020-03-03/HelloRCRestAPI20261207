using HelloContents.Api.Models;
using Microsoft.AspNetCore.WebUtilities;

namespace HelloContents.Api.Clients;

public sealed class DownstreamClient(HttpClient http, IHttpContextAccessor accessor, ILogger<DownstreamClient> logger)
{
    public async Task<PageResponse> GetPageAsync(string resource, string sku, int page, int batchSize, CancellationToken cancellationToken)
    {
        var url = QueryHelpers.AddQueryString($"/data/{resource}", new Dictionary<string, string?> { ["ln_sku"] = sku, ["page"] = page.ToString(), ["pageSize"] = batchSize.ToString() });
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        // 仅用于复现慢查询和单类查询失败。
        foreach (var header in new[]
        {
            "X-Demo-Fail-Kind",
            "X-Demo-Delay-Ms"
        }

        )
        {
            if (accessor.HttpContext?.Request.Headers.TryGetValue(header, out var value) == true)
            {
                request.Headers.TryAddWithoutValidation(header, value.ToString());
            }
        }

        logger.LogInformation("Start {Resource} page {Page}", resource, page);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        var data = await response.Content.ReadFromJsonAsync<PageResponse>(cancellationToken) ?? throw new HttpRequestException("Downstream returned an empty response.");
        logger.LogInformation("Finish {Resource} page {Page}", resource, page);
        return data;
    }
}
