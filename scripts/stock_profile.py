# name: 个股 F10 简况
# desc: 拉取个股 F10 简况（公司全称、行业、地区、上市日期、市值、股本、PE/PB、主营业务、经营范围等），供「个股档案」页使用
"""读取 {"code": "600519"}，输出 StockF10Profile JSON。

优先 Tushare Pro（stock_basic / daily_basic / stock_company / daily），
未配置 token 或积分不足时回退 akshare / tkshare 的 stock_individual_info_em；
结果不做本地缓存：每次分析都重新拉取最新 F10 简况。
"""
from __future__ import annotations

import datetime as dt
import importlib
import os
import sys
from typing import Any

# embeddable Python 的 ._pth 模式不会自动把脚本目录放进 sys.path
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import _arc_common as common


def text(value: Any) -> str:
    if value is None:
        return ""
    try:
        if isinstance(value, float) and value != value:  # NaN
            return ""
    except Exception:  # noqa: BLE001
        pass
    result = str(value).strip()
    return "" if result in ("nan", "None", "NaT") else result


def pick(row: Any, *names: str) -> Any:
    for name in names:
        try:
            value = row.get(name)
        except Exception:  # noqa: BLE001
            value = None
        if value is not None and text(value) != "":
            return value
    return None


def normalize_date(value: Any) -> str:
    raw = text(value)
    digits = "".join(ch for ch in raw if ch.isdigit())
    if len(digits) >= 8:
        return f"{digits[:4]}-{digits[4:6]}-{digits[6:8]}"
    return raw


def from_tushare(code: str) -> dict[str, Any] | None:
    pro = common.tushare_pro()
    if pro is None:
        return None
    ts = common.ts_code(code)
    result: dict[str, Any] = {"code": code, "source": "tushare", "note": ""}
    got_any = False

    # 1) stock_basic：简称 / 全称 / 行业 / 地区 / 市场 / 上市日期
    try:
        basic = pro.stock_basic(
            ts_code=ts,
            fields="ts_code,symbol,name,area,industry,fullname,market,exchange,list_date,list_status",
        )
        if basic is not None and len(basic) > 0:
            row = basic.iloc[0]
            result.update({
                "name": text(pick(row, "name")),
                "fullName": text(pick(row, "fullname")),
                "industry": text(pick(row, "industry")),
                "area": text(pick(row, "area")),
                "market": text(pick(row, "market")),
                "exchange": text(pick(row, "exchange")),
                "listDate": normalize_date(pick(row, "list_date")),
            })
            got_any = True
    except Exception as exc:  # noqa: BLE001
        common.log(f"tushare stock_basic 失败: {exc}")

    # 2) daily_basic：最新有数据的交易日的估值与市值 / 股本。
    # 当天收盘数据可能尚未入库（盘中 / 晚间），所以从最近交易日往前找，最多回看 8 个交易日。
    trade_date = ""
    try:
        end = dt.date.today()
        start = end - dt.timedelta(days=24)
        cal = pro.trade_cal(exchange="SSE", start_date=start.strftime("%Y%m%d"),
                            end_date=end.strftime("%Y%m%d"), is_open="1")
        candidates = sorted([str(d) for d in cal["cal_date"].tolist() if str(d) <= end.strftime("%Y%m%d")],
                            reverse=True)[:8] if cal is not None and len(cal) > 0 else []
        basic = None
        for day in candidates:
            try:
                frame = pro.daily_basic(
                    ts_code=ts,
                    trade_date=day,
                    fields="ts_code,trade_date,close,turnover_rate,pe_ttm,pb,total_mv,circ_mv,total_share,float_share",
                )
            except Exception as exc:  # noqa: BLE001
                common.log(f"tushare daily_basic {day} 失败: {exc}")
                continue
            if frame is not None and len(frame) > 0:
                basic = frame
                trade_date = day
                break
        if basic is not None and len(basic) > 0:
            row = basic.iloc[0]
            result.update({
                "latestPrice": round(common.num(pick(row, "close")), 2),
                "turnoverRate": round(common.num(pick(row, "turnover_rate")), 2),
                "peTtm": round(common.num(pick(row, "pe_ttm")), 2),
                "pb": round(common.num(pick(row, "pb")), 2),
                # total_mv / circ_mv 单位万元 → 亿元；total_share / float_share 单位万股 → 亿股
                "totalMarketCap": round(common.num(pick(row, "total_mv")) / 1e4, 1),
                "floatMarketCap": round(common.num(pick(row, "circ_mv")) / 1e4, 1),
                "totalShares": round(common.num(pick(row, "total_share")) / 1e4, 2),
                "floatShares": round(common.num(pick(row, "float_share")) / 1e4, 2),
            })
            got_any = True
        elif candidates:
            trade_date = candidates[0]
        # 当日涨跌幅
        if trade_date:
            try:
                daily = pro.daily(ts_code=ts, trade_date=trade_date, fields="ts_code,trade_date,close,pct_chg")
                if daily is not None and len(daily) > 0:
                    result["changePercent"] = round(common.num(pick(daily.iloc[0], "pct_chg")), 2)
            except Exception as exc:  # noqa: BLE001
                common.log(f"tushare daily 涨跌幅失败: {exc}")
    except Exception as exc:  # noqa: BLE001
        common.log(f"tushare daily_basic 失败: {exc}")

    # 3) stock_company：主营业务 / 经营范围 / 网站 / 注册资本 / 成立日期 / 员工 / 董事长 / 总经理
    try:
        company = pro.stock_company(
            ts_code=ts,
            fields="ts_code,chairman,manager,reg_capital,setup_date,province,city,website,employees,main_business,business_scope",
        )
        if company is not None and len(company) > 0:
            row = company.iloc[0]
            reg = common.num(pick(row, "reg_capital"))
            result.update({
                "mainBusiness": text(pick(row, "main_business")),
                "businessScope": text(pick(row, "business_scope")),
                "website": text(pick(row, "website")),
                "regCapital": f"{reg / 1e4:.2f} 亿元" if reg > 0 else "",
                "setupDate": normalize_date(pick(row, "setup_date")),
                "employees": f"{int(common.num(pick(row, 'employees'))):,} 人" if common.num(pick(row, "employees")) > 0 else "",
                "chairMan": text(pick(row, "chairman")),
                "manager": text(pick(row, "manager")),
            })
            if result["setupDate"] and not result.get("area"):
                result["area"] = text(pick(row, "province")) or text(pick(row, "city"))
            got_any = True
            result["note"] = "Tushare Pro stock_basic / daily_basic / stock_company"
    except Exception as exc:  # noqa: BLE001
        common.log(f"tushare stock_company 失败: {exc}")

    return result if got_any else None


def from_akshare(code: str) -> dict[str, Any] | None:
    for module_name in ("tkshare", "akshare"):
        try:
            module = importlib.import_module(module_name)
        except Exception:  # noqa: BLE001
            continue
        try:
            info = module.stock_individual_info_em(symbol=code)
        except Exception as exc:  # noqa: BLE001
            common.log(f"{module_name} stock_individual_info_em 失败: {exc}")
            continue
        if info is None or len(info) == 0:
            continue
        try:
            items = {text(row.get("item")): row.get("value") for _, row in info.iterrows()}
        except Exception:  # noqa: BLE001
            items = {text(row.iloc[0]): row.iloc[-1] for _, row in info.iterrows()}
        result: dict[str, Any] = {
            "code": code,
            "name": text(items.get("股票简称")),
            "industry": text(items.get("行业")),
            "listDate": normalize_date(items.get("上市时间")),
            "totalMarketCap": round(common.num(items.get("总市值")) / 1e8, 1),
            "floatMarketCap": round(common.num(items.get("流通市值")) / 1e8, 1),
            "totalShares": round(common.num(items.get("总股本")) / 1e8, 2),
            "floatShares": round(common.num(items.get("流通股")) / 1e8, 2),
            "source": module_name,
            "note": f"{module_name} stock_individual_info_em",
        }
        if not result["name"] and not result["industry"]:
            continue
        result["mainBusiness"] = ""
        return result
    return None


def main() -> None:
    request = common.read_input()
    code = common.code6(request.get("code"))
    if len(code) != 6 or not code.isdigit():
        common.emit(False, None, f"无效的股票代码：{request.get('code')}")
        return

    errors: list[str] = []
    result: dict[str, Any] | None = None
    try:
        result = from_tushare(code)
    except Exception as exc:  # noqa: BLE001
        common.log(f"Tushare F10 失败: {exc}")
        errors.append(f"tushare: {exc}")
    if result is None:
        try:
            result = from_akshare(code)
        except Exception as exc:  # noqa: BLE001
            common.log(f"akshare F10 失败: {exc}")
            errors.append(f"akshare: {exc}")

    if result is None:
        common.emit(False, None, "F10 简况获取失败：" + " | ".join(errors[:3]) + "；可在设置页确认 Tushare Token 或 Python 环境")
        return

    result["code"] = code
    if not result.get("name"):
        result["name"] = code
    if not result.get("note"):
        result["note"] = f"{result.get('source', '')} F10 简况"
    common.emit(True, result)


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:  # noqa: BLE001
        common.fail(exc)
