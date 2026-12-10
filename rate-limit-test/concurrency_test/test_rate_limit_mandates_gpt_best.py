from test_settings import AUTH_TOKEN, CUSTOMER_ID, EMAIL, PASSWORD, build_url

import asyncio
import aiohttp
import json
from collections import Counter

URL = build_url("/f/Mandates/mandates", token=AUTH_TOKEN, customerId=CUSTOMER_ID)
TOTAL_REQUESTS = 45
CONCURRENCY = 45

sem = asyncio.Semaphore(CONCURRENCY)


async def fetch(session, i, results):
    async with sem:
        try:
            async with session.get(URL) as response:
                status = response.status
                print(f"{i}: {status}")

                if status == 500:
                    try:
                        # ✅ 500 时才完整读取（因为你确认很小）
                        text = await response.text()
                        data = json.loads(text)

                        print(
                            f"🔥 500 -> code: {data.get('code')}, msg: {data.get('message')}"
                        )

                    except Exception:
                        print(f"🔥 500 non-json: {text[:200]}")

                else:
                    # ✅ 关键：不读大 body，直接释放
                    response.release()

                results.append(status)

        except Exception as e:
            print(f"{i}: ERROR {e}")
            results.append(None)


async def main():
    timeout = aiohttp.ClientTimeout(total=120)

    async with aiohttp.ClientSession(timeout=timeout) as session:
        results = []

        # 🚀 一次性并发 45 个
        tasks = [
            asyncio.create_task(fetch(session, i, results))
            for i in range(TOTAL_REQUESTS)
        ]

        await asyncio.gather(*tasks)

    counter = Counter(results)

    print("\n=== 统计结果 ===")
    for k, v in counter.items():
        print(f"{k}: {v}")


if __name__ == "__main__":
    asyncio.run(main())