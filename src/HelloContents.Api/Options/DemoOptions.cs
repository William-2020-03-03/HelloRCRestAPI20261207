

namespace HelloContents.Api.Options;

public class FrequencyOptions
{
    public bool Enabled { get; set; } = true;
    public string Store { get; set; } = "Memory";
    public string RedisConnection { get; set; } = "localhost:6379";
    public int WindowSeconds { get; set; } = 60;
    public int IpLimit { get; set; } = 60;
    public int CustomerLimit { get; set; } = 20;
    public string[] BypassedCustomers { get; set; } = [];
}

public class HttpConcurrencyOptions
{
    public int PermitLimit { get; set; } = 2;
    public int QueueLimit { get; set; } = 4;
}

public class FetchOptions
{
    public string BaseUrl { get; set; } = "http://localhost:5090";

    public Dictionary<string, FetchLimit> Resources { get; set; } = new()
    {
        ["obligations"] = new(),
        ["subobligations"] = new(),
        ["alerts"] = new(),
        ["tools"] = new()
    };
}

public class FetchLimit
{
    public int ConcurrencyLimit { get; set; } = 2;
    public int BatchSize { get; set; } = 2;
}
