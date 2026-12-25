# name: 市场快照
# desc: 指数、涨跌家数、成交额、强势板块与涨跌榜（tkshare 实时行情）
"""输出市场快照，字段与 C# 的 MarketSnapshot 对应（camelCase）。"""
from __future__ import annotations

import datetime as dt
from typing import Any

import os
import sys

# embeddable Python 的 ._pth 模式不会自动把脚本目录放进 sys.path
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import _arc_common as common


def quote_from_row(row: Any) -> dict[str, Any]:
    get = row.get
    price = common.num(get("最新价"))
    change = common.num(get("涨跌幅"))
    volume_ratio = common.num(get("量比"))
    return {
        "code": common.code6(get("代码")),
        "name": str(get("名称") or ""),
        "sector": str(get("所属行业") or ""),
        "price": round(price, 2),
        "changePercent": round(change, 2),
        "turnoverRate": round(common.num(get("换手率")), 2),
        "marketCap": round(common.num(get("总市值")) / 1e8, 1),
        "pe": round(common.num(get("市盈率-动态")), 1),
        "rsi14": 50.0,
        "volumeRatio": round(volume_ratio, 2),
        "ma5": round(price, 2),
        "ma20": round(price, 2),
        "signals": common.signals_of(price, price, 50.0, volume_ratio, change),
    }


def index_trend(tk: Any) -> list[dict[str, Any]]:
    # 优先 Tushare index_daily（000001.SH 上证指数），速度更快、不受东财限流影响。
    pro = common.tushare_pro()
    if pro is not None:
        try:
            end = dt.date.today()
            start = end - dt.timedelta(days=200)
            frame = pro.index_daily(ts_code="000001.SH", start_date=start.strftime("%Y%m%d"),
                                    end_date=end.strftime("%Y%m%d"))
            if frame is not None and len(frame) > 0:
                frame = frame.sort_values("trade_date").tail(90)
                result = []
                for _, row in frame.iterrows():
                    close = common.num(row.get("close"))
                    if close <= 0:
                        continue
                    raw = str(row.get("trade_date"))
                    iso = f"{raw[:4]}-{raw[4:6]}-{raw[6:8]}T00:00:00" if len(raw) == 8 else str(raw)[:10] + "T00:00:00"
                    result.append({
                        "date": iso,
                        "close": round(close, 2),
                        "volume": round(common.num(row.get("vol")) / 1e8, 1),
                    })
                if result:
                    common.log(f"指数走势来源：tushare index_daily {len(result)} 根")
                    return result
        except Exception as exc:  # noqa: BLE001
            common.log(f"tushare index_daily 失败: {exc}")

    if tk is None:
        return []
    for symbol in ("sh000001", "000001"):
        for function_name in ("stock_zh_index_daily_em", "stock_zh_index_daily"):
            function = getattr(tk, function_name, None)
            if function is None:
                continue
            try:
                frame = function(symbol=symbol)
                if frame is None or len(frame) == 0:
                    continue
                frame = frame.tail(90)
                result = []
                for _, row in frame.iterrows():
                    close = common.num(row.get("close"))
                    if close <= 0:
                        continue
                    result.append({
                        "date": str(row.get("date"))[:10] + "T00:00:00",
                        "close": round(close, 2),
                        "volume": round(common.num(row.get("volume")) / 1e8, 1),
                    })
                if result:
                    return result
            except Exception as exc:  # 指数接口不同版本差异较大，逐个尝试
                common.log(f"{function_name} 失败: {exc}")
    return []


def main() -> None:
    spot = common.spot_snapshot()
    source = common.LAST_SOURCE
    if spot is None or len(spot) == 0:
        common.emit(False, None, "行情接口返回空（tushare / akshare 均不可用）")
        return
    try:
        tk = common.load_provider()
    except Exception as exc:  # noqa: BLE001
        common.log(f"tkshare/akshare 不可用，仅用 Tushare: {exc}")
        tk = None

    change = spot["涨跌幅"].apply(common.num)
    up = int((change > 0).sum())
    down = int((change < 0).sum())
    flat = int((change == 0).sum())
    limit_up = int((change >= 9.8).sum())
    limit_down = int((change <= -9.8).sum())
    turnover = round(common.num(spot["成交额"].sum()) / 1e8, 0)

    trend = index_trend(tk)
    index_value = trend[-1]["close"] if trend else 0.0
    index_change = 0.0
    if len(trend) >= 2 and trend[-2]["close"]:
        index_change = round((trend[-1]["close"] / trend[-2]["close"] - 1) * 100, 2)

    hot: list[dict[str, Any]] = []
    if source == "tushare":
        try:
            hot = common.tushare_hot_sectors(spot, top=6)
        except Exception as exc:  # noqa: BLE001
            common.log(f"tushare 行业汇总失败: {exc}")
    if not hot and tk is not None:
        try:
            boards = tk.stock_board_industry_name_em()
            boards = boards.sort_values("涨跌幅", ascending=False).head(6)
            for _, row in boards.iterrows():
                hot.append({
                    "name": str(row.get("板块名称") or ""),
                    "changePercent": round(common.num(row.get("涨跌幅")), 2),
                    "leaderCode": common.code6(row.get("领涨股票代码") or ""),
                    "leaderName": str(row.get("领涨股票") or ""),
                    "netInflow": round(common.num(row.get("主力净流入-净额")) / 1e8, 1),
                })
        except Exception as exc:
            common.log(f"板块行情失败: {exc}")

    top = spot.sort_values("涨跌幅", ascending=False).head(6)
    bottom = spot.sort_values("涨跌幅", ascending=True).head(6)

    common.emit(True, {
        "asOf": dt.datetime.now().isoformat(timespec="seconds"),
        "source": source,
        "indexName": "上证指数",
        "indexCode": "000001.SH",
        "indexValue": index_value,
        "indexChangePercent": index_change,
        "turnover": turnover,
        "upCount": up,
        "downCount": down,
        "flatCount": flat,
        "limitUp": limit_up,
        "limitDown": limit_down,
        "trend": trend,
        "hotSectors": hot,
        "topGainers": [quote_from_row(row) for _, row in top.iterrows()],
        "topLosers": [quote_from_row(row) for _, row in bottom.iterrows()],
        "note": ("tushare 实时行情（" + common.LAST_TRADE_DATE + "）") if source == "tushare" else f"{source} 实时行情",
    })


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:  # noqa: BLE001
        common.fail(exc)
