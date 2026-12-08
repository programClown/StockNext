"""StockNext 脚本公共工具。

约定：脚本从 stdin 读取一个 JSON 对象，把结果作为「一行 JSON 信封」写到 stdout：
    {"ok": true, "message": "", "data": {...}}
日志一律写 stderr，避免污染 C# 侧的解析。
"""
from __future__ import annotations

import json
import math
import sys
import traceback
from typing import Any


def read_input() -> dict[str, Any]:
    raw = sys.stdin.read().strip()
    if not raw:
        return {}
    try:
        value = json.loads(raw)
        return value if isinstance(value, dict) else {}
    except json.JSONDecodeError as exc:
        log(f"stdin JSON 解析失败: {exc}")
        return {}


def emit(ok: bool, data: Any = None, message: str = "") -> None:
    print(json.dumps({"ok": ok, "message": message, "data": data if data is not None else {}},
                     ensure_ascii=False))


def fail(exc: BaseException) -> None:
    log(traceback.format_exc())
    emit(False, None, f"{type(exc).__name__}: {exc}")


def log(message: str) -> None:
    print(message, file=sys.stderr, flush=True)


def num(value: Any, default: float = 0.0) -> float:
    try:
        result = float(value)
        if math.isnan(result) or math.isinf(result):
            return default
        return result
    except (TypeError, ValueError):
        return default


def code6(value: Any) -> str:
    text = str(value or "").strip()
    if "." in text:
        text = text.split(".")[0]
    return text.zfill(6) if text.isdigit() else text


def signals_of(price: float, ma20: float, rsi: float, volume_ratio: float, change: float) -> list[str]:
    result: list[str] = []
    if ma20 and price >= ma20 and change > 0:
        result.append("多头")
    if rsi and rsi < 32:
        result.append("超卖")
    elif rsi and rsi > 72:
        result.append("超买")
    if volume_ratio >= 1.8:
        result.append("放量")
    if change >= 5:
        result.append("强势")
    return result or ["观察"]


def rsi(closes: list[float], period: int = 14) -> float:
    if len(closes) <= period:
        return 50.0
    gains = 0.0
    losses = 0.0
    for index in range(len(closes) - period, len(closes)):
        change = closes[index] - closes[index - 1]
        if change >= 0:
            gains += change
        else:
            losses -= change
    if losses == 0:
        return 100.0
    rs = (gains / period) / (losses / period)
    return round(100 - 100 / (1 + rs), 1)


def load_provider():
    """优先 tkshare，其次 akshare（两者 A 股接口同名，字段一致）。"""
    import importlib
    errors = []
    for name in ("tkshare", "akshare"):
        try:
            return importlib.import_module(name)
        except Exception as exc:  # noqa: BLE001
            errors.append(f"{name}: {exc}")
    raise RuntimeError("需要 tkshare 或 akshare；请在「Python 脚本」页一键安装依赖。" + " | ".join(errors))


# 旧脚本可能仍调用 load_tkshare
load_tkshare = load_provider
