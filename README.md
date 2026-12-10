# Hello Contents API：架构学习工程

一个从零编写的 ASP.NET Core 教学工程。用一个简单 Contents API 贯穿中间件、Filter、下游分页查询、并发控制与多种返回格式。所有数据都是虚构的，不依赖公司服务、凭据或代码。

## 先运行

需要 .NET 10 SDK（Visual Studio 2026 也可打开 `HelloContents.sln`）。在仓库根目录打开终端：

```powershell
dotnet restore HelloContents.sln
dotnet build HelloContents.sln
dotnet test HelloContents.sln
```

然后开两个终端，各执行一条，保持运行：

```powershell
# 终端 1：模拟下游，端口 5090
dotnet run --project src/HelloContents.MockDownstream
```

```powershell
# 终端 2：对外 API，端口 5080
dotnet run --project src/HelloContents.Api
```

第三个终端调用：

```powershell
curl.exe "http://localhost:5080/api/contents?ln_sku=1001" -H "X-Customer-Id: demo-user" -H "Authorization: Bearer demo-token"
```

也可以打开根目录 `requests.http`，逐个发送示例请求。浏览器直接打开 `/health` 可以检查服务是否启动；业务接口需要示例认证头。

## 独立运行 Regulators SSE 客户端示例

```powershell
dotnet run --project src/Learning.SseClient
```

也可以在 Visual Studio 中将 `Learning.SseClient` 设为启动项目，按 F5。
只需启动这一个控制台项目：它会在本机随机端口启动 mock API，再通过真正的 HTTP 请求读取 SSE，无需 Redis 或其他 API。

按下面的顺序阅读、打断点：

1. `src/Learning.SseClient/Program.cs`：启动 mock、创建 HttpClient、调用客户端、输出合并结果。按 Ctrl+C 可以取消。
2. `src/Learning.SseClient/MockRegulatorsApi.cs`：每隔约半秒发送一个事件，每个事件重复携带 Links、Meta，Data 只有一条记录。
3. `src/Learning.SseClient/RegulatorsSseClient.cs`：使用 ResponseHeadersRead 读取流；遇到空行就解析事件、合并 Data；ReadLineAsync 返回 null 表示响应流读完。
4. `src/Learning.SseClient/Models.cs`：简化的教学模型，并非真实 Regulators API 的完整契约。

正常运行会看到三次“收到完整事件”，随后出现 EOF 提示，最后输出包含三条记录的格式化 JSON。Links、Meta 保留第一份。

示例和当前真实接口一样，不发送 complete 事件。空行表示一个事件结束，EOF 表示本次响应流读完，二者不同。
网络错误、取消、非法 JSON，以及最后一个 data 事件缺少分隔空行会作为失败处理；但在事件之间提前结束，也可能读到 EOF，因此 EOF 不能单独证明业务数据完整。
mock 固定单页三条，只针对演示验证数量；真实 API 若有下一页，需要另发请求，不能直接拿所有页的 TotalCount 检查当前页数量。
逐条读取避免先缓存整份响应文本，但合并后的 Data 仍占用内存。

## 简单架构

```mermaid
flowchart TD
    User[客户端] --> Error[异常处理中间件]
    Error --> IP[IP 滑动窗口频次检查]
    IP --> Queue[HTTP ConcurrencyLimiter\n2 个执行槽位 + 4 个排队位置]
    Queue --> Auth[教学认证中间件]
    Auth --> Account[CustomerId 滑动窗口频次检查]
    Account --> Feature[Authorization Filter：功能权限]
    Feature --> Validation[Action Filter：请求参数]
    Validation --> Controller[ContentsController]
    Controller --> Service[SubscribedContentsService]
    Service --> Parallel[四类查询同时推进：Task.WhenAll]
    Parallel --> Gates[每类独立 SemaphoreSlim\n每次查询 2 条、最多同时查询 2 页]
    Gates --> Client[Typed HttpClient：异步 HTTP]
    Client --> Mock[MockDownstream：分页返回虚构数据]
    Mock --> Assembly[Service 按 ParentId 组装对象]
    Assembly --> Result[Controller 返回 ObjectResult]
    Result --> Format[Result Filter]
    Format --> JSON[JSON：交给 MVC]
    Format --> XML[XML：序列化后写响应]
    Format --> CSV[CSV：流式 ZIP]
    Format --> SSE[SSE：按 Topic 发送事件]
```

图中箭头表达调用和数据处理顺序。真正的中间件是嵌套调用：执行 `await next(context)` 后，会等后面处理完成才返回。因此 HTTP 并发槽位会覆盖查询、组装和响应写出；HTTP 限流器只绑定到 Contents Controller，`/health` 和 `/api/stats` 不占用这些槽位。

## 按这个顺序看代码

| 顺序 | 入口 | 学习重点 |
|---|---|---|
| 1 | `src/HelloContents.Api/Program.cs` | DI 注册、Singleton/Scoped、中间件顺序、Controller 路由 |
| 2 | `Middleware/RequestPipeline.cs` | `next` 与提前返回；IP 在认证前、账号在认证后；统一异常处理 |
| 3 | `RateLimiting/FrequencyStores.cs` | 单机滑动窗口、Redis Sorted Set、Lua 原子操作 |
| 4 | `Program.cs` 中 `AddRateLimiter` | 微软 HTTP 并发限流器、执行槽位、先进先出队列、503 |
| 5 | `Filters/RequestFilters.cs` | Authorization Filter、Action Filter、Convention 启动时挂载 Filter |
| 6 | `Controllers/ContentsController.cs` | Action 只调用 Service；返回对象不等于响应已经发完 |
| 7 | `Services/SubscribedContentsService.cs` | 四类数据查询、先查第一页获总数、其余分页用 `Task.WhenAll` 等待、父子关系组装 |
| 8 | `Services/DownstreamTaskGate.cs` | 共享 `SemaphoreSlim`、`WaitAsync`、`try/finally` 归还槽位 |
| 9 | `Clients/DownstreamClient.cs` | `IHttpClientFactory`、Typed Client、异步 HTTP、超时与取消 |
| 10 | `Filters/FormatResponseFilter.cs` | Result Filter、MVC 结果执行、JSON/XML、SSE；手写响应后不调用 `next` |
| 11 | `Serialization/CsvZipWriter.cs` | CSV 转义、ZIP 多文件、.NET 10 异步流写出 |
| 12 | `tests/HelloContents.Api.Tests` | 格式与内容检查、401/403/400/429/502/503、并发槽位释放 |

上表除 `Program.cs` 外的路径相对于 `src/HelloContents.Api`。

## 三种控制，分别管什么

| 机制 | 默认配置 | 作用范围 | 超过后怎样 |
|---|---|---|---|
| IP 频次 | 60 秒内 60 次 | 同一 IP 的 Contents 请求 | 429，认证不再执行 |
| CustomerId 频次 | 60 秒内 20 次 | 同一已认证账号的 Contents 请求 | 429，Controller 不再执行 |
| HTTP 并发 | 执行 2 个，等待 4 个 | 当前应用进程的 Contents 请求 | 队列也满时立即 503 |
| 下游任务并发 | 每类 2 个，BatchSize 2 | 当前进程所有请求共享，每类独立 | 异步等待空位 |

频次限制解决“一段时间来了多少次”；HTTP 并发限制解决“现在同时处理多少个请求”；任务并发限制解决“现在同时向下游发多少个分页查询”。通过上一层检查，不代表下一层一定有空位。

四类资源是 obligations、subobligations、alerts、tools。每类固定 6 条数据；先查第一页 2 条，再创建其余两页的任务。`BatchSize × ConcurrencyLimit` 只是这一类查询最多同时在途的大致记录数，不是完整响应记录上限。Obligations 占满自己的槽位，不影响 Alerts 的槽位。

所有分页任务都收到请求取消令牌。某类查询失败时，`Task.WhenAll` 等其他已启动任务结束，然后抛出异常；不会自动取消其他任务。下游 HTTP 失败由异常中间件转为 502；本示例没有自动重试，便于观察一次调用的执行过程。

## 请求与数据保持简单

- 业务参数只有 `ln_sku`，例如 `1001`。任意非空 SKU 都返回同一结构的虚构数据。
- `X-Customer-Id` 和 `Authorization` 用于演示身份认证。`demo-user` / `demo-token` 有访问权限；`limited-user` / `limited-token` 通过认证但无功能权限。
- Contents 根对象 3 个字段，Topic 3 个字段，Obligation 5 个字段，叶子对象 3 个字段。
- 父子层级：Contents → Topics → Obligations → SubObligations / Alerts / Tools。这里刻意简化：Alerts 和 Tools 只挂在 Obligation 下。
- `X-Demo-Delay-Ms`、`X-Demo-Fail-Kind` 是学习用故障开关，不是业务查询参数。

认证是故意简化的固定凭据判断，没有实现真实 OAuth/JWT，也没有连接真实客户权限服务。请求中自行填的 CustomerId 在认证之前不可信。

## 返回格式

| 请求头 | 返回 |
|---|---|
| 默认 | JSON |
| `X-Response-Format: xml` | XML |
| `X-Response-Format: csv` | ZIP，含 topics、obligations、subobligations、alerts、tools 五个 CSV |
| `Accept: text/event-stream` | SSE，两个 `topic` 事件，一个 `complete` 事件 |
| SSE + `X-Response-Format: xml` | SSE，每个事件的数据为 XML |
| SSE + `X-Response-Format: csv` | 仍返回 ZIP，CSV 分支优先 |

也支持简单的 `Accept: application/xml` 和 `Accept: text/csv` 选择；这是教学选择逻辑，没有实现完整的 Accept 权重协商。错误响应统一走 JSON。

SSE 是先查齐数据并组装，再按 Topic 发事件；不会让下游查询更早完成。XML 在内存中序列化。CSV ZIP 在生成时写入响应流，但业务对象依然已经在内存中；写一行 CSV 不代表网络一定立刻发送一个包，缓冲、压缩和网络层会合并数据。ZIP 使用异步 API 写正文，并通过 `Response.BodyWriter.AsStream` 兼容内部关闭 entry 时的同步尾部写入，并非所有内部操作都完全异步。两者都不等同于从数据库到客户端全链路流式处理。

## Redis 模式（可选）

默认 `Frequency:Store` 是 `Memory`，首次学习不需要安装 Redis。Memory 只用于单机演示，重启丢失，不跨进程共享，且本示例没有回收闲置身份的字典项。

如果已经安装 Docker，可在仓库根目录启动 Redis：

```powershell
docker compose up -d
dotnet run --project src/HelloContents.Api -- --Frequency:Store=Redis
```

Lua 使用 Redis 服务端时间，把清理过期记录、加入本次请求、计数放在同一个脚本里，避免并发请求插队导致计数不准确。每次尝试都记录，包括随后被拒绝的请求；只有 `count > limit` 才拒绝，所以配置 20 就允许前 20 次。不同类别、维度、身份使用不同 key。Redis 故障在本示例里返回 500，不自动降级放行。

`BypassedCustomers` 可配置豁免账号，只跳过账号频次，不会跳过 IP 检查、HTTP 并发控制或功能权限检查。IP 默认取连接地址，不信任任意客户端提供的 `X-Forwarded-For`；本地都从同一台电脑发送，所以共用一个 IP 计数。

## 动手观察

1. 先发默认 JSON 请求，对着 Controller → Service → Client → Mock 看日志。
2. 发 `requests.http` 中的慢请求，同时从另一个窗口调用 `/api/stats`，观察各类任务的 active 数。
3. 同时发送 7 个慢请求：默认最多 2 个执行、4 个排队，剩下的可能得到 503；实际取决于请求抵达时间。
4. 把 `CustomerLimit` 暂时改成 1，重启后连续发两次，观察第二次 429。把 `IpLimit` 改成 1 可单独观察认证前拒绝。
5. 故意让 Alerts 返回 500，观察其他种类查询仍然完成，最后对外返回 502。
6. 切换 XML、ZIP、SSE，断点看 Result Filter 哪些分支调用了 `next()`。

`/api/stats` 只显示下游信号量的当前快照，要求 demo-user 身份；它不是完整监控系统，也不统计 HTTP 排队人数。

可运行 `powershell -ExecutionPolicy Bypass -File scripts/Smoke.ps1`，脚本会编译并在临时本地端口启动两个真实进程，检查 HTTP、JSON/XML、ZIP、SSE 和下游失败映射，结束时关闭它自己启动的进程。

## 技术参考

- [ASP.NET Core Filter](https://learn.microsoft.com/aspnet/core/mvc/controllers/filters)
- [ASP.NET Core Rate Limiting Middleware](https://learn.microsoft.com/aspnet/core/performance/rate-limit)
- [SemaphoreSlim](https://learn.microsoft.com/dotnet/api/system.threading.semaphoreslim)
- [.NET 10 异步 ZIP API](https://learn.microsoft.com/dotnet/core/whats-new/dotnet-10/libraries#new-async-zip-apis)
- [StackExchange.Redis](https://stackexchange.github.io/StackExchange.Redis/)
