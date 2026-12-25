"""StockNext 脚本公共工具。

约定：脚本从 stdin 读取一个 JSON 对象，把结果作为「一行 JSON 信封」写到 stdout：
    {"ok": true, "message": "", "data": {...}}
日志一律写 stderr，避免污染 C# 侧的解析。
"""
from __future__ import annotations

import datetime as dt
import json
import math
import os
import sys
import time
import traceback
from typing import Any

# 最近一次取数来源（tushare / tkshare / akshare），由 spot_snapshot / history_frame 更新。
LAST_SOURCE = "tkshare"
LAST_TRADE_DATE = ""
_TS_PRO: Any = None
_TS_TRIED = False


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


# 行情缓存有效期：同一天内重复刷新直接读 数据目录\cache，减少接口调用、断网时也能兜底。
CACHE_TTL_SECONDS = 6 * 3600


def cache_dir() -> str:
    """本地缓存目录：C# 侧通过 STOCKNEXT_DATA_DIR 传入数据目录；手动运行时回退到脚本上级目录的 cache。"""
    root = (os.environ.get("STOCKNEXT_DATA_DIR") or "").strip()
    if root:
        path = os.path.join(root, "cache")
    else:
        path = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "cache")
    try:
        os.makedirs(path, exist_ok=True)
    except OSError:
        pass
    return path


def _cache_fresh(path: str) -> bool:
    try:
        return os.path.exists(path) and (time.time() - os.path.getmtime(path)) < CACHE_TTL_SECONDS
    except OSError:
        return False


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


# ---------------------------------------------------------------------------
# Tushare Pro（可选）：配置了 token 时优先使用，接口稳定、限流更宽松。
# token 由 C# 侧从 data\config.json 读取后通过环境变量 TUSHARE_TOKEN 传入；
# 手动运行脚本时也可以先 set TUSHARE_TOKEN=...
# ---------------------------------------------------------------------------


def tushare_token() -> str:
    return (os.environ.get("TUSHARE_TOKEN") or os.environ.get("STOCKNEXT_TUSHARE_TOKEN") or "").strip()


def tushare_pro() -> Any:
    global _TS_PRO, _TS_TRIED
    if _TS_TRIED:
        return _TS_PRO
    _TS_TRIED = True
    token = tushare_token()
    if not token:
        return None
    try:
        import tushare as ts  # type: ignore
        _TS_PRO = ts.pro_api(token)
    except Exception as exc:  # noqa: BLE001
        log(f"tushare 初始化失败: {exc}")
        _TS_PRO = None
    return _TS_PRO


def ts_code(code: str) -> str:
    c = code6(code)
    if c.startswith("6"):
        return c + ".SH"
    if c.startswith(("0", "2", "3")):
        return c + ".SZ"
    if c.startswith(("4", "8", "9")):
        return c + ".BJ"
    return c + ".SH"


def latest_trade_date(pro: Any) -> str:
    end = dt.date.today()
    start = end - dt.timedelta(days=20)
    cal = pro.trade_cal(exchange="SSE", start_date=start.strftime("%Y%m%d"),
                        end_date=end.strftime("%Y%m%d"), is_open="1")
    today = end.strftime("%Y%m%d")
    dates = [str(d) for d in cal["cal_date"].tolist() if str(d) <= today]
    if not dates:
        raise RuntimeError("trade_cal 没有可用交易日")
    return max(dates)


def tushare_spot() -> Any:
    """用 Tushare daily + daily_basic + stock_basic 拼出与 akshare stock_zh_a_spot_em 同名的列。"""
    global LAST_SOURCE, LAST_TRADE_DATE
    pro = tushare_pro()
    if pro is None:
        return None
    import pandas as pd  # type: ignore

    trade_date = latest_trade_date(pro)
    LAST_SOURCE = "tushare"
    LAST_TRADE_DATE = trade_date
    cache_path = os.path.join(cache_dir(), f"tushare_spot_{trade_date}.csv")
    if _cache_fresh(cache_path):
        try:
            cached = pd.read_csv(cache_path, dtype={"代码": str})
            if len(cached) > 0:
                log(f"行情来源：tushare 本地缓存({trade_date}) {len(cached)} 只")
                return cached
        except Exception as exc:  # noqa: BLE001
            log(f"读取 tushare 本地缓存失败: {exc}")

    daily = pro.daily(trade_date=trade_date)
    if daily is None or len(daily) == 0:
        raise RuntimeError("tushare daily 返回空")
    basic = pro.daily_basic(trade_date=trade_date,
                            fields="ts_code,turnover_rate,volume_ratio,pe_ttm,pb,total_mv,circ_mv")
    info = pro.stock_basic(exchange="", list_status="L", fields="ts_code,name,industry")
    df = daily.merge(basic, on="ts_code", how="left").merge(info, on="ts_code", how="left")
    out = pd.DataFrame({
        "代码": df["ts_code"].astype(str).str.slice(0, 6),
        "名称": df["name"].fillna("").astype(str),
        "所属行业": df["industry"].fillna("未分类").astype(str),
        "最新价": df["close"].map(num),
        "涨跌幅": df["pct_chg"].map(num),
        "涨跌额": df["change"].map(num),
        "成交量": df["vol"].map(num),
        # tushare amount 单位为千元 → 元；total_mv / circ_mv 单位为万元 → 元
        "成交额": [num(v) * 1000.0 for v in df["amount"].tolist()],
        "最高": df["high"].map(num),
        "最低": df["low"].map(num),
        "今开": df["open"].map(num),
        "昨收": df["pre_close"].map(num),
        "换手率": df["turnover_rate"].map(num),
        "量比": df["volume_ratio"].map(num),
        "市盈率-动态": df["pe_ttm"].map(num),
        "市净率": df["pb"].map(num),
        "总市值": [num(v) * 10000.0 for v in df["total_mv"].tolist()],
        "流通市值": [num(v) * 10000.0 for v in df["circ_mv"].tolist()],
    })
    try:
        out.to_csv(cache_path, index=False, encoding="utf-8")
    except Exception as exc:  # noqa: BLE001
        log(f"写入 tushare 本地缓存失败: {exc}")
    return out


def spot_snapshot() -> Any:
    """全市场快照：Tushare 优先（需 token + tushare 包），否则回退 akshare / tkshare 东财接口。"""
    global LAST_SOURCE
    try:
        spot = tushare_spot()
        if spot is not None and len(spot) > 0:
            log(f"行情来源：tushare daily({LAST_TRADE_DATE}) {len(spot)} 只")
            return spot
    except Exception as exc:  # noqa: BLE001
        log(f"tushare 快照失败，改用 akshare: {exc}")
    tk = load_provider()
    spot = tk.stock_zh_a_spot_em()
    LAST_SOURCE = "tkshare" if "tkshare" in (getattr(tk, "__name__", "") or "") else "akshare"
    return spot


def tushare_history(code: str, start_date: str, end_date: str) -> Any:
    """Tushare 前复权日线，列名与 akshare 对齐：日期 / 开盘 / 收盘 / 最高 / 最低 / 成交量。"""
    pro = tushare_pro()
    if pro is None:
        return None
    import tushare as ts  # type: ignore
    import pandas as pd  # type: ignore

    c = code6(code)
    cache_path = os.path.join(cache_dir(), f"tushare_hist_{c}_{start_date}_{end_date}.csv")
    if _cache_fresh(cache_path):
        try:
            cached = pd.read_csv(cache_path, dtype={"日期": str})
            if len(cached) > 0:
                log(f"日线来源：tushare 本地缓存({c}) {len(cached)} 根")
                return cached
        except Exception as exc:  # noqa: BLE001
            log(f"读取 tushare 日线缓存失败: {exc}")

    frame = ts.pro_bar(ts_code=ts_code(code), adj="qfq", start_date=start_date, end_date=end_date)
    if frame is None or len(frame) == 0:
        return None
    out = frame.rename(columns={"trade_date": "日期", "open": "开盘", "close": "收盘",
                                "high": "最高", "low": "最低", "vol": "成交量"}).copy()
    out["日期"] = pd.to_datetime(out["日期"].astype(str), format="%Y%m%d", errors="coerce").dt.strftime("%Y-%m-%d")
    keep = [c for c in ("日期", "开盘", "收盘", "最高", "最低", "成交量") if c in out.columns]
    out = out[keep].dropna(subset=["日期"]).sort_values("日期").reset_index(drop=True)
    try:
        out.to_csv(cache_path, index=False, encoding="utf-8")
    except Exception as exc:  # noqa: BLE001
        log(f"写入 tushare 日线缓存失败: {exc}")
    return out


def history_frame(code: str, start_date: str, end_date: str) -> tuple[Any, str]:
    """前复权日线：Tushare → 东财（tkshare / akshare 新老接口）→ 腾讯。返回 (DataFrame, 来源)。"""
    try:
        frame = tushare_history(code, start_date, end_date)
        if frame is not None and len(frame) > 0:
            return frame, "tushare"
    except Exception as exc:  # noqa: BLE001
        log(f"tushare 日线失败（{code}）: {exc}")

    import importlib
    for module_name in ("tkshare", "akshare"):
        try:
            module = importlib.import_module(module_name)
        except Exception:  # noqa: BLE001
            continue
        for fn_name in ("stock_zh_a_hist", "stock_zh_a_hist_em"):
            try:
                fn = getattr(module, fn_name, None)
            except Exception:  # noqa: BLE001  akshare 更名接口会抛 AttributeError
                fn = None
            if not callable(fn):
                continue
            try:
                frame = fn(symbol=code, period="daily", start_date=start_date, end_date=end_date, adjust="qfq")
                if frame is not None and len(frame) > 0:
                    return frame, module_name
            except Exception as exc:  # noqa: BLE001
                log(f"{module_name}.{fn_name} 失败（{code}）: {exc}")

    # 腾讯接口兜底
    try:
        module = importlib.import_module("akshare")
        fn = getattr(module, "stock_zh_a_hist_tx", None)
        if callable(fn):
            prefix = "bj" if code.startswith(("4", "8", "9")) else ("sh" if code.startswith("6") else "sz")
            frame = fn(symbol=prefix + code, start_date=start_date, end_date=end_date, adjust="qfq")
            if frame is not None and len(frame) > 0:
                frame = frame.rename(columns={"date": "日期", "open": "开盘", "close": "收盘",
                                              "high": "最高", "low": "最低", "volume": "成交量"})
                return frame, "akshare-tencent"
    except Exception as exc:  # noqa: BLE001
        log(f"腾讯日线失败（{code}）: {exc}")
    return None, ""


def tushare_hot_sectors(spot: Any, top: int = 6) -> list[dict[str, Any]]:
    """按 Tushare 行业聚合强势板块与主力净流入（moneyflow 的 net_mf_amount，万元 → 亿元）。"""
    pro = tushare_pro()
    if pro is None or spot is None or len(spot) == 0 or not LAST_TRADE_DATE:
        return []
    import pandas as pd  # type: ignore

    inflow: dict[str, float] = {}
    try:
        flow = pro.moneyflow(trade_date=LAST_TRADE_DATE)
        if flow is not None and len(flow) > 0:
            codes = flow["ts_code"].astype(str).str.slice(0, 6).tolist()
            values = pd.to_numeric(flow["net_mf_amount"], errors="coerce").fillna(0.0).tolist()
            inflow = dict(zip(codes, values))
    except Exception as exc:  # noqa: BLE001
        log(f"tushare moneyflow 失败: {exc}")

    frame = spot.copy()
    frame["净流入"] = frame["代码"].map(lambda c: inflow.get(str(c), 0.0))
    result: list[dict[str, Any]] = []
    for industry, group in frame.groupby("所属行业"):
        if not industry or industry == "未分类":
            continue
        leader = group.sort_values("涨跌幅", ascending=False).iloc[0]
        result.append({
            "name": str(industry),
            "changePercent": round(sum(num(v) for v in group["涨跌幅"].tolist()) / max(1, len(group)), 2),
            "leaderCode": str(leader["代码"]),
            "leaderName": str(leader["名称"]),
            "netInflow": round(sum(num(v) for v in group["净流入"].tolist()) / 1e4, 1),
        })
    result.sort(key=lambda item: item["changePercent"], reverse=True)
    return result[:top]
