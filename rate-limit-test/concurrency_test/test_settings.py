import os
from urllib.parse import urlencode


# 从当前终端读取配置，不把真实账号、密码和 token 提交到 Git。
API_BASE_URL = os.getenv("RC_API_BASE_URL", "")
AUTH_TOKEN = os.getenv("RC_API_TOKEN", "")
CUSTOMER_ID = os.getenv("RC_API_CUSTOMER_ID", "")
EMAIL = os.getenv("RC_API_EMAIL", "")
PASSWORD = os.getenv("RC_API_PASSWORD", "")


def build_url(path: str, **query_parameters: str) -> str:
    if not API_BASE_URL:
        raise ValueError("请先设置 RC_API_BASE_URL 环境变量。")

    missing = [name for name, value in query_parameters.items() if not value]
    if missing:
        raise ValueError("请通过环境变量配置请求参数：" + ", ".join(missing))

    url = f"{API_BASE_URL.rstrip('/')}/{path.lstrip('/')}"
    return f"{url}?{urlencode(query_parameters)}" if query_parameters else url
