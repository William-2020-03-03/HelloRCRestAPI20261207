RC REST API 限流压测脚本

目录：
- concurrency_test：使用 asyncio.Semaphore 控制并发请求数量。
- request_per_second：按时间间隔安排请求，同时限制最大并发数。
- 两类脚本都通过 Counter 汇总 HTTP 状态码；None 表示客户端请求异常。

安装依赖（需要本机 Python 3）：
py -m pip install -r rate-limit-test/requirements.txt

在 PowerShell 当前终端配置目标环境和测试账号：
$env:RC_API_BASE_URL = "https://your-test-api.example.com"
$env:RC_API_TOKEN = "your-test-token"
$env:RC_API_CUSTOMER_ID = "your-test-customer-id"

AccessToken 脚本还需要：
$env:RC_API_EMAIL = "your-test-email@example.com"
$env:RC_API_PASSWORD = "your-test-password"

运行示例（只对获准的测试环境运行）：
py rate-limit-test/request_per_second/test_rate_limit_regulators.py
py rate-limit-test/concurrency_test/test_rate_limit_regulators.py

运行前检查各脚本的 URL 路径、参数、TOTAL_REQUESTS、CONCURRENCY 或
REQUESTS_PER_SECOND、MAX_CONCURRENT_REQUESTS。原有配置值保留，
如脚本的 CONCURRENCY 为 1，则表示串行请求，需要自行调整才能测试更高并发。
路径面向原 RC API，不是本仓库教学 API 的路由；两者不能直接互换。
Concurrency Content(s) 脚本中的 ln_sku 已替换为教学值 1001，实际运行请自行配置。

部分定速脚本及 mandates_gpt_best 仅检查成功响应头，不完整下载成功响应体，
用于观察限流状态，不代表整个大响应的下载性能或完整请求吞吐量。
每秒请求数是计划发送速率，实际发送速率也会受并发槽位和服务响应时间影响。

真实凭据从环境变量读取；响应样本和 __pycache__ 不提交。
原始本地文件备份在仓库忽略目录 .local/rate-limit-test-original/rate-limit-test。
不要把该备份或填有真实凭据的配置加入 Git。
