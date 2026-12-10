import asyncio
import aiohttp
import json
from collections import Counter

from test_settings import AUTH_TOKEN, CUSTOMER_ID, build_url

URL = build_url(
    "/f/SubscribedContents/Content",
    token=AUTH_TOKEN,
    customerId=CUSTOMER_ID,
    ln_sku="7161"
)

TOTAL_REQUESTS = 210
REQUESTS_PER_SECOND = 5
INTERVAL = 1 / REQUESTS_PER_SECOND
MAX_CONCURRENT_REQUESTS = 10
TIMEOUT = aiohttp.ClientTimeout(total=60, sock_connect=10, sock_read=45)
HEADERS = {"Accept": "application/json"}

async def fetch(session, semaphore, i, results):
    try:
        async with semaphore:
            async with session.get(URL, headers=HEADERS) as response:
                status = response.status
            # Content responses can be tens of MB. For this rate-limit test,
            # do not download successful response bodies; read only small error bodies.
                text = await response.text() if status in (429, 500, 503) else ""

                print(f"{i}: {status}")

                if status == 500:
                    try:
                        data = json.loads(text)
                        print(f"🔥 500 -> code: {data.get('code')}, msg: {data.get('message')}")
                    except json.JSONDecodeError:
                        print(f"🔥 500 non-json: {text}")

                results.append(status)

    except asyncio.TimeoutError:
        print(f"{i}: ERROR timeout")
        results.append(None)
    except aiohttp.ClientError as error:
        print(f"{i}: ERROR {type(error).__name__}")
        results.append(None)


async def main():
    connector = aiohttp.TCPConnector(
        limit=MAX_CONCURRENT_REQUESTS,
        limit_per_host=MAX_CONCURRENT_REQUESTS,
        ttl_dns_cache=300,
    )
    semaphore = asyncio.Semaphore(MAX_CONCURRENT_REQUESTS)
    async with aiohttp.ClientSession(timeout=TIMEOUT, connector=connector) as session:
        results = []
        tasks = []

        loop = asyncio.get_running_loop()
        start_time = loop.time()

        for i in range(TOTAL_REQUESTS):
            # ✅ 计算“应该发起请求的时间点”
            scheduled_time = start_time + i * INTERVAL

            # 等到那个时间点再发
            await asyncio.sleep(max(0, scheduled_time - loop.time()))

            # ✅ 发请求（不等返回）
            task = asyncio.create_task(fetch(session, semaphore, i, results))
            tasks.append(task)

        # 等所有请求完成
        await asyncio.gather(*tasks)

    counter = Counter(results)

    print("\n=== 统计结果 ===")
    for k, v in sorted(counter.items(), key=lambda item: str(item[0])):
        print(f"{k}: {v}")


asyncio.run(main())
