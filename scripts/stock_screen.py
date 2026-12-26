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


TECH_KINDS = ("rsi", "ma", "drawdown", "lowpos", "streak", "flat", "lowbase", "newhigh", "yearlow")


def fetch_closes(tk: Any, code: str) -> list[float]:
    """取前复权收盘价序列（约 4.5 年，覆盖低位横盘按月的窗口）；失败返回空列表。

    日线优先 Tushare（本地 CSV 缓存），其次东财 / 腾讯；参数 tk 仅为兼容旧调用保留。
    """
    _ = tk
    try:
        end = dt.date.today()
        # 约 6.8 年，覆盖「近 n 年低位」（默认 1 / 3 / 5 年）与低位横盘按月窗口。
        start = end - dt.timedelta(days=2500)
        frame, _source = common.history_frame(code, start.strftime("%Y%m%d"), end.strftime("%Y%m%d"))
        if frame is None or len(frame) < 2:
            return []
        return [common.num(value) for value in frame["收盘"].tolist() if common.num(value) > 0]
    except Exception as exc:  # noqa: BLE001
        common.log(f"历史行情失败（{code}）: {exc}")
        return []


def metrics_of(closes: list[float], price: float) -> tuple[float, float, float]:
    """由收盘价序列算 (rsi14, ma5, ma20)；无历史数据时给中性值。"""
    if not closes:
        return 50.0, price, price
    ma5 = round(sum(closes[-5:]) / min(5, len(closes)), 2)
    ma20 = round(sum(closes[-20:]) / min(20, len(closes)), 2)
    return common.rsi(closes), ma5, ma20


def param_num(params: dict[str, str], key: str, default: float = float("nan")) -> float:
    try:
        return float(str(params.get(key, "")).strip())
    except (TypeError, ValueError):
        return default


def current_streak(closes: list[float], mode: str) -> int:
    """当前连续上涨 / 下跌天数（按收盘价逐日比较，延伸到最新交易日）。"""
    if len(closes) < 2:
        return 0
    direction = -1 if mode == "down" else 1
    days = 0
    for i in range(len(closes) - 1, 0, -1):
        diff = closes[i] - closes[i - 1]
        if diff == 0:
            break
        if (diff > 0 and direction < 0) or (diff < 0 and direction > 0):
            break
        days += 1
    return days


def technical_pass(closes: list[float], price: float, metrics: tuple[float, float, float],
                   tech_steps: list[tuple[str, dict[str, str]]]) -> bool:
    """按步骤判断技术 / 形态条件；历史数据缺失时按通过处理，避免把取不到数据的股票误杀。"""
    rsi_value, _ma5, ma20 = metrics
    has_history = len(closes) >= 2
    last = closes[-1] if has_history else price
    for kind, params in tech_steps:
        if kind == "rsi":
            low, high = param_num(params, "min"), param_num(params, "max")
            if not has_history:
                continue
            if low == low and rsi_value < low:
                return False
            if high == high and rsi_value > high:
                return False
        elif kind == "ma":
            mode = str(params.get("mode", "above")).strip().lower()
            if has_history and ma20 > 0:
                if mode == "below" and price >= ma20:
                    return False
                if mode != "below" and price < ma20:
                    return False
        elif kind == "drawdown":
            if not has_history:
                continue
            low = param_num(params, "min", 0.0)
            high_point = max(closes)
            drawdown = (high_point - last) / high_point * 100 if high_point > 0 else 0.0
            if drawdown < low:
                return False
        elif kind == "lowpos":
            if not has_history:
                continue
            upper = param_num(params, "max")
            low_point, high_point = min(closes), max(closes)
            position = (last - low_point) / (high_point - low_point) * 100 if high_point > low_point else 100.0
            if upper == upper and position > upper:
                return False
        elif kind == "streak":
            if not has_history:
                continue
            mode = str(params.get("mode", "up")).strip().lower()
            min_days = param_num(params, "min", 3.0)
            if current_streak(closes, mode) < int(min_days):
                return False
        elif kind == "flat":
            if not has_history:
                continue
            days = max(2, int(param_num(params, "days", 10.0)))
            amp = param_num(params, "amp", 5.0)
            if len(closes) < days:
                return False
            window = closes[-days:]
            low_point = min(window)
            amplitude = (max(window) - low_point) / low_point * 100 if low_point > 0 else 999.0
            if amplitude > amp:
                return False
        elif kind == "lowbase":
            if not has_history:
                continue
            months = max(1, int(param_num(params, "months", 6.0)))
            amp = param_num(params, "amp", 20.0)
            need = max(20, months * 20)
            if len(closes) < need:
                return False
            window = closes[-need:]
            low_point = min(window)
            amplitude = (max(window) - low_point) / low_point * 100 if low_point > 0 else 999.0
            if amplitude > amp:
                return False
            all_low, all_high = min(closes), max(closes)
            if all_high > all_low:
                position = (max(window) - all_low) / (all_high - all_low) * 100
                if position > 40:
                    return False
        elif kind == "newhigh":
            if not has_history:
                continue
            days = max(2, int(param_num(params, "days", 250.0)))
            mode = str(params.get("mode", "high")).strip().lower()
            window = closes[-min(days, len(closes)):]
            if mode == "low":
                if last > min(window) + 1e-9:
                    return False
            elif last < max(window) - 1e-9:
                return False
        elif kind == "yearlow":
            if not has_history:
                continue
            years = max(1.0, param_num(params, "years", 3.0))
            pct = param_num(params, "pct", 20.0)
            window_days = max(60, int(round(years * 244)))
            window = closes[-min(len(closes), window_days):]
            low_point, high_point = min(window), max(window)
            position = (last - low_point) / (high_point - low_point) * 100 if high_point > low_point else 100.0
            if position > pct:
                return False
    return True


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
    tech_steps: list[tuple[str, dict[str, str]]] = []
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
            tech_steps.append((kind, params))
            conditions.append(f"RSI {value('min') or ''}–{value('max') or ''}")
        elif kind == "ma":
            need_technical = True
            tech_steps.append((kind, params))
            conditions.append("股价站上 20 日均线" if value("mode") != "below" else "股价低于 20 日均线")
        elif kind == "drawdown":
            need_technical = True
            tech_steps.append((kind, params))
            conditions.append(f"距历史高点回撤 ≥ {value('min') or '0'}%")
        elif kind == "lowpos":
            need_technical = True
            tech_steps.append((kind, params))
            conditions.append(f"历史区间分位 ≤ {value('max') or '100'}%")
        elif kind == "streak":
            need_technical = True
            tech_steps.append((kind, params))
            direction = "连跌" if value("mode").lower() == "down" else "连涨"
            conditions.append(f"当前{direction} ≥ {value('min') or '3'} 天")
        elif kind == "flat":
            need_technical = True
            tech_steps.append((kind, params))
            conditions.append(f"近 {value('days') or '10'} 日横盘（振幅 ≤ {value('amp') or '5'}%）")
        elif kind == "lowbase":
            need_technical = True
            tech_steps.append((kind, params))
            conditions.append(f"低位横盘 ≥ {value('months') or '6'} 月（振幅 ≤ {value('amp') or '20'}%）")
        elif kind == "newhigh":
            need_technical = True
            tech_steps.append((kind, params))
            conditions.append(f"创 {value('days') or '250'} 日新{'低' if value('mode').lower() == 'low' else '高'}")
        elif kind == "yearlow":
            need_technical = True
            tech_steps.append((kind, params))
            conditions.append(f"近 {value('years') or '3'} 年低位（区间分位 ≤ {value('pct') or '20'}%）")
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

    # RSI / 均线 / 形态条件需要历史数据，只对排序后的前 120 只计算，避免全市场逐只请求。
    technical: dict[str, tuple[float, float, float]] = {}
    closes_map: dict[str, list[float]] = {}
    if need_technical and tech_steps:
        head = rows.head(120)
        for code in head["代码"].tolist():
            closes = fetch_closes(tk, code)
            closes_map[code] = closes
            price = common.num(head.loc[head["代码"] == code, "最新价"].iloc[0])
            technical[code] = metrics_of(closes, price)

        keep: list[str] = []
        for _, row in head.iterrows():
            code = common.code6(row.get("代码"))
            price = common.num(row.get("最新价"))
            closes = closes_map.get(code) or []
            metrics = technical.get(code, metrics_of(closes, price))
            if technical_pass(closes, price, metrics, tech_steps):
                keep.append(code)

        rows = rows[rows["代码"].isin(keep)]

    output: list[dict[str, Any]] = []
    for _, row in rows.head(limit).iterrows():
        code = common.code6(row.get("代码"))
        price = common.num(row.get("最新价"))
        change = common.num(row.get("涨跌幅"))
        volume_ratio = common.num(row.get("量比"))
        rsi_value, ma5, ma20 = technical.get(code, metrics_of(closes_map.get(code) or [], price))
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
