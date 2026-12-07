using System.IO.Compression;
using System.Text;
using HelloContents.Api.Models;

namespace HelloContents.Api.Serialization;

public static class CsvZipWriter
{
    public static async Task WriteAsync(ContentsResponse contents, Stream output, CancellationToken ct)
    {
        // .NET 10 异步 ZIP API；不先把整个 ZIP 放进 MemoryStream。
        await using var archive = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8, cancellationToken: ct);
        var obligations = contents.Topics.SelectMany(t =>
        {
            return t.Obligations;
        }).ToList();
        await WriteEntryAsync(archive, "topics.csv", contents.Topics.Select(t =>
        {
            return new ContentItem
            {
                Id = t.Id,
                Title = t.Title,
                ParentId = contents.LnSku
            };
        }), ct);
        await WriteEntryAsync(archive, "obligations.csv", contents.Topics.SelectMany(t =>
        {
            return t.Obligations.Select(o =>
            {
                return new ContentItem
                {
                    Id = o.Id,
                    Title = o.Title,
                    ParentId = t.Id
                };
            });
        }), ct);
        await WriteEntryAsync(archive, "subobligations.csv", obligations.SelectMany(o =>
        {
            return o.SubObligations;
        }), ct);
        await WriteEntryAsync(archive, "alerts.csv", obligations.SelectMany(o =>
        {
            return o.Alerts;
        }), ct);
        await WriteEntryAsync(archive, "tools.csv", obligations.SelectMany(o =>
        {
            return o.Tools;
        }), ct);
    }

    private static async Task WriteEntryAsync(ZipArchive archive, string name, IEnumerable<ContentItem> items, CancellationToken ct)
    {
        var entry = archive.CreateEntry(name);
        await using var stream = await entry.OpenAsync(ct);
        // Writer 只负责刷新文本；底层 ZIP entry 由上面的 await using 关闭。
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
        await writer.WriteLineAsync("Id,Title,ParentId".AsMemory(), ct);
        foreach (var item in items)
        {
            await writer.WriteLineAsync($"{Escape(item.Id)},{Escape(item.Title)},{Escape(item.ParentId)}".AsMemory(), ct);
        }

        await writer.FlushAsync(ct);
    }

    public static string Escape(string value)
    {
        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
