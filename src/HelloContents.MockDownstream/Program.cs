var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.MapGet("/health", () =>
{
    return Results.Ok(new { status = "ok" });
});
app.MapGet("/data/{resource}", async (string resource, string ln_sku, int page, int pageSize, HttpContext context, ILogger<Program> logger, CancellationToken ct) =>
{
    if (page < 1 || pageSize is < 1 or > 100 || !new[]
    {
        "obligations",
        "subobligations",
        "alerts",
        "tools"
    }.Contains(resource))
    {
        return Results.BadRequest();
    }

    var delay = int.TryParse(context.Request.Headers["X-Demo-Delay-Ms"], out var ms) ? Math.Clamp(ms, 0, 3000) : 200;
    logger.LogInformation("Begin {Resource}, page {Page}", resource, page);
    await Task.Delay(delay, ct);
    if (context.Request.Headers["X-Demo-Fail-Kind"] == resource)
    {
        return Results.Problem("Simulated downstream failure.", statusCode: 500);
    }

    var items = Enumerable.Range(1, 6).Select(i =>
    {
        return new
        {
            id = resource == "obligations" ? $"ob-{i}" : $"{resource}-{i}",
            title = $"{resource} {i}, SKU {ln_sku}",
            parentId = resource == "obligations" ? $"topic-{(i <= 3 ? 1 : 2)}" : $"ob-{i}"};
    }).ToList();
    logger.LogInformation("End {Resource}, page {Page}", resource, page);
    return Results.Ok(new { items = items.Skip((page - 1) * pageSize).Take(pageSize), totalCount = items.Count });
});
app.Run();
