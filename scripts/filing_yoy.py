# name: 财报近 N 年环比
# desc: 拉取个股最近 N+1 个年度报告（12-31）的营收、归母净利润、扣非净利润、经营现金流、资产负债与盈利指标，供「财报研读」页的 N 年环比使用
"""读取 {"code": "600519", "years": 5}，输出 FilingYearSeries JSON。

优先 Tushare Pro（income / balancesheet / cashflow / fina_indicator，带 token 时）；
未配置 token、积分不足或接口不可用时回退新浪财经财务摘要（gjzb + fzb，无需 token）。
返回按报告期升序排列的最近 years + 1 个年度（多取一年用于计算最早展示年度的环比）；
两路都失败时输出 ok=false 与原因，不生成演示数据。
"""
from __future__ import annotations

import datetime as dt
import json
import math
import os
import sys
import urllib.parse
import urllib.request
from typing import Any

# embeddable Python 的 ._pth 模式不会自动把脚本目录放进 sys.path
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import _arc_common as common


# ---------------------------------------------------------------------------
# 小工具
# ---------------------------------------------------------------------------


def num_or_none(value: Any) -> float | None:
    try:
        result = float(value)
    except (TypeError, ValueError):
        return None
    if math.isnan(result) or math.isinf(result):
        return None
    return result


def round_or_none(value: Any, digits: int = 2) -> float | None:
    result = num_or_none(value)
    return None if result is None else round(result, digits)


def ratio_pct(numerator: Any, denominator: Any) -> float | None:
    n = num_or_none(numerator)
    d = num_or_none(denominator)
    if n is None or d is None or d == 0:
        return None
    return round(n / d * 100.0, 2)


def text(value: Any) -> str:
    if value is None:
        return ""
    try:
        if isinstance(value, float) and value != value:
            return ""
    except Exception:  # noqa: BLE001
        pass
    return str(value).strip()


# ---------------------------------------------------------------------------
# Tushare Pro（优先）
# ---------------------------------------------------------------------------


def _annual_by_period(frame: Any) -> dict[str, dict[str, Any]]:
    """按 end_date 归并年报行（只保留 1231），同一报告期取最新公告日期的一行。"""
    if frame is None or len(frame) == 0:
        return {}
    result: dict[str, dict[str, Any]] = {}
    for _, row in frame.iterrows():
        record = row.to_dict()
        end = text(record.get("end_date"))
        if len(end) != 8 or not end.endswith("1231") or not end[:4].isdigit():
            continue
        ann = text(record.get("ann_date"))
        prev = result.get(end)
        if prev is None or ann >= text(prev.get("ann_date")):
            result[end] = record
    return result


def _tushare_call(pro: Any, api_name: str, fields: str, **kwargs: Any) -> Any:
    try:
        fn = getattr(pro, api_name)
        return fn(fields=fields, **kwargs)
    except Exception as exc:  # noqa: BLE001
        common.log(f"tushare {api_name} 失败: {exc}")
        return None


def from_tushare(code: str, years: int) -> dict[str, Any] | None:
    pro = common.tushare_pro()
    if pro is None:
        return None

    ts = common.ts_code(code)
    today = dt.date.today()
    start = f"{today.year - years - 4}0101"
    end = today.strftime("%Y%m%d")
    base = {"ts_code": ts, "start_date": start, "end_date": end}

    income = _tushare_call(
        pro, "income",
        "ts_code,ann_date,end_date,report_type,total_revenue,revenue,oper_cost,"
        "n_income,n_income_attr_p,basic_eps",
        report_type="1", **base,
    )
    balance = _tushare_call(
        pro, "balancesheet",
        "ts_code,ann_date,end_date,report_type,total_assets,total_liab,"
        "total_hldr_eqy_exc_min_int,total_hldr_eqy_inc_min_int,money_cap,inventories",
        report_type="1", **base,
    )
    cashflow = _tushare_call(
        pro, "cashflow",
        "ts_code,ann_date,end_date,report_type,n_cashflow_act",
        report_type="1", **base,
    )
    indicator = _tushare_call(
        pro, "fina_indicator",
        "ts_code,ann_date,end_date,eps,profit_dedt,grossprofit_margin,netprofit_margin,"
        "roe,debt_to_assets",
        ts_code=ts, start_date=start, end_date=end,
    )

    inc_by = _annual_by_period(income)
    if not inc_by:
        return None
    bal_by = _annual_by_period(balance)
    cf_by = _annual_by_period(cashflow)
    fi_by = _annual_by_period(indicator)

    periods = sorted(inc_by.keys())[-(years + 1):]
    rows: list[dict[str, Any]] = []
    for period in periods:
        inc = inc_by.get(period, {})
        bal = bal_by.get(period, {})
        cash = cf_by.get(period, {})
        ind = fi_by.get(period, {})

        total_revenue = num_or_none(inc.get("total_revenue"))
        if total_revenue is None:
            total_revenue = num_or_none(inc.get("revenue"))
        oper_cost = num_or_none(inc.get("oper_cost"))
        net_profit = num_or_none(inc.get("n_income"))
        attributable = num_or_none(inc.get("n_income_attr_p"))
        total_assets = num_or_none(bal.get("total_assets"))
        total_liabilities = num_or_none(bal.get("total_liab"))

        gross_margin = num_or_none(ind.get("grossprofit_margin"))
        if gross_margin is None and total_revenue and oper_cost is not None and total_revenue > 0:
            gross_margin = (total_revenue - oper_cost) / total_revenue * 100.0
        net_margin = num_or_none(ind.get("netprofit_margin"))
        if net_margin is None and total_revenue and net_profit is not None and total_revenue > 0:
            net_margin = net_profit / total_revenue * 100.0
        debt_ratio = num_or_none(ind.get("debt_to_assets"))
        if debt_ratio is None and total_assets and total_liabilities is not None and total_assets > 0:
            debt_ratio = total_liabilities / total_assets * 100.0
        basic_eps = num_or_none(inc.get("basic_eps"))
        if basic_eps is None:
            basic_eps = num_or_none(ind.get("eps"))

        rows.append({
            "period": period,
            "totalRevenue": round_or_none(total_revenue),
            "netProfit": round_or_none(net_profit),
            "attributableNetProfit": round_or_none(attributable),
            "deductedNetProfit": round_or_none(ind.get("profit_dedt")),
            "operatingCashFlow": round_or_none(cash.get("n_cashflow_act")),
            "totalAssets": round_or_none(total_assets),
            "parentEquity": round_or_none(bal.get("total_hldr_eqy_exc_min_int")),
            "monetaryFunds": round_or_none(bal.get("money_cap")),
            "inventory": round_or_none(bal.get("inventories")),
            "basicEps": round_or_none(basic_eps),
            "grossMarginPct": round_or_none(gross_margin),
            "netMarginPct": round_or_none(net_margin),
            "roePct": round_or_none(ind.get("roe")),
            "debtRatioPct": round_or_none(debt_ratio),
        })

    if not rows:
        return None

    name = ""
    try:
        basic = pro.stock_basic(ts_code=ts, fields="ts_code,name")
        if basic is not None and len(basic) > 0:
            name = text(basic.iloc[0].get("name"))
    except Exception as exc:  # noqa: BLE001
        common.log(f"tushare stock_basic 名称获取失败: {exc}")

    return {
        "code": code,
        "name": name,
        "years": years,
        "source": "tushare",
        "note": "",
        "rows": rows,
    }


# ---------------------------------------------------------------------------
# 新浪财经（无需 token 的回退）
# ---------------------------------------------------------------------------


def sina_paper_code(code: str) -> str:
    if code.startswith(("92", "4", "8")):
        return "bj" + code
    if code.startswith(("6", "9")):
        return "sh" + code
    if code.startswith(("0", "2", "3")):
        return "sz" + code
    return "sh" + code


def _sina_report(paper: str, source: str) -> dict[str, dict[str, Any]]:
    """读取新浪财务摘要 / 资产负债表：返回 {报告期: {项目名: 数值}}。"""
    params = urllib.parse.urlencode({
        "paperCode": paper,
        "source": source,
        "type": "0",
        "page": "1",
        "num": "1000",
    })
    url = ("https://quotes.sina.cn/cn/api/openapi.php/"
           "CompanyFinanceService.getFinanceReport2022?" + params)
    request = urllib.request.Request(url, headers={
        "User-Agent": "Mozilla/5.0 StockNext",
        "Referer": "https://finance.sina.com.cn",
    })
    raw = urllib.request.urlopen(request, timeout=20).read().decode("utf-8", "ignore")
    data = json.loads(raw)
    report_list = data["result"]["data"]["report_list"]
    result: dict[str, dict[str, Any]] = {}
    for period, payload in report_list.items():
        items = payload.get("data") or []
        mapping: dict[str, Any] = {}
        for item in items:
            title = text(item.get("item_title"))
            if title:
                mapping[title] = item.get("item_value")
        result[str(period)] = mapping
    return result


def from_sina(code: str, years: int) -> dict[str, Any] | None:
    paper = sina_paper_code(code)
    abstract = _sina_report(paper, "gjzb")
    balance = _sina_report(paper, "fzb")
    periods = sorted(p for p in set(abstract) | set(balance)
                     if len(p) == 8 and p.endswith("1231") and p[:4].isdigit())
    if not periods:
        return None
    periods = periods[-(years + 1):]

    rows: list[dict[str, Any]] = []
    for period in periods:
        abstract_row = abstract.get(period, {})
        balance_row = balance.get(period, {})
        parent_equity = None
        for label in ("归属于母公司股东权益合计", "归属于母公司股东的权益", "归属于母公司所有者权益合计",
                      "所有者权益(或股东权益)合计", "股东权益"):
            parent_equity = num_or_none(balance_row.get(label))
            if parent_equity is not None:
                break
        rows.append({
            "period": period,
            "totalRevenue": round_or_none(abstract_row.get("营业总收入")),
            "netProfit": round_or_none(abstract_row.get("净利润")),
            "attributableNetProfit": round_or_none(abstract_row.get("归母净利润")),
            "deductedNetProfit": round_or_none(abstract_row.get("扣非净利润")),
            "operatingCashFlow": round_or_none(abstract_row.get("经营现金流量净额")),
            "totalAssets": round_or_none(balance_row.get("资产总计")),
            "parentEquity": round_or_none(parent_equity),
            "monetaryFunds": round_or_none(balance_row.get("货币资金")),
            "inventory": round_or_none(balance_row.get("存货")),
            "basicEps": round_or_none(abstract_row.get("基本每股收益")),
            "grossMarginPct": round_or_none(abstract_row.get("毛利率")),
            "netMarginPct": round_or_none(abstract_row.get("销售净利率")),
            "roePct": round_or_none(abstract_row.get("净资产收益率(ROE)")),
            "debtRatioPct": round_or_none(abstract_row.get("资产负债率")),
        })

    if not rows or all(r["totalRevenue"] is None and r["attributableNetProfit"] is None for r in rows):
        return None

    return {
        "code": code,
        "name": "",
        "years": years,
        "source": "sina",
        "note": "Tushare Pro 不可用，已回退新浪财经年度财务摘要",
        "rows": rows,
    }


def main() -> None:
    request = common.read_input()
    code = common.code6(request.get("code"))
    if len(code) != 6 or not code.isdigit():
        common.emit(False, None, f"无效的股票代码：{request.get('code')}")
        return

    try:
        years = int(request.get("years") or 5)
    except (TypeError, ValueError):
        years = 5
    years = max(1, min(10, years))

    errors: list[str] = []
    result: dict[str, Any] | None = None
    try:
        result = from_tushare(code, years)
    except Exception as exc:  # noqa: BLE001
        common.log(f"Tushare 财报数据失败: {exc}")
        errors.append(f"tushare: {exc}")

    if result is None or not result.get("rows"):
        try:
            result = from_sina(code, years)
        except Exception as exc:  # noqa: BLE001
            common.log(f"新浪财经财报数据失败: {exc}")
            errors.append(f"sina: {exc}")

    if result is None or not result.get("rows"):
        detail = " | ".join(errors[:3])
        common.emit(False, None,
                    "年度财报数据获取失败（Tushare 与新浪财经均不可用或返回为空）"
                    + (f"：{detail}" if detail else "") + "；请检查网络、Tushare Token 或稍后重试")
        return

    result["code"] = code
    result["years"] = years
    common.emit(True, result)


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:  # noqa: BLE001
        common.fail(exc)
