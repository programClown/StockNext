# name: 市场资讯
# desc: 过去一周（含今天）财经舆论、宏观政策与板块新闻（新浪滚动 + 东方财富搜索，带原文链接）
"""输出新闻列表，字段与 C# 的 MarketNewsResult / NewsItem 对应（camelCase）。

输入（stdin，可选）：
    {"sectors": ["半导体", "银行"], "days": 7}
输出：过去 days 天内（含今天）的新闻，按时间倒序，category 为 policy / market / sector。
"""
from __future__ import annotations

import datetime as dt
import json
import os
import re
import sys
import urllib.parse
import urllib.request
from typing import Any

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import _arc_common as common

USER_AGENT = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) StockNext"

# 宏观政策关键词：用于筛选东方财富搜索结果，避免把无关新闻混进政策分析。
POLICY_TERMS = [
    "国务院", "中国人民银行", "人民银行", "央行", "证监会", "财政部", "发改委", "发展改革委",
    "工信部", "商务部", "金融监管总局", "货币政策", "财政政策", "降准", "降息", "资本市场",
    "中央经济工作会议", "扩大内需", "特别国债", "专项债", "产业政策", "新质生产力", "十五五",
    "反内卷", "中长期资金", "汇率", "利率", "LPR", "MLF", "逆回购", "税收", "补贴",
    "以旧换新", "设备更新", "房地产", "楼市", "民营经济", "科技创新", "促消费", "稳增长",
]
STRONG_CN_TERMS = [
    "国务院", "中国人民银行", "人民银行", "证监会", "财政部", "发改委", "发展改革委", "工信部",
    "商务部", "金融监管总局", "中央经济工作会议", "政府工作报告", "十五五",
]
POLICY_QUERIES = [
    "央行 货币政策",
    "国务院 政策",
    "证监会 资本市场",
    "财政部 发改委 政策",
    "宏观政策 扩大内需",
]


def _request_text(url: str, referer: str = "https://finance.sina.com.cn/", timeout: float = 12.0) -> str:
    request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT, "Referer": referer})
    return urllib.request.urlopen(request, timeout=timeout).read().decode("utf-8", "ignore")


def _clean(text: Any, limit: int = 180) -> str:
    value = re.sub(r"<[^>]+>", "", str(text or ""))
    value = re.sub(r"\s+", " ", value).strip()
    return value[:limit]


def _parse_dt(value: Any) -> dt.datetime | None:
    text = str(value or "").strip()
    if not text:
        return None
    text = text.replace("T", " ")[:19]
    for fmt in ("%Y-%m-%d %H:%M:%S", "%Y-%m-%d %H:%M", "%Y-%m-%d"):
        try:
            return dt.datetime.strptime(text[:len(dt.datetime.now().strftime(fmt))], fmt)
        except ValueError:
            continue
    return None


MACRO_TERMS = [
    "货币政策", "财政政策", "降准", "降息", "中央经济工作会议", "扩大内需", "特别国债", "专项债",
    "资本市场", "产业政策", "新质生产力", "十五五", "反内卷", "中长期资金", "稳增长", "促消费",
    "汇率", "利率", "LPR", "MLF", "逆回购", "税收", "补贴", "以旧换新", "设备更新", "房地产",
    "楼市", "民营经济", "科技创新", "国务院", "发改委", "发展改革委", "财政部", "商务部", "工信部",
    "金融监管总局", "政府工作报告", "一行一局一会", "监管政策", "改革", "规划", "部署",
]
ENFORCEMENT_TERMS = ["立案", "处罚", "警示函", "问询函", "关注函", "退市", "冻结", "减持", "被罚"]


def _policy_hits(text: str) -> int:
    return sum(1 for term in POLICY_TERMS if term in text)


def _is_relevant_policy(title: str, content: str) -> bool:
    text = f"{title} {content}"
    if any(term in title for term in ENFORCEMENT_TERMS):
        return False
    if not any(term in text for term in MACRO_TERMS):
        return False
    strong = any(term in text for term in STRONG_CN_TERMS)
    if not strong and any(term in title for term in ("美国", "日本", "印度", "欧洲", "英国", "韩国", "俄罗斯", "美联储")):
        return False
    return _policy_hits(text) > 0


def _sina_items(lid: int, num: int, start: dt.datetime) -> list[dict[str, Any]]:
    url = f"https://feed.mix.sina.com.cn/api/roll/get?pageid=153&lid={lid}&num={num}&page=1"
    raw = _request_text(url)
    payload = json.loads(raw)
    data = payload.get("result", {}).get("data", []) or []
    items: list[dict[str, Any]] = []
    for entry in data:
        if not isinstance(entry, dict):
            continue
        title = _clean(entry.get("title"), 200)
        link = str(entry.get("url") or entry.get("wapurl") or "").strip()
        if not title or not link.startswith("http"):
            continue
        try:
            published = dt.datetime.fromtimestamp(int(entry.get("ctime") or 0))
        except (TypeError, ValueError, OSError):
            continue
        if published < start:
            continue
        summary = _clean(entry.get("summary") or entry.get("intro") or entry.get("wapsummary"), 180)
        category = "policy" if _is_relevant_policy(title, summary) else "market"
        items.append({
            "title": title,
            "url": link,
            "source": str(entry.get("media_name") or "新浪财经").strip() or "新浪财经",
            "summary": summary,
            "publishedAt": published.strftime("%Y-%m-%d %H:%M:%S"),
            "category": category,
            "sector": "",
        })
    return items


def _eastmoney_search(keyword: str, page_size: int) -> list[dict[str, Any]]:
    param = {
        "uid": "",
        "keyword": keyword,
        "type": ["cmsArticleWebOld"],
        "client": "web",
        "clientType": "web",
        "clientVersion": "curr",
        "param": {
            "cmsArticleWebOld": {
                "searchScope": "default",
                "sort": "time",
                "pageIndex": 1,
                "pageSize": page_size,
                "preTag": "",
                "postTag": "",
            }
        },
    }
    url = ("https://search-api-web.eastmoney.com/search/jsonp?cb=cb&param="
           + urllib.parse.quote(json.dumps(param, ensure_ascii=False)))
    raw = _request_text(url, referer="https://so.eastmoney.com/", timeout=12.0)
    left = raw.find("(")
    right = raw.rfind(")")
    if left < 0 or right <= left:
        return []
    payload = json.loads(raw[left + 1:right])
    return payload.get("result", {}).get("cmsArticleWebOld", []) or []


def _eastmoney_items(keyword: str, page_size: int, start: dt.datetime,
                     category: str, sector: str = "") -> list[dict[str, Any]]:
    items: list[dict[str, Any]] = []
    keywords = [part for part in keyword.split() if part]
    for entry in _eastmoney_search(keyword, page_size):
        if not isinstance(entry, dict):
            continue
        title = _clean(entry.get("title"), 200)
        link = str(entry.get("url") or "").strip()
        content = _clean(entry.get("content"), 240)
        if not title or not link.startswith("http"):
            continue
        published = _parse_dt(entry.get("date"))
        if published is None or published < start or published > dt.datetime.now() + dt.timedelta(hours=2):
            continue
        text = f"{title} {content}"
        if category == "policy":
            if not _is_relevant_policy(title, content):
                continue
        elif sector:
            if sector not in title and not (sector in content and any(
                    word in title for word in ("资金", "板块", "主力", "净流入", "净流出", "涨", "跌", "行业", "概念", "ETF"))):
                continue
        items.append({
            "title": title,
            "url": link,
            "source": str(entry.get("mediaName") or "东方财富").strip() or "东方财富",
            "summary": content,
            "publishedAt": published.strftime("%Y-%m-%d %H:%M:%S"),
            "category": category,
            "sector": sector,
        })
    return items


def main() -> None:
    payload = common.read_input()
    days = int(common.num(payload.get("days"), 7))
    days = max(1, min(days, 14))
    sectors: list[str] = []
    for value in payload.get("sectors") or []:
        name = str(value or "").strip()
        if name and name not in sectors and len(name) <= 12:
            sectors.append(name)
    sectors = sectors[:4]

    now = dt.datetime.now()
    start = (now - dt.timedelta(days=days - 1)).replace(hour=0, minute=0, second=0, microsecond=0)

    collected: list[dict[str, Any]] = []
    try:
        collected.extend(_sina_items(2517, 100, start))
        collected.extend(_sina_items(2516, 100, start))
    except Exception as exc:  # noqa: BLE001
        common.log(f"新浪滚动新闻失败: {exc}")

    for query in POLICY_QUERIES:
        try:
            collected.extend(_eastmoney_items(query, 30, start, "policy"))
        except Exception as exc:  # noqa: BLE001
            common.log(f"东方财富政策搜索失败（{query}）: {exc}")

    for sector in sectors:
        try:
            collected.extend(_eastmoney_items(f"{sector} 板块", 12, start, "sector", sector))
        except Exception as exc:  # noqa: BLE001
            common.log(f"东方财富板块搜索失败（{sector}）: {exc}")

    # 去重（URL 或同标题），按时间倒序；政策 / 板块优先保留。
    seen_urls: set[str] = set()
    seen_titles: set[str] = set()
    unique: list[dict[str, Any]] = []
    for item in sorted(collected, key=lambda x: x["publishedAt"], reverse=True):
        norm_title = re.sub(r"\s+", "", item["title"])[:40]
        if item["url"] in seen_urls or norm_title in seen_titles:
            continue
        seen_urls.add(item["url"])
        seen_titles.add(norm_title)
        unique.append(item)

    policy = [item for item in unique if item["category"] == "policy"][:24]
    sector_items = [item for item in unique if item["category"] == "sector"][:24]
    market = [item for item in unique if item["category"] == "market"][:32]
    items = sorted(policy + sector_items + market, key=lambda x: x["publishedAt"], reverse=True)

    data = {
        "fetchedAt": now.strftime("%Y-%m-%d %H:%M:%S"),
        "windowStart": start.strftime("%Y-%m-%d"),
        "windowEnd": now.strftime("%Y-%m-%d"),
        "days": days,
        "focusSectors": sectors,
        "note": "新浪财经滚动新闻 + 东方财富搜索",
        "items": items,
    }
    common.emit(True, data, "")


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:  # noqa: BLE001
        common.fail(exc)
