# name: 资金流向
# desc: 板块与个股实时资金流向（新浪财经资金流 + Tushare 行业分类），流入流出与净额单位均为亿元
"""输出全市场个股与板块资金流快照，字段与 C# 的 FundFlowSnapshot 对应（camelCase）。

数据来源：
- 个股资金流：新浪财经 MoneyFlow.ssl_bkzj_ssggzj（盘中实时，含流入 / 流出 / 净额 / 主力净额）；
- 行业分类：Tushare stock_basic（本地缓存 7 天），失败时读取本地 tushare_spot_*.csv 缓存；
- 两者都不可用时回退 Tushare moneyflow（最近交易日，盘后数据）。
"""
from __future__ import annotations

import datetime as dt
import json
import os
import sys
import time
import urllib.request
from collections import defaultdict
from typing import Any

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import _arc_common as common

SINA_BASE = "https://vip.stock.finance.sina.com.cn/quotes_service/api/json_v2.php/"
USER_AGENT = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) StockNext"
BASIC_CACHE = "tushare_stock_basic.csv"
BASIC_TTL = 7 * 24 * 3600
PAGE_SIZE = 500
MAX_PAGES = 16


def _request_json(url: str, timeout: float = 15.0) -> Any:
    request = urllib.request.Request(url, headers={
        "User-Agent": USER_AGENT,
        "Referer": "https://finance.sina.com.cn/",
    })
    raw = urllib.request.urlopen(request, timeout=timeout).read().decode("utf-8", "ignore").strip()
    if not raw or raw in ("null", "[]"):
        return []
    return json.loads(raw)


def _stock_code(symbol: Any) -> str:
    text = str(symbol or "").strip().lower()
    if len(text) == 8 and text[:2] in ("sh", "sz", "bj"):
        return text[2:]
    return common.code6(text)


def _calendar_info(pro: Any) -> tuple[bool, str]:
    """返回 (今天是否交易日, 最近交易日 yyyymmdd)。Tushare 不可用时按工作日近似。"""
    today = dt.date.today()
    if pro is not None:
        try:
            start = (today - dt.timedelta(days=24)).strftime("%Y%m%d")
            end = today.strftime("%Y%m%d")
            cal = pro.trade_cal(exchange="SSE", start_date=start, end_date=end, is_open="1")
            dates = sorted(str(d) for d in cal["cal_date"].tolist() if str(d) <= end)
            if dates:
                return end in dates, max(dates)
        except Exception as exc:  # noqa: BLE001
            common.log(f"trade_cal 失败，按工作日近似: {exc}")
    cursor = today
    while cursor.weekday() >= 5:
        cursor -= dt.timedelta(days=1)
    return today.weekday() < 5, cursor.strftime("%Y%m%d")


def _basic_from_cache() -> dict[str, dict[str, str]]:
    path = os.path.join(common.cache_dir(), BASIC_CACHE)
    try:
        if not os.path.exists(path) or (time.time() - os.path.getmtime(path)) > BASIC_TTL:
            return {}
        import pandas as pd  # type: ignore
        frame = pd.read_csv(path, dtype={"code": str})
        result: dict[str, dict[str, str]] = {}
        for _, row in frame.iterrows():
            code = str(row.get("code") or "").zfill(6)
            if len(code) != 6:
                continue
            result[code] = {
                "name": str(row.get("name") or ""),
                "industry": str(row.get("industry") or "未分类") or "未分类",
            }
        return result
    except Exception as exc:  # noqa: BLE001
        common.log(f"读取 stock_basic 缓存失败: {exc}")
        return {}


def _load_basic(pro: Any) -> tuple[dict[str, dict[str, str]], str]:
    """code -> {name, industry}。优先 Tushare stock_basic（缓存 7 天），其次缓存文件，再次 spot 缓存。"""
    cached = _basic_from_cache()
    if cached:
        return cached, "cache"

    if pro is not None:
        try:
            frame = pro.stock_basic(exchange="", list_status="L", fields="ts_code,name,industry")
            if frame is not None and len(frame) > 0:
                rows = []
                result: dict[str, dict[str, str]] = {}
                for _, row in frame.iterrows():
                    code = str(row.get("ts_code") or "")[:6]
                    if len(code) != 6:
                        continue
                    name = str(row.get("name") or "")
                    industry = str(row.get("industry") or "未分类") or "未分类"
                    result[code] = {"name": name, "industry": industry}
                    rows.append({"code": code, "name": name, "industry": industry})
                try:
                    import pandas as pd  # type: ignore
                    pd.DataFrame(rows).to_csv(os.path.join(common.cache_dir(), BASIC_CACHE), index=False,
                                              encoding="utf-8")
                except Exception as exc:  # noqa: BLE001
                    common.log(f"写入 stock_basic 缓存失败: {exc}")
                if result:
                    return result, "tushare"
        except Exception as exc:  # noqa: BLE001
            common.log(f"tushare stock_basic 失败: {exc}")

    # 兜底：最近一次行情快照缓存里带有「代码 / 名称 / 所属行业」。
    try:
        folder = common.cache_dir()
        files = sorted(
            (os.path.join(folder, name) for name in os.listdir(folder)
             if name.startswith("tushare_spot_") and name.endswith(".csv")),
            reverse=True)
        for path in files[:2]:
            import pandas as pd  # type: ignore
            frame = pd.read_csv(path, dtype={"代码": str})
            if frame is None or len(frame) == 0:
                continue
            result = {}
            for _, row in frame.iterrows():
                code = str(row.get("代码") or "").zfill(6)
                if len(code) != 6:
                    continue
                result[code] = {
                    "name": str(row.get("名称") or ""),
                    "industry": str(row.get("所属行业") or "未分类") or "未分类",
                }
            if result:
                return result, "spot-cache"
    except Exception as exc:  # noqa: BLE001
        common.log(f"读取 spot 缓存失败: {exc}")
    return {}, ""


def _fetch_sina_page(page: int) -> list[dict[str, Any]]:
    url = (SINA_BASE + "MoneyFlow.ssl_bkzj_ssggzj?"
           f"page={page}&num={PAGE_SIZE}&sort=netamount&asc=0")
    for attempt in range(3):
        try:
            data = _request_json(url, timeout=15.0)
            if isinstance(data, list):
                if data or page > 1:
                    return data
                common.log(f"新浪资金流第 {page} 页返回空，重试")
            else:
                common.log(f"新浪资金流第 {page} 页返回异常（{str(data)[:60]}），重试")
        except Exception as exc:  # noqa: BLE001
            common.log(f"新浪资金流第 {page} 页失败（{exc}），重试")
        time.sleep(0.6 * (attempt + 1))
    raise RuntimeError(f"新浪资金流第 {page} 页请求失败")


def _fetch_sina_rows() -> list[dict[str, Any]]:
    rows: list[dict[str, Any]] = []
    for page in range(1, MAX_PAGES + 1):
        data = _fetch_sina_page(page)
        if not data:
            break
        rows.extend(item for item in data if isinstance(item, dict))
        if len(data) < PAGE_SIZE:
            break
        time.sleep(0.15)
    return rows


def _sina_stocks(rows: list[dict[str, Any]], basic: dict[str, dict[str, str]],
                 require_basic: bool) -> list[dict[str, Any]]:
    stocks: list[dict[str, Any]] = []
    seen: set[str] = set()
    for row in rows:
        code = _stock_code(row.get("symbol"))
        if len(code) != 6 or not code.isdigit() or code in seen:
            continue
        info = basic.get(code)
        if require_basic and info is None:
            continue
        name = str(row.get("name") or (info or {}).get("name") or "")
        # 行情表里混有 ETF / 基金 / 债券；没有 stock_basic 映射时用名称粗略剔除。
        if info is None and any(word in name for word in ("ETF", "LOF", "基金", "债", "指数")):
            continue
        sector = (info or {}).get("industry") or "未分类"
        if not name or sector == "未分类":
            continue
        seen.add(code)
        stocks.append({
            "code": code,
            "name": name,
            "sector": sector,
            "price": round(common.num(row.get("trade")), 2),
            "changePercent": round(common.num(row.get("changeratio")) * 100, 2),
            "inflow": round(common.num(row.get("inamount")) / 1e8, 2),
            "outflow": round(common.num(row.get("outamount")) / 1e8, 2),
            "net": round(common.num(row.get("netamount")) / 1e8, 2),
            "mainNet": round(common.num(row.get("r0_net")) / 1e8, 2),
            "amount": round(common.num(row.get("amount")) / 1e8, 2),
            "netRatioPct": round(common.num(row.get("ratioamount")) * 100, 2),
        })
    return stocks


def _tushare_stocks(pro: Any, basic: dict[str, dict[str, str]], trade_date: str) -> list[dict[str, Any]]:
    """兜底：Tushare moneyflow 最近交易日（盘后），金额单位万元 → 亿元。"""
    import pandas as pd  # type: ignore
    flow = pro.moneyflow(trade_date=trade_date)
    if flow is None or len(flow) == 0:
        return []
    stocks: list[dict[str, Any]] = []
    for _, row in flow.iterrows():
        code = str(row.get("ts_code") or "")[:6]
        info = basic.get(code)
        if info is None or not info.get("name"):
            continue
        buy = sum(common.num(row.get(col)) for col in
                  ("buy_sm_amount", "buy_md_amount", "buy_lg_amount", "buy_elg_amount"))
        sell = sum(common.num(row.get(col)) for col in
                   ("sell_sm_amount", "sell_md_amount", "sell_lg_amount", "sell_elg_amount"))
        main_buy = common.num(row.get("buy_lg_amount")) + common.num(row.get("buy_elg_amount"))
        main_sell = common.num(row.get("sell_lg_amount")) + common.num(row.get("sell_elg_amount"))
        amount = buy + sell
        net = common.num(row.get("net_mf_amount"))
        stocks.append({
            "code": code,
            "name": info["name"],
            "sector": info.get("industry") or "未分类",
            "price": 0.0,
            "changePercent": 0.0,
            "inflow": round(buy / 1e4, 2),
            "outflow": round(sell / 1e4, 2),
            "net": round(net / 1e4, 2),
            "mainNet": round((main_buy - main_sell) / 1e4, 2),
            "amount": round(amount / 1e4, 2),
            "netRatioPct": round(net / amount * 100, 2) if amount > 0 else 0.0,
        })
    return stocks


def _aggregate(stocks: list[dict[str, Any]]) -> list[dict[str, Any]]:
    groups: dict[str, list[dict[str, Any]]] = defaultdict(list)
    for stock in stocks:
        if stock["sector"] and stock["sector"] != "未分类":
            groups[stock["sector"]].append(stock)

    sectors: list[dict[str, Any]] = []
    for name, members in groups.items():
        amount = sum(s["amount"] for s in members)
        net = sum(s["net"] for s in members)
        inflow = sum(s["inflow"] for s in members)
        outflow = sum(s["outflow"] for s in members)
        main_net = sum(s["mainNet"] for s in members)
        change = (sum(s["changePercent"] * s["amount"] for s in members) / amount) if amount > 0 else 0.0
        leader = max(members, key=lambda s: (s["net"], s["mainNet"]))
        sectors.append({
            "name": name,
            "changePercent": round(change, 2),
            "inflow": round(inflow, 2),
            "outflow": round(outflow, 2),
            "net": round(net, 2),
            "mainNet": round(main_net, 2),
            "amount": round(amount, 2),
            "netRatioPct": round(net / amount * 100, 2) if amount > 0 else 0.0,
            "stockCount": len(members),
            "leaderCode": leader["code"],
            "leaderName": leader["name"],
            "leaderChangePercent": leader["changePercent"],
            "leaderNet": leader["net"],
        })
    sectors.sort(key=lambda item: item["net"], reverse=True)
    return sectors


def main() -> None:
    pro = common.tushare_pro()
    is_trading_day, trade_date = _calendar_info(pro)
    basic, basic_source = _load_basic(pro)
    require_basic = bool(basic)

    source = "sina"
    stocks: list[dict[str, Any]] = []
    try:
        rows = _fetch_sina_rows()
        stocks = _sina_stocks(rows, basic, require_basic)
        if not stocks:
            raise RuntimeError("新浪资金流返回为空")
        if require_basic and len(stocks) < len(basic) * 0.8:
            raise RuntimeError(f"新浪资金流数据不完整（{len(stocks)} / {len(basic)}）")
        common.log(f"新浪资金流 {len(stocks)} 只（行业映射 {basic_source or '无'}）")
    except Exception as exc:  # noqa: BLE001
        common.log(f"新浪资金流失败: {exc}")
        stocks = []

    if not stocks and pro is not None:
        source = "tushare"
        try:
            stocks = _tushare_stocks(pro, basic, trade_date)
            common.log(f"回退 Tushare moneyflow({trade_date}) {len(stocks)} 只")
        except Exception as exc:  # noqa: BLE001
            common.emit(False, None, f"资金流接口均不可用：{exc}")
            return

    if not stocks:
        common.emit(False, None, "资金流接口不可用（新浪 / Tushare 均未返回数据）")
        return

    sectors = _aggregate(stocks)
    if not sectors:
        common.emit(False, None, "没有可用的行业分类（需要 Tushare stock_basic 或本地行情缓存）")
        return

    trade_iso = f"{trade_date[:4]}-{trade_date[4:6]}-{trade_date[6:8]}" if len(trade_date) == 8 else trade_date
    note = "新浪财经资金流 + Tushare 行业分类" if source == "sina" else f"Tushare moneyflow（{trade_iso} 盘后）"
    if source == "sina" and not basic:
        note = "新浪财经资金流（行业分类缺失，仅显示全市场）"

    data = {
        "asOf": dt.datetime.now().strftime("%Y-%m-%d %H:%M:%S"),
        "tradeDate": trade_iso,
        "isTradingDay": bool(is_trading_day),
        "source": source,
        "note": note,
        "stockCount": len(stocks),
        "inflow": round(sum(s["inflow"] for s in stocks), 2),
        "outflow": round(sum(s["outflow"] for s in stocks), 2),
        "net": round(sum(s["net"] for s in stocks), 2),
        "mainNet": round(sum(s["mainNet"] for s in stocks), 2),
        "sectors": sectors,
        "stocks": stocks,
    }
    common.emit(True, data, "")


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:  # noqa: BLE001
        common.fail(exc)
