# name: 海龟历史行情
# desc: 拉取个股前复权日线 OHLC（依次尝试东财 / 腾讯接口），供海龟交易法则引擎计算 N、通道与历史回测
"""读取 {"code": "600519", "days": 1600}，输出 TurtlePriceSeries JSON。

a.d. 版本差异说明：
- akshare >= 1.20.46 把 stock_zh_a_hist 更名为 stock_zh_a_hist_em；
- 东财 push2 接口可能临时限流，因此失败后继续尝试腾讯日线接口 stock_zh_a_hist_tx。
两个接口都返回前复权日线：date / open / high / low / close / volume。
"""
from __future__ import annotations

import datetime as dt
import os
import sys
from typing import Any

# embeddable Python 的 ._pth 模式不会自动把脚本目录放进 sys.path
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import _arc_common as common


def pick_column(frame: Any, *names: str) -> str | None:
    columns = [str(c) for c in frame.columns]
    lower = {c.lower(): c for c in columns}
    for name in names:
        if name in columns:
            return name
        if name.lower() in lower:
            return lower[name.lower()]
    return None


def to_bars(frame: Any) -> list[dict[str, Any]]:
    if frame is None or len(frame) == 0:
        return []
    c_date = pick_column(frame, "日期", "date")
    c_open = pick_column(frame, "开盘", "open")
    c_close = pick_column(frame, "收盘", "close")
    c_high = pick_column(frame, "最高", "high")
    c_low = pick_column(frame, "最低", "low")
    c_volume = pick_column(frame, "成交量", "volume")
    if not all([c_date, c_open, c_close, c_high, c_low]):
        return []

    bars: list[dict[str, Any]] = []
    for _, row in frame.iterrows():
        o = common.num(row.get(c_open))
        c = common.num(row.get(c_close))
        h = common.num(row.get(c_high))
        l = common.num(row.get(c_low))
        if c <= 0 or h <= 0 or l <= 0 or h < l:
            continue
        date = str(row.get(c_date))[:10]
        bars.append({
            "date": date,
            "open": round(o if o > 0 else c, 2),
            "high": round(h, 2),
            "low": round(l, 2),
            "close": round(c, 2),
            "volume": round(common.num(row.get(c_volume)) if c_volume else 0.0, 0),
        })
    bars.sort(key=lambda b: b["date"])
    dedup: list[dict[str, Any]] = []
    for bar in bars:
        if dedup and dedup[-1]["date"] == bar["date"]:
            dedup[-1] = bar
        else:
            dedup.append(bar)
    return dedup


def lookup_name(module: Any, code: str) -> str:
    try:
        info = module.stock_individual_info_em(symbol=code)
        if info is None or len(info) == 0:
            return ""
        item_col = pick_column(info, "item", "项目") or str(info.columns[0])
        value_col = pick_column(info, "value", "值") or str(info.columns[-1])
        for _, row in info.iterrows():
            key = str(row.get(item_col) or "")
            if key in ("股票简称", "股票名称", "名称"):
                return str(row.get(value_col) or "").strip()
    except Exception as exc:  # noqa: BLE001
        common.log(f"股票简称获取失败: {exc}")
    return ""


def try_eastmoney(module: Any, code: str, start: str, end: str) -> tuple[list[dict[str, Any]], str]:
    fn = None
    for name in ("stock_zh_a_hist", "stock_zh_a_hist_em"):
        try:
            candidate = getattr(module, name, None)
        except Exception:  # noqa: BLE001  akshare 的 __getattr__ 会对更名接口抛 AttributeError
            candidate = None
        if callable(candidate):
            fn = candidate
            break
    if fn is None:
        raise RuntimeError("没有可用的 stock_zh_a_hist / stock_zh_a_hist_em")
    frame = fn(symbol=code, period="daily", start_date=start, end_date=end, adjust="qfq")
    return to_bars(frame), "eastmoney"


def try_tencent(module: Any, code: str, start: str, end: str) -> tuple[list[dict[str, Any]], str]:
    fn = getattr(module, "stock_zh_a_hist_tx", None)
    if not callable(fn):
        raise RuntimeError("没有可用的 stock_zh_a_hist_tx")
    prefix = "bj" if code.startswith(("4", "8", "9")) else ("sh" if code.startswith("6") else "sz")
    frame = fn(symbol=f"{prefix}{code}", start_date=start, end_date=end, adjust="qfq")
    return to_bars(frame), "tencent"


def main() -> None:
    request = common.read_input()
    code = common.code6(request.get("code"))
    if len(code) != 6 or not code.isdigit():
        common.emit(False, None, f"无效的股票代码：{request.get('code')}")
        return

    days = max(400, min(int(request.get("days") or 1600), 4000))
    end_day = dt.date.today()
    start_day = end_day - dt.timedelta(days=days)
    start = start_day.strftime("%Y%m%d")
    end = end_day.strftime("%Y%m%d")

    errors: list[str] = []

    # 1) Tushare 优先：配置了 data\config.json 的 tushareToken（经环境变量传入）时走 pro_bar 前复权日线。
    tushare_name = ""
    try:
        if common.tushare_pro() is not None:
            pro = common.tushare_pro()
            try:
                info = pro.stock_basic(ts_code=common.ts_code(code), fields="ts_code,name")
                if info is not None and len(info) > 0:
                    tushare_name = str(info.iloc[0].get("name") or "").strip()
            except Exception as exc:  # noqa: BLE001
                common.log(f"tushare 股票简称失败: {exc}")
            frame = common.tushare_history(code, start, end)
            bars = to_bars(frame)
            if len(bars) >= 60:
                if len(bars) > 1200:
                    bars = bars[-1200:]
                name = str(request.get("name") or "") or tushare_name
                common.emit(True, {
                    "code": code,
                    "name": name,
                    "source": "tushare",
                    "adjust": "qfq",
                    "note": f"tushare pro_bar 前复权日线 {len(bars)} 根",
                    "bars": bars,
                })
                return
            errors.append(f"tushare: 仅 {len(bars)} 根日线")
    except Exception as exc:  # noqa: BLE001
        common.log(f"tushare 日线失败，改用免费接口: {exc}")
        errors.append(f"tushare: {type(exc).__name__}")

    # 2) 免费接口回退：东财（tkshare / akshare）→ 腾讯日线。
    for label, runner in (("东财", try_eastmoney), ("腾讯", try_tencent)):
        # tkshare 与 akshare 都试：不同环境里可用接口不同。
        for module_name in ("tkshare", "akshare"):
            try:
                import importlib
                module = importlib.import_module(module_name)
            except Exception:  # noqa: BLE001
                continue
            try:
                bars, provider = runner(module, code, start, end)
                if len(bars) < 60:
                    errors.append(f"{module_name}/{label}: 仅 {len(bars)} 根日线")
                    continue
                # 只保留最近 1200 根，减少 JSON 体积；350 日均线与回测仍绰绰有余。
                if len(bars) > 1200:
                    bars = bars[-1200:]
                name = str(request.get("name") or "") or lookup_name(module, code)
                common.emit(True, {
                    "code": code,
                    "name": name,
                    "source": f"{module_name}-{provider}",
                    "adjust": "qfq",
                    "note": f"{module_name} {provider} 前复权日线 {len(bars)} 根",
                    "bars": bars,
                })
                return
            except Exception as exc:  # noqa: BLE001 逐个数据源回退
                common.log(f"{module_name}/{label} 失败: {exc}")
                errors.append(f"{module_name}/{label}: {type(exc).__name__}")

    common.emit(False, None, "所有行情接口都不可用：" + " | ".join(errors[:4]))


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:  # noqa: BLE001
        common.fail(exc)
