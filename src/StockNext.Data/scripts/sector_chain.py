# name: 板块产业链
# desc: 输出产业链的上游 / 中游 / 下游结构、环节关系与成分股表现
"""读取 {"chain": id}，输出 SectorChain JSON；结构来自 sector_chains.json。"""
from __future__ import annotations

import json
import os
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
        "sector": str(get("板块") or ""),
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


def load_chains() -> list[dict[str, Any]]:
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "sector_chains.json")
    with open(path, "r", encoding="utf-8") as handle:
        return json.load(handle)


def enrich_stocks(tk: Any, tiers: list[dict[str, Any]]) -> list[dict[str, Any]]:
    stocks: dict[str, dict[str, Any]] = {}
    for tier in tiers:
        for sector in tier.get("sectors", []):
            try:
                frame = tk.stock_board_industry_cons_em(symbol=sector)
                if frame is None or len(frame) == 0:
                    continue
                frame = frame.copy()
                frame["板块"] = sector
                # 保留该环节的全部成分股，界面按环节筛选时才能看到完整名单。
                frame = frame.sort_values("涨跌幅", ascending=False)
                for _, row in frame.iterrows():
                    quote = quote_from_row(row)
                    stocks[quote["code"]] = quote
            except Exception as exc:
                common.log(f"板块成分失败（{sector}）: {exc}")
    return sorted(stocks.values(), key=lambda item: item["changePercent"], reverse=True)


def main() -> None:
    request = common.read_input()
    chain_id = str(request.get("chain") or "semiconductor")
    chains = load_chains()
    chain = next((item for item in chains if item.get("id") == chain_id), chains[0])
    chain = dict(chain)
    chain["source"] = "tkshare"
    try:
        tk = common.load_provider()
        chain["stocks"] = enrich_stocks(tk, chain.get("tiers", []))
    except Exception as exc:
        common.log(f"tkshare 不可用，仅返回产业链结构: {exc}")
        chain["stocks"] = []
    common.emit(True, chain)


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:  # noqa: BLE001
        common.fail(exc)
