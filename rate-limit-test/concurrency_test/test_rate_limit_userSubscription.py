from test_settings import AUTH_TOKEN, CUSTOMER_ID, EMAIL, PASSWORD, build_url

import asyncio
import aiohttp
import json
from collections import Counter

URL = build_url("/f/UserSubscription/subscriptions", token=AUTH_TOKEN, customerId=CUSTOMER_ID)
TOTAL_REQUESTS = 50
CONCURRENCY = 5

sem = asyncio.Semaphore(CONCURRENCY)

async def fetch(session, i):
    async with sem:
        try:
            async with session.get(URL) as response:
                status = response.status
                text = await response.text()

                print(f"{i}: {status}")

                # 🚨 重点逻辑：当返回 500 时，解析 body
                if status == 500:
                    try:
                        data = json.loads(text)

                        code = data.get("code")
                        message = data.get("message")

                        print(f"🔥 500 detected -> backend code: {code}, message: {message}")

                    except Exception:
                        print(f"🔥 500 detected but response is not JSON: {text}")

                return status

        except Exception as e:
            print(f"{i}: ERROR {e}")
            return None


async def main():
    async with aiohttp.ClientSession() as session:
        tasks = [fetch(session, i) for i in range(TOTAL_REQUESTS)]
        results = await asyncio.gather(*tasks)

    counter = Counter(results)

    print("\n=== 统计结果 ===")
    for k, v in counter.items():
        print(f"{k}: {v}")


asyncio.run(main())