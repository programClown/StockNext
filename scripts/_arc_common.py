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

# 最近一次成功取数来源（tushare / tkshare / akshare），由 spot_snapshot / history_frame 更新。
LAST_SOURCE = "tkshare"
LAST_TRADE_DATE = ""
# 腾讯实时行情覆盖快照后的最新报价时间（yyyy-MM-dd HH:mm），供报告 / 日志标注。
LAST_REALTIME_TIME = ""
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
    """用 Tushare daily + daily_basic + stock_basic 拼出与 akshare stock_zh_a_spot_em 同名的列。

    当天盘前 / 盘中 / 晚间数据可能还没入库：从最近几个交易日往前找，直到 daily 返回非空，
    并优先读取本地 tushare_spot_<日期>.csv 缓存。
    """
    global LAST_SOURCE, LAST_TRADE_DATE
    pro = tushare_pro()
    if pro is None:
        return None
    import pandas as pd  # type: ignore

    end = dt.date.today()
    start = end - dt.timedelta(days=24)
    candidates: list[str] = []
    try:
        cal = pro.trade_cal(exchange="SSE", start_date=start.strftime("%Y%m%d"),
                            end_date=end.strftime("%Y%m%d"), is_open="1")
        today = end.strftime("%Y%m%d")
        candidates = sorted([str(d) for d in cal["cal_date"].tolist() if str(d) <= today],
                            reverse=True)[:6]
    except Exception as exc:  # noqa: BLE001
        log(f"tushare trade_cal 失败，改用最近交易日探测: {exc}")
    if not candidates:
        try:
            candidates = [latest_trade_date(pro)]
        except Exception as exc:  # noqa: BLE001
            log(f"tushare 最近交易日获取失败: {exc}")
            return None

    # 先查最近的本地缓存（同一天内重复刷新不重复请求接口）。
    for day in candidates:
        path = os.path.join(cache_dir(), f"tushare_spot_{day}.csv")
        if _cache_fresh(path):
            try:
                cached = pd.read_csv(path, dtype={"代码": str})
                if len(cached) > 0:
                    LAST_SOURCE = "tushare"
                    LAST_TRADE_DATE = day
                    log(f"行情来源：tushare 本地缓存({day}) {len(cached)} 只")
                    return cached
            except Exception as exc:  # noqa: BLE001
                log(f"读取 tushare 本地缓存失败: {exc}")

    trade_date = ""
    daily = None
    for day in candidates:
        try:
            frame = pro.daily(trade_date=day)
        except Exception as exc:  # noqa: BLE001
            log(f"tushare daily({day}) 失败: {exc}")
            continue
        if frame is not None and len(frame) > 0:
            daily = frame
            trade_date = day
            break
    if daily is None or len(daily) == 0:
        raise RuntimeError("tushare daily 最近交易日返回空")

    LAST_SOURCE = "tushare"
    LAST_TRADE_DATE = trade_date
    cache_path = os.path.join(cache_dir(), f"tushare_spot_{trade_date}.csv")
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
    """全市场快照：Tushare 优先（需 token + tushare 包）→ 新浪实时行情 → akshare / tkshare 东财接口。

    Tushare daily 是收盘后的日线数据（盘中拿到的是上一交易日），因此拿到日线快照后再用
    腾讯实时行情（qt.gtimg.cn）覆盖价格、涨跌、成交额、换手、量比、市值等实时字段；
    覆盖失败时保留 Tushare 日线快照。未配置 Token 或 Tushare 不可用时，改走新浪行情中心
    分页接口（不经过东财 push2，不受其限流影响）。全部失败才报错，不回退演示数据。
    """
    global LAST_SOURCE
    try:
        spot = tushare_spot()
        if spot is not None and len(spot) > 0:
            log(f"行情来源：tushare daily({LAST_TRADE_DATE}) {len(spot)} 只")
            LAST_SOURCE = "tushare"
            try:
                spot = overlay_tencent_realtime(spot)
            except Exception as exc:  # noqa: BLE001
                log(f"腾讯实时行情覆盖失败，使用 Tushare 日线快照: {exc}")
            return spot
    except Exception as exc:  # noqa: BLE001
        log(f"tushare 快照失败，改用新浪实时行情: {exc}")

    try:
        spot = sina_spot()
        if spot is not None and len(spot) > 0:
            LAST_SOURCE = "sina"
            log(f"行情来源：新浪实时行情 {len(spot)} 只")
            return spot
    except Exception as exc:  # noqa: BLE001
        log(f"新浪实时行情失败，改用东财接口: {exc}")

    tk = load_provider()
    spot = tk.stock_zh_a_spot_em()
    LAST_SOURCE = "tkshare" if "tkshare" in (getattr(tk, "__name__", "") or "") else "akshare"
    return spot


def _sina_spot_page(page: int, num: int = 100, timeout: float = 12.0) -> list[dict[str, Any]]:
    import urllib.request

    url = ("https://vip.stock.finance.sina.com.cn/quotes_service/api/json_v2.php/"
           f"Market_Center.getHQNodeData?page={page}&num={num}&sort=symbol&asc=1&node=hs_a&symbol=&_s_r_a=page")
    request = urllib.request.Request(url, headers={
        "User-Agent": "Mozilla/5.0 StockNext",
        "Referer": "https://finance.sina.com.cn",
    })
    raw = urllib.request.urlopen(request, timeout=timeout).read().decode("gbk", "ignore").strip()
    if not raw or raw in ("null", "[]"):
        return []
    data = json.loads(raw)
    return data if isinstance(data, list) else []


def sina_spot() -> Any:
    """全市场实时行情（新浪行情中心 hs_a 分页；不依赖 Tushare Token，也不经过东财 push2 限流）。"""
    from concurrent.futures import ThreadPoolExecutor
    import pandas as pd  # type: ignore

    def safe_page(page: int) -> list[dict[str, Any]]:
        try:
            return _sina_spot_page(page)
        except Exception as exc:  # noqa: BLE001
            log(f"新浪行情第 {page} 页失败: {exc}")
            return []

    first = safe_page(1)
    if not first:
        return None
    items = list(first)
    with ThreadPoolExecutor(max_workers=8) as pool:
        page = 2
        while page <= 120:
            batch = list(range(page, page + 10))
            chunks = list(pool.map(safe_page, batch))
            hit_empty = False
            for chunk in chunks:
                if chunk:
                    items.extend(chunk)
                    if len(chunk) < 100:
                        hit_empty = True
                else:
                    hit_empty = True
            if hit_empty:
                break
            page += 10

    rows: list[dict[str, Any]] = []
    seen: set[str] = set()
    for item in items:
        code = code6(item.get("code") or item.get("symbol") or "")
        if not code or code in seen:
            continue
        seen.add(code)
        price = num(item.get("trade"))
        rows.append({
            "代码": code,
            "名称": str(item.get("name") or "").strip(),
            "所属行业": "未分类",
            "最新价": round(price, 2),
            "涨跌幅": round(num(item.get("changepercent")), 2),
            "涨跌额": round(num(item.get("pricechange")), 2),
            # 新浪 volume 单位为股 → 统一成与 Tushare 一致的「手」
            "成交量": round(num(item.get("volume")) / 100.0, 0),
            "成交额": num(item.get("amount")),
            "最高": num(item.get("high")) or price,
            "最低": num(item.get("low")) or price,
            "今开": num(item.get("open")) or price,
            "昨收": num(item.get("settlement")) or price,
            "换手率": round(num(item.get("turnoverratio")), 2),
            "量比": 0.0,
            "市盈率-动态": num(item.get("per")),
            "市净率": num(item.get("pb")),
            "总市值": num(item.get("mktcap")) * 10000.0,
            "流通市值": num(item.get("nmc")) * 10000.0,
        })
    if not rows:
        return None
    return pd.DataFrame(rows)


# ---------------------------------------------------------------------------
# 腾讯实时行情（qt.gtimg.cn）
# 免费、无需 token、支持批量代码；用于把 Tushare 日线快照覆盖成盘中实时行情。
# ---------------------------------------------------------------------------


def tencent_symbol(code: str) -> str:
    """A 股代码 → 腾讯行情符号：600519 → sh600519；000001 → sz000001；支持直接传 sh000001 指数。"""
    text = str(code or "").strip().lower()
    if text.startswith(("sh", "sz", "bj")) and len(text) >= 8:
        return text
    c = code6(text)
    # 北交所：43 / 83 / 87 / 88 / 920 开头；9 开头的其余代码（如 900 沪 B）仍归上交所。
    if c.startswith(("92", "4", "8")):
        return "bj" + c
    if c.startswith("6"):
        return "sh" + c
    if c.startswith("9"):
        return "sh" + c
    if c.startswith(("0", "2", "3")):
        return "sz" + c
    return "sh" + c


def parse_tencent_quote(line: str) -> dict[str, Any] | None:
    """解析一行腾讯行情：v_sh600519="1~贵州茅台~600519~最新价~昨收~今开~..."。"""
    if "=" not in line:
        return None
    head, value = line.split("=", 1)
    value = value.strip().strip(";").strip('"')
    parts = value.split("~")
    if len(parts) < 50:
        return None
    price = num(parts[3])
    if price <= 0:
        return None
    stamp = parts[30]
    date = f"{stamp[:4]}-{stamp[4:6]}-{stamp[6:8]}" if len(stamp) >= 8 else ""
    time_text = f"{date} {stamp[8:10]}:{stamp[10:12]}" if len(stamp) >= 12 else date
    symbol = head.split("_")[-1].strip().lower()
    return {
        "symbol": symbol,
        "code": code6(parts[2]),
        "name": parts[1],
        "price": price,
        "prevClose": num(parts[4]),
        "open": num(parts[5]),
        # 成交量单位：手；成交额：元（腾讯第 37 字段单位为万元）
        "volume": num(parts[6]),
        "time": time_text,
        "date": date,
        "change": num(parts[31]),
        "pct": num(parts[32]),
        "high": num(parts[33]),
        "low": num(parts[34]),
        "amount": num(parts[37]) * 10000.0,
        "turnoverRate": num(parts[38]),
        "pe": num(parts[39]),
        # 总市值 / 流通市值：元（腾讯第 44 / 45 字段单位为亿元）
        "floatMarketCap": num(parts[44]) * 1e8,
        "totalMarketCap": num(parts[45]) * 1e8,
        "pb": num(parts[46]),
        "volumeRatio": num(parts[49]),
    }


def tencent_quotes(symbols: list[str], batch_size: int = 80) -> dict[str, dict[str, Any]]:
    """批量拉取腾讯实时行情，返回 {腾讯符号: 解析结果}；网络失败时返回已成功的部分。"""
    import urllib.request
    from concurrent.futures import ThreadPoolExecutor

    normalized: list[str] = []
    for symbol in symbols:
        s = tencent_symbol(symbol)
        if s and s not in normalized:
            normalized.append(s)
    if not normalized:
        return {}

    def fetch(chunk: list[str]) -> str:
        url = "https://qt.gtimg.cn/q=" + ",".join(chunk)
        request = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0 StockNext"})
        return urllib.request.urlopen(request, timeout=10).read().decode("gbk", "ignore")

    chunks = [normalized[i:i + batch_size] for i in range(0, len(normalized), batch_size)]
    raws: list[str] = []
    if len(chunks) == 1:
        try:
            raws.append(fetch(chunks[0]))
        except Exception as exc:  # noqa: BLE001
            log(f"腾讯实时行情失败: {exc}")
    else:
        def safe_fetch(chunk: list[str]) -> str:
            try:
                return fetch(chunk)
            except Exception as exc:  # noqa: BLE001
                log(f"腾讯实时行情分批失败: {exc}")
                return ""

        with ThreadPoolExecutor(max_workers=6) as pool:
            raws.extend(pool.map(safe_fetch, chunks))

    result: dict[str, dict[str, Any]] = {}
    for raw in raws:
        if not raw:
            continue
        for line in raw.replace("\n", "").replace("\r", "").split(";"):
            line = line.strip()
            if not line:
                continue
            quote = parse_tencent_quote(line)
            if quote and quote.get("symbol"):
                result[quote["symbol"]] = quote
    return result


def overlay_tencent_realtime(spot: Any) -> Any:
    """把腾讯实时行情覆盖到 Tushare 全市场日线快照上（就地 copy，不改缓存文件）。"""
    global LAST_REALTIME_TIME
    if spot is None or len(spot) == 0 or "代码" not in spot.columns:
        return spot
    codes = [code6(v) for v in spot["代码"].tolist()]
    quotes = tencent_quotes([tencent_symbol(c) for c in codes])
    if not quotes:
        log("腾讯实时行情为空，保留 Tushare 日线快照")
        return spot
    matched = [quotes.get(tencent_symbol(c)) for c in codes]
    hit = sum(1 for q in matched if q)
    if hit < max(10, int(len(codes) * 0.2)):
        log(f"腾讯实时行情匹配过少（{hit}/{len(codes)}），保留 Tushare 日线快照")
        return spot
    times = [q.get("time") or "" for q in matched if q and q.get("time")]
    if times:
        LAST_REALTIME_TIME = max(times)

    out = spot.copy()

    def apply(column: str, getter: Any) -> None:
        old = out[column].tolist() if column in out.columns else [0.0] * len(out)
        merged: list[Any] = []
        for quote, previous in zip(matched, old):
            value = getter(quote) if quote else None
            merged.append(previous if value is None else value)
        out[column] = merged

    apply("最新价", lambda q: q["price"])
    apply("涨跌幅", lambda q: round(q["pct"], 2))
    apply("涨跌额", lambda q: round(q["change"], 2))
    apply("成交量", lambda q: q["volume"])
    apply("成交额", lambda q: q["amount"])
    apply("最高", lambda q: q["high"] or q["price"])
    apply("最低", lambda q: q["low"] or q["price"])
    apply("今开", lambda q: q["open"] or q["price"])
    apply("昨收", lambda q: q["prevClose"] or q["price"])
    apply("换手率", lambda q: q["turnoverRate"])
    apply("量比", lambda q: q["volumeRatio"])
    apply("市盈率-动态", lambda q: q["pe"] if q["pe"] > 0 else None)
    apply("市净率", lambda q: q["pb"] if q["pb"] > 0 else None)
    apply("总市值", lambda q: q["totalMarketCap"] if q["totalMarketCap"] > 0 else None)
    apply("流通市值", lambda q: q["floatMarketCap"] if q["floatMarketCap"] > 0 else None)
    log(f"实时行情覆盖：腾讯 {hit}/{len(codes)} 只（{LAST_REALTIME_TIME}）")
    return out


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
