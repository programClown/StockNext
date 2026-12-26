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

    /// <summary>legacy：旧版本的 auto / demo / tkshare 数据模式，现版本始终使用实时数据，此字段仅为兼容旧配置保留。</summary>
    public string DataMode { get; set; } = "auto";

    /// <summary>Tushare Pro Token；配置后行情脚本优先用 tushare（比 akshare 稳定），同时保存在本地 data\config.json。</summary>
    public string TushareToken { get; set; } = string.Empty;

    /// <summary>行情刷新间隔（秒），0 表示不自动刷新。</summary>
    public int RefreshSeconds { get; set; } = 30;

    /// <summary>选股股票池：all / sh / sz / cyb / kcb。</summary>
    public string Universe { get; set; } = "all";

    /// <summary>最近一次打开的策略 Id。</summary>
    public string LastStrategyId { get; set; } = string.Empty;

    /// <summary>AI 接口：deepseek（OpenAI 兼容，DeepSeek API）或 ccswitch（CC Switch 本机代理转接 OpenCode Go）。</summary>
    public string AiProvider { get; set; } = "deepseek";

    /// <summary>OpenAI 兼容接口根地址；留空表示只用本地规则解析。</summary>
    public string AiBaseUrl { get; set; } = "https://api.deepseek.com/v1";

    /// <summary>Bearer Key；为空时 AI 策略使用本地规则解析，完全离线。</summary>
    public string AiApiKey { get; set; } = string.Empty;

    /// <summary>模型名。</summary>
    public string AiModel { get; set; } = "deepseek-chat";

    /// <summary>CC Switch 本机代理地址（Anthropic Messages 协议），默认即 CC Switch 监听端口。</summary>
    public string CcSwitchBaseUrl { get; set; } = "http://127.0.0.1:15721";

    /// <summary>CC Switch 转接的 OpenCode Go 模型。</summary>
    public string CcSwitchModel { get; set; } = "deepseek-v4.1-flash";

    /// <summary>CC Switch 接口 Key；留空时自动读取本机 ~/.claude/settings.json 的 ANTHROPIC_AUTH_TOKEN。</summary>
    public string CcSwitchApiKey { get; set; } = string.Empty;
}
