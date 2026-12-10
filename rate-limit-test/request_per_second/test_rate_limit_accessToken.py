import asyncio
import json
from collections import Counter

import aiohttp

from test_settings import EMAIL, PASSWORD, build_url

URL = build_url("/f/Access/authtoken", email=EMAIL, password=PASSWORD)

TOTAL_REQUESTS = 210
REQUESTS_PER_SECOND = 5
INTERVAL = 1 / REQUESTS_PER_SECOND
MAX_CONCURRENT_REQUESTS = 10
TIMEOUT = aiohttp.ClientTimeout(total=60, sock_connect=10, sock_read=45)
HEADERS = {"Accept": "application/json"}


async def fetch(session, semaphore, request_number, results):
    try:
        async with semaphore:
            async with session.get(
                URL,
                headers=HEADERS,
            ) as response:
                status = response.status
                text = await response.text()

                print(f"{request_number}: {status}")

                if status == 500:
                    try:
                        data = json.loads(text)
                        print(f"500 -> code: {data.get('code')}, msg: {data.get('message')}")
                    except json.JSONDecodeError:
                        print(f"500 non-json: {text}")

                results.append(status)

    except asyncio.TimeoutError:
        print(f"{request_number}: ERROR timeout")
        results.append(None)
    except aiohttp.ClientError as error:
        print(f"{request_number}: ERROR {type(error).__name__}")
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

        for request_number in range(TOTAL_REQUESTS):
            scheduled_time = start_time + request_number * INTERVAL
            await asyncio.sleep(max(0, scheduled_time - loop.time()))

            task = asyncio.create_task(fetch(session, semaphore, request_number, results))
            tasks.append(task)

        await asyncio.gather(*tasks)

    print("\n=== Summary ===")
    for status, count in sorted(Counter(results).items(), key=lambda item: str(item[0])):
        print(f"{status}: {count}")


asyncio.run(main())
