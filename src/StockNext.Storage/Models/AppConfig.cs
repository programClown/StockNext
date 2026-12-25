namespace StockNext.Storage.Models;

/// <summary>config.json 的全部字段。所有字段都可留空用默认值。</summary>
public sealed class AppConfig
{
    /// <summary>dark / light / system</summary>
    public string Theme { get; set; } = "dark";

    /// <summary>Arc 强调色：neutral / violet / blue / green / amber / orange / coral / rose。</summary>
    public string Accent { get; set; } = "green";

    /// <summary>桌面信息密度：Arc Compact。</summary>
    public bool Compact { get; set; } = true;

    /// <summary>首次进入脚本页时是否自动创建虚拟环境并安装依赖。</summary>
    public bool AutoSetupPython { get; set; }

    /// <summary>auto / demo / tkshare。auto 在 Python 就绪时用实时数据，否则回退内置演示数据。</summary>
    public string DataMode { get; set; } = "auto";

    /// <summary>Tushare Pro Token；配置后行情脚本优先用 tushare（比 akshare 稳定），同时保存在本地 data\config.json。</summary>
    public string TushareToken { get; set; } = string.Empty;

    /// <summary>行情刷新间隔（秒），0 表示不自动刷新。</summary>
    public int RefreshSeconds { get; set; } = 30;

    /// <summary>选股股票池：all / sh / sz / cyb / kcb。</summary>
    public string Universe { get; set; } = "all";

    /// <summary>最近一次打开的策略 Id。</summary>
    public string LastStrategyId { get; set; } = string.Empty;

    /// <summary>OpenAI 兼容接口根地址；留空表示只用本地规则解析。</summary>
    public string AiBaseUrl { get; set; } = "https://api.deepseek.com/v1";

    /// <summary>Bearer Key；为空时 AI 策略使用本地规则解析，完全离线。</summary>
    public string AiApiKey { get; set; } = string.Empty;

    /// <summary>模型名。</summary>
    public string AiModel { get; set; } = "deepseek-chat";
}
