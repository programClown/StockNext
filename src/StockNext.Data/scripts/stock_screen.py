# name: 策略选股
# desc: 按策略脑图的步骤过滤全市场行情，支持行业、价格、涨跌幅、PE、市值、换手、量比、RSI 与均线
"""读取 ScreenRequest JSON，输出 ScreenResult JSON。"""
from __future__ import annotations

import datetime as dt
from typing import Any

import os
import sys

# embeddable Python 的 ._pth 模式不会自动把脚本目录放进 sys.path
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import _arc_common as common


def fetch_sector_codes(tk: Any, sector: str) -> set[str]:
    if tk is None:
        return set()
    try:
        frame = tk.stock_board_industry_cons_em(symbol=sector)
        if frame is None or len(frame) == 0:
            return set()
        return {common.code6(value) for value in frame["代码"].tolist()}
    except Exception as exc:
        common.log(f"行业成分获取失败（{sector}）: {exc}")
        return set()


def history_metrics(tk: Any, code: str) -> tuple[float, float, float]:
    """返回 (rsi14, ma5, ma20)；失败时给中性值。日线优先 Tushare，其次东财 / 腾讯。"""
    _ = tk
    try:
        end = dt.date.today()
        start = end - dt.timedelta(days=140)
        frame, _source = common.history_frame(code, start.strftime("%Y%m%d"), end.strftime("%Y%m%d"))
        if frame is None or len(frame) < 2:
            return 50.0, 0.0, 0.0
        closes = [common.num(value) for value in frame["收盘"].tolist() if common.num(value) > 0]
        if not closes:
            return 50.0, 0.0, 0.0
        ma5 = round(sum(closes[-5:]) / min(5, len(closes)), 2)
        ma20 = round(sum(closes[-20:]) / min(20, len(closes)), 2)
        return common.rsi(closes), ma5, ma20
    except Exception as exc:
        common.log(f"历史行情失败（{code}）: {exc}")
        return 50.0, 0.0, 0.0


def main() -> None:
    request = common.read_input()
    limit = max(1, min(int(request.get("limit") or 100), 500))
    universe = str(request.get("universe") or "all")
    steps = request.get("steps") or []

    spot = common.spot_snapshot()
    source = common.LAST_SOURCE
    if spot is None or len(spot) == 0:
        common.emit(False, None, "行情接口返回空（tushare / akshare 均不可用）")
        return
    try:
        tk = common.load_provider()
    except Exception as exc:  # noqa: BLE001
        common.log(f"tkshare/akshare 不可用，用 Tushare 完成选股: {exc}")
        tk = None

    scanned = len(spot)
    rows = spot.copy()
    rows["代码"] = rows["代码"].map(common.code6)

    if universe == "sh":
        rows = rows[rows["代码"].str.startswith(("60", "68"))]
    elif universe == "sz":
        rows = rows[rows["代码"].str.startswith(("00", "30"))]
    elif universe == "cyb":
        rows = rows[rows["代码"].str.startswith("30")]
    elif universe == "kcb":
        rows = rows[rows["代码"].str.startswith("68")]

    conditions: list[str] = []
    need_technical = False
    sector_codes: set[str] | None = None
    sort_key = "涨跌幅"
    descending = True

    for step in steps:
        kind = str(step.get("kind") or "")
        params = {str(k): str(v) for k, v in (step.get("params") or {}).items()}

        def value(name: str) -> str:
            return params.get(name, "")

        def number(name: str, default: float = float("nan")) -> float:
            try:
                return float(value(name))
            except (TypeError, ValueError):
                return default

        if kind == "sector":
            sector = value("sector")
            if sector:
                codes = fetch_sector_codes(tk, sector)
                if codes:
                    sector_codes = codes if sector_codes is None else (sector_codes & codes)
                    conditions.append(f"行业：{sector}")
                else:
                    name_hit = rows["名称"].astype(str).str.contains(sector, na=False)
                    industry_hit = rows["所属行业"].astype(str).str.contains(sector, na=False) if "所属行业" in rows.columns else False
                    rows = rows[name_hit | industry_hit]
                    conditions.append(f"行业：{sector}")
        elif kind == "price":
            low, high = number("min"), number("max")
            if low == low:
                rows = rows[rows["最新价"].map(common.num) >= low]
            if high == high:
                rows = rows[rows["最新价"].map(common.num) <= high]
            conditions.append(f"股价 {low if low == low else ''}–{high if high == high else ''}")
        elif kind == "change":
            low, high = number("min"), number("max")
            if low == low:
                rows = rows[rows["涨跌幅"].map(common.num) >= low]
            if high == high:
                rows = rows[rows["涨跌幅"].map(common.num) <= high]
            conditions.append(f"涨跌幅 {low if low == low else ''}–{high if high == high else ''}%")
        elif kind == "pe":
            low, high = number("min"), number("max")
            pe = rows["市盈率-动态"].map(common.num)
            if low == low:
                rows = rows[pe >= low]
            if high == high:
                rows = rows[rows["市盈率-动态"].map(common.num) > 0]
                rows = rows[rows["市盈率-动态"].map(common.num) <= high]
            conditions.append(f"PE {low if low == low else ''}–{high if high == high else ''}")
        elif kind == "cap":
            low, high = number("min"), number("max")
            cap = rows["总市值"].map(common.num) / 1e8
            if low == low:
                rows = rows[cap >= low]
            if high == high:
                rows = rows[(rows["总市值"].map(common.num) / 1e8) <= high]
            conditions.append(f"市值 {low if low == low else ''}–{high if high == high else ''} 亿")
        elif kind == "turnover":
            low = number("min")
            if low == low:
                rows = rows[rows["换手率"].map(common.num) >= low]
                conditions.append(f"换手率 ≥ {low:g}%")
        elif kind == "volume":
            low = number("min")
            if low == low:
                rows = rows[rows["量比"].map(common.num) >= low]
                conditions.append(f"量比 ≥ {low:g}")
        elif kind == "keyword":
            keyword = value("keyword")
            if keyword:
                rows = rows[rows["名称"].astype(str).str.contains(keyword, na=False)
                            | rows["代码"].astype(str).str.contains(keyword, na=False)]
                conditions.append(f"关键词：{keyword}")
        elif kind == "rsi":
            need_technical = True
            conditions.append(f"RSI {value('min') or ''}–{value('max') or ''}")
        elif kind == "ma":
            need_technical = True
            conditions.append("股价站上 20 日均线" if value("mode") != "below" else "股价低于 20 日均线")
        elif kind == "sort":
            sort_key = {"change": "涨跌幅", "turnover": "换手率", "cap": "总市值",
                        "pe": "市盈率-动态", "volume": "量比"}.get(value("key"), "涨跌幅")
            descending = value("desc").lower() != "false"

    if sector_codes is not None:
        rows = rows[rows["代码"].isin(sector_codes)]

    if rows is None or len(rows) == 0:
        common.emit(True, {
            "generatedAt": dt.datetime.now().isoformat(timespec="seconds"),
            "source": source, "strategyName": "", "matched": 0, "scanned": scanned,
            "conditions": conditions or ["全市场扫描"], "rows": [], "note": "没有命中的标的",
        })
        return

    rows = rows.sort_values(sort_key, ascending=not descending)

    # RSI / 均线需要历史数据，只对排序后的前 120 只计算，避免全市场逐只请求。
    technical: dict[str, tuple[float, float, float]] = {}
    if need_technical:
        head = rows.head(120)
        for code in head["代码"].tolist():
            technical[code] = history_metrics(tk, code)

        rsi_low, rsi_high = float("nan"), float("nan")
        ma_mode = None
        for step in steps:
            params = step.get("params") or {}
            if step.get("kind") == "rsi":
                try:
                    rsi_low = float(params.get("min"))
                except (TypeError, ValueError):
                    pass
                try:
                    rsi_high = float(params.get("max"))
                except (TypeError, ValueError):
                    pass
            elif step.get("kind") == "ma":
                ma_mode = params.get("mode", "above")

        keep: list[str] = []
        for _, row in head.iterrows():
            code = common.code6(row.get("代码"))
            rsi_value, _, ma20 = technical.get(code, (50.0, 0.0, 0.0))
            price = common.num(row.get("最新价"))
            if rsi_low == rsi_low and rsi_value < rsi_low:
                continue
            if rsi_high == rsi_high and rsi_value > rsi_high:
                continue
            if ma_mode == "below" and ma20 and price >= ma20:
                continue
            if ma_mode != "below" and ma_mode is not None and ma20 and price < ma20:
                continue
            keep.append(code)

        rows = rows[rows["代码"].isin(keep)]

    output: list[dict[str, Any]] = []
    for _, row in rows.head(limit).iterrows():
        code = common.code6(row.get("代码"))
        price = common.num(row.get("最新价"))
        change = common.num(row.get("涨跌幅"))
        volume_ratio = common.num(row.get("量比"))
        rsi_value, ma5, ma20 = technical.get(code, (50.0, price, price))
        if not ma20:
            ma20 = price
        if not ma5:
            ma5 = price
        output.append({
            "code": code,
            "name": str(row.get("名称") or ""),
            "sector": str(row.get("所属行业") or ""),
            "price": round(price, 2),
            "changePercent": round(change, 2),
            "turnoverRate": round(common.num(row.get("换手率")), 2),
            "marketCap": round(common.num(row.get("总市值")) / 1e8, 1),
            "pe": round(common.num(row.get("市盈率-动态")), 1),
            "rsi14": rsi_value,
            "volumeRatio": round(volume_ratio, 2),
            "ma5": ma5,
            "ma20": ma20,
            "signals": common.signals_of(price, ma20, rsi_value, volume_ratio, change),
        })

    common.emit(True, {
        "generatedAt": dt.datetime.now().isoformat(timespec="seconds"),
        "source": source,
        "strategyName": "",
        "matched": len(output),
        "scanned": scanned,
        "conditions": conditions or ["全市场扫描"],
        "rows": output,
        "note": "tushare 实时选股" if source == "tushare" else f"{source} 实时选股",
    })


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:  # noqa: BLE001
        common.fail(exc)
