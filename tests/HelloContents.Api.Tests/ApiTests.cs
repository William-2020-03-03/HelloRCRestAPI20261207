using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Xml.Linq;
using HelloContents.Api.Models;
using HelloContents.Api.Options;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HelloContents.Api.Tests;

public sealed class ApiTests
{
    [Theory]
    [InlineData("json", "application/json")]
    [InlineData("xml", "application/xml")]
    [InlineData("csv", "application/zip")]
    public async Task Formats_preserve_content(string format, string contentType)
    {
        using var factory = new DemoFactory();
        using var client = CreateClient(factory);
        client.DefaultRequestHeaders.Add("X-Response-Format", format);
        using var response = await client.GetAsync("/api/contents?ln_sku=1001");
        response.EnsureSuccessStatusCode();
        Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);
        if (format == "json")
        {
            var data = await response.Content.ReadFromJsonAsync<ContentsResponse>();
            Assert.Equal(6, data!.Topics.SelectMany(x =>
            {
                return x.Obligations;
            }).Count());
            Assert.All(data.Topics.SelectMany(x =>
            {
                return x.Obligations;
            }), o =>
            {
                Assert.Single(o.Alerts);
            });
        }
        else if (format == "xml")
        {
            var doc = XDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(6, doc.Descendants("Obligation").Count());
        }
        else
        {
            using var zip = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
            Assert.Equal(5, zip.Entries.Count);
            using var reader = new StreamReader(zip.GetEntry("obligations.csv")!.Open());
            var csv = await reader.ReadToEndAsync();
            Assert.Equal(7, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
            Assert.Contains("\"obligations 1, example\"", csv);
        }
    }

    [Fact]
    public async Task Sse_has_two_topic_events_and_a_completion_event()
    {
        using var factory = new DemoFactory();
        using var client = CreateClient(factory);
        client.DefaultRequestHeaders.Accept.ParseAdd("text/event-stream");
        var body = await client.GetStringAsync("/api/contents?ln_sku=1001");
        Assert.Equal(2, body.Split("event: topic").Length - 1);
        Assert.EndsWith("event: complete\ndata: done\n\n", body);
    }

    [Fact]
    public async Task Csv_takes_precedence_over_sse()
    {
        using var factory = new DemoFactory();
        using var client = CreateClient(factory);
        client.DefaultRequestHeaders.Accept.ParseAdd("text/event-stream");
        client.DefaultRequestHeaders.Add("X-Response-Format", "csv");
        using var response = await client.GetAsync("/api/contents?ln_sku=1001");
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("", "", "/api/contents?ln_sku=1001", 401)]
    [InlineData("limited-user", "limited-token", "/api/contents?ln_sku=1001", 403)]
    [InlineData("demo-user", "demo-token", "/api/contents", 400)]
    public async Task Invalid_requests_stop_at_the_correct_layer(string customer, string token, string url, int status)
    {
        using var factory = new DemoFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Customer-Id", customer);
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        using var response = await client.GetAsync(url);
        Assert.Equal(status, (int)response.StatusCode);
    }

    [Fact]
    public async Task Customer_frequency_allows_exactly_the_configured_limit()
    {
        using var factory = new DemoFactory(customerLimit: 1);
        using var client = CreateClient(factory);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/contents?ln_sku=1001")).StatusCode);
        // MVC 也接受尾部斜杠，不能因此绕过频次限制。
        Assert.Equal((HttpStatusCode)429, (await client.GetAsync("/api/contents/?ln_sku=1001")).StatusCode);
    }

    [Fact]
    public async Task Downstream_failure_becomes_502()
    {
        using var factory = new DemoFactory(fail: true);
        using var client = CreateClient(factory);
        Assert.Equal(HttpStatusCode.BadGateway, (await client.GetAsync("/api/contents?ln_sku=1001")).StatusCode);
    }

    [Fact]
    public async Task Full_concurrency_capacity_rejects_with_503()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var factory = new DemoFactory(entered: entered, release: release);
        using var client = CreateClient(factory);
        var first = client.GetAsync("/api/contents?ln_sku=1001");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/contents?ln_sku=1001")).StatusCode);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal(HttpStatusCode.OK, (await first).StatusCode);
    }

    private static HttpClient CreateClient(DemoFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Customer-Id", "demo-user");
        client.DefaultRequestHeaders.Authorization = new("Bearer", "demo-token");
        return client;
    }

    private sealed class DemoFactory(int customerLimit = 100, bool fail = false, TaskCompletionSource? entered = null, TaskCompletionSource? release = null) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("HttpConcurrency:PermitLimit", "1");
            builder.UseSetting("HttpConcurrency:QueueLimit", "0");
            builder.ConfigureTestServices(services =>
            {
                services.Configure<FrequencyOptions>(x =>
                {
                    x.IpLimit = 100;
                    x.CustomerLimit = customerLimit;
                    x.Store = "Memory";
                });
                services.AddHttpClient<HelloContents.Api.Clients.DownstreamClient>().ConfigurePrimaryHttpMessageHandler(() =>
                {
                    return new FakeDownstream(fail, entered, release);
                });
            });
        }
    }

    private sealed class FakeDownstream(bool fail, TaskCompletionSource? entered, TaskCompletionSource? release) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            entered?.TrySetResult();
            if (release != null)
            {
                await release.Task.WaitAsync(ct);
            }

            var kind = request.RequestUri!.AbsolutePath.Split('/').Last();
            if (fail && kind == "alerts")
            {
                return new(HttpStatusCode.InternalServerError);
            }

            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(request.RequestUri.Query);
            var page = int.Parse(query["page"].ToString());
            var batch = int.Parse(query["pageSize"].ToString());
            var items = Enumerable.Range(1, 6).Skip((page - 1) * batch).Take(batch).Select(i =>
            {
                return new ContentItem
                {
                    Id = kind == "obligations" ? $"ob-{i}" : $"{kind}-{i}",
                    Title = $"{kind} {i}, example",
                    ParentId = kind == "obligations" ? $"topic-{(i <= 3 ? 1 : 2)}" : $"ob-{i}"};
            }).ToList();
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new PageResponse(items, 6))
            };
        }
    }
}
