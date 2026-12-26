using System.Globalization;
using Microsoft.Data.Sqlite;
using StockNext.Storage.Models;

namespace StockNext.Storage.Sqlite;

/// <summary>
/// SQLite 数据访问：策略、报告、运行记录、自选股。
/// 所有时间以 ISO-8601 文本存储，跨时区也能正确排序。
/// </summary>
public sealed class StockDatabase
{
    private readonly string _connectionString;

    public StockDatabase(string path)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS strategies (
                id          TEXT PRIMARY KEY,
                name        TEXT NOT NULL,
                description TEXT NOT NULL DEFAULT '',
                graph_json  TEXT NOT NULL DEFAULT '{}',
                steps_json  TEXT NOT NULL DEFAULT '[]',
                created_at  TEXT NOT NULL,
                updated_at  TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS reports (
                id         TEXT PRIMARY KEY,
                title      TEXT NOT NULL,
                kind       TEXT NOT NULL DEFAULT 'market',
                summary    TEXT NOT NULL DEFAULT '',
                markdown   TEXT NOT NULL,
                created_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS runs (
                id           TEXT PRIMARY KEY,
                kind         TEXT NOT NULL,
                title        TEXT NOT NULL DEFAULT '',
                payload_json TEXT NOT NULL DEFAULT '{}',
                result_json  TEXT NOT NULL DEFAULT '{}',
                status       TEXT NOT NULL DEFAULT 'done',
                created_at   TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS watchlist (
                code     TEXT PRIMARY KEY,
                name     TEXT NOT NULL DEFAULT '',
                note     TEXT NOT NULL DEFAULT '',
                added_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ai_ideas (
                id          TEXT PRIMARY KEY,
                prompt      TEXT NOT NULL DEFAULT '',
                reply       TEXT NOT NULL DEFAULT '',
                plan_json   TEXT NOT NULL DEFAULT '{}',
                strategy_id TEXT NOT NULL DEFAULT '',
                source      TEXT NOT NULL DEFAULT 'local',
                created_at  TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_reports_created ON reports(created_at DESC);
            CREATE INDEX IF NOT EXISTS ix_runs_created ON runs(created_at DESC);
            CREATE INDEX IF NOT EXISTS ix_ideas_created ON ai_ideas(created_at DESC);
            CREATE TABLE IF NOT EXISTS filings (
                id            TEXT PRIMARY KEY,
                stock_code    TEXT NOT NULL DEFAULT '',
                stock_name    TEXT NOT NULL DEFAULT '',
                company_name  TEXT NOT NULL DEFAULT '',
                title         TEXT NOT NULL DEFAULT '',
                report_type   TEXT NOT NULL DEFAULT '',
                period        TEXT NOT NULL DEFAULT '',
                source        TEXT NOT NULL DEFAULT 'local',
                source_url    TEXT NOT NULL DEFAULT '',
                local_path    TEXT NOT NULL DEFAULT '',
                file_hash     TEXT NOT NULL DEFAULT '',
                page_count    INTEGER NOT NULL DEFAULT 0,
                verdict       TEXT NOT NULL DEFAULT '',
                score         INTEGER NOT NULL DEFAULT 100,
                summary       TEXT NOT NULL DEFAULT '',
                analysis_json TEXT NOT NULL DEFAULT '{}',
                created_at    TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS turtle_analyses (
                id            TEXT PRIMARY KEY,
                code          TEXT NOT NULL DEFAULT '',
                name          TEXT NOT NULL DEFAULT '',
                source        TEXT NOT NULL DEFAULT 'demo',
                as_of         TEXT NOT NULL DEFAULT '',
                close         REAL NOT NULL DEFAULT 0,
                n_value       REAL NOT NULL DEFAULT 0,
                verdict       TEXT NOT NULL DEFAULT '',
                summary       TEXT NOT NULL DEFAULT '',
                analysis_json TEXT NOT NULL DEFAULT '{}',
                created_at    TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_filings_created ON filings(created_at DESC);
            CREATE INDEX IF NOT EXISTS ix_turtle_created ON turtle_analyses(created_at DESC);
            CREATE TABLE IF NOT EXISTS stock_profiles (
                id            TEXT PRIMARY KEY,
                code          TEXT NOT NULL DEFAULT '',
                name          TEXT NOT NULL DEFAULT '',
                source        TEXT NOT NULL DEFAULT 'demo',
                as_of         TEXT NOT NULL DEFAULT '',
                close         REAL NOT NULL DEFAULT 0,
                verdict       TEXT NOT NULL DEFAULT '',
                summary       TEXT NOT NULL DEFAULT '',
                analysis_json TEXT NOT NULL DEFAULT '{}',
                created_at    TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_profiles_created ON stock_profiles(created_at DESC);
            -- 不再保存个股档案 / 海龟分析的历史结果：启动时清空旧记录（表保留以兼容旧库结构）。
            DELETE FROM stock_profiles;
            DELETE FROM turtle_analyses;
            """;
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    // ---------------- 策略 ----------------

    public async Task<List<StrategyRecord>> ListStrategiesAsync(CancellationToken ct = default)
    {
        var result = new List<StrategyRecord>();
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name, description, graph_json, steps_json, created_at, updated_at FROM strategies ORDER BY updated_at DESC";
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            result.Add(new StrategyRecord
            {
                Id = reader.GetString(0),
                Name = reader.GetString(1),
                Description = reader.GetString(2),
                GraphJson = reader.GetString(3),
                StepsJson = reader.GetString(4),
                CreatedAt = ParseDate(reader.GetString(5)),
                UpdatedAt = ParseDate(reader.GetString(6))
            });
        }

        return result;
    }

    public async Task<StrategyRecord?> GetStrategyAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name, description, graph_json, steps_json, created_at, updated_at FROM strategies WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            return null;

        return new StrategyRecord
        {
            Id = reader.GetString(0),
            Name = reader.GetString(1),
            Description = reader.GetString(2),
            GraphJson = reader.GetString(3),
            StepsJson = reader.GetString(4),
            CreatedAt = ParseDate(reader.GetString(5)),
            UpdatedAt = ParseDate(reader.GetString(6))
        };
    }

    public async Task UpsertStrategyAsync(StrategyRecord record, CancellationToken ct = default)
    {
        record.UpdatedAt = DateTime.Now;
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO strategies (id, name, description, graph_json, steps_json, created_at, updated_at)
            VALUES ($id, $name, $description, $graph, $steps, $created, $updated)
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                description = excluded.description,
                graph_json = excluded.graph_json,
                steps_json = excluded.steps_json,
                updated_at = excluded.updated_at
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$name", record.Name);
        command.Parameters.AddWithValue("$description", record.Description);
        command.Parameters.AddWithValue("$graph", record.GraphJson);
        command.Parameters.AddWithValue("$steps", record.StepsJson);
        command.Parameters.AddWithValue("$created", ToText(record.CreatedAt));
        command.Parameters.AddWithValue("$updated", ToText(record.UpdatedAt));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteStrategyAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM strategies WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    // ---------------- 报告 ----------------

    public async Task<List<ReportRecord>> ListReportsAsync(CancellationToken ct = default)
    {
        var result = new List<ReportRecord>();
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        // 列表只需要摘要，正文留到打开时再取，避免一次读入几十篇 Markdown。
        command.CommandText = "SELECT id, title, kind, summary, '', created_at FROM reports ORDER BY created_at DESC";
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            result.Add(new ReportRecord
            {
                Id = reader.GetString(0),
                Title = reader.GetString(1),
                Kind = reader.GetString(2),
                Summary = reader.GetString(3),
                CreatedAt = ParseDate(reader.GetString(5))
            });
        }

        return result;
    }

    public async Task<ReportRecord?> GetReportAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, title, kind, summary, markdown, created_at FROM reports WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            return null;

        return new ReportRecord
        {
            Id = reader.GetString(0),
            Title = reader.GetString(1),
            Kind = reader.GetString(2),
            Summary = reader.GetString(3),
            Markdown = reader.GetString(4),
            CreatedAt = ParseDate(reader.GetString(5))
        };
    }

    public async Task AddReportAsync(ReportRecord record, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO reports (id, title, kind, summary, markdown, created_at)
            VALUES ($id, $title, $kind, $summary, $markdown, $created)
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$title", record.Title);
        command.Parameters.AddWithValue("$kind", record.Kind);
        command.Parameters.AddWithValue("$summary", record.Summary);
        command.Parameters.AddWithValue("$markdown", record.Markdown);
        command.Parameters.AddWithValue("$created", ToText(record.CreatedAt));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteReportAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM reports WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> DeleteAllReportsAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM reports";
        return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    // ---------------- 运行记录 ----------------

    public async Task AddRunAsync(RunRecord record, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO runs (id, kind, title, payload_json, result_json, status, created_at)
            VALUES ($id, $kind, $title, $payload, $result, $status, $created)
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$kind", record.Kind);
        command.Parameters.AddWithValue("$title", record.Title);
        command.Parameters.AddWithValue("$payload", record.PayloadJson);
        command.Parameters.AddWithValue("$result", record.ResultJson);
        command.Parameters.AddWithValue("$status", record.Status);
        command.Parameters.AddWithValue("$created", ToText(record.CreatedAt));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    // ---------------- AI 策略历史 ----------------

    public async Task<List<AiIdeaRecord>> ListAiIdeasAsync(CancellationToken ct = default)
    {
        var result = new List<AiIdeaRecord>();
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, prompt, reply, plan_json, strategy_id, source, created_at
            FROM ai_ideas ORDER BY created_at DESC LIMIT 100
            """;
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            result.Add(new AiIdeaRecord
            {
                Id = reader.GetString(0),
                Prompt = reader.GetString(1),
                Reply = reader.GetString(2),
                PlanJson = reader.GetString(3),
                StrategyId = reader.GetString(4),
                Source = reader.GetString(5),
                CreatedAt = ParseDate(reader.GetString(6))
            });
        }

        return result;
    }

    public async Task<AiIdeaRecord?> GetAiIdeaAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, prompt, reply, plan_json, strategy_id, source, created_at
            FROM ai_ideas WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            return null;

        return new AiIdeaRecord
        {
            Id = reader.GetString(0),
            Prompt = reader.GetString(1),
            Reply = reader.GetString(2),
            PlanJson = reader.GetString(3),
            StrategyId = reader.GetString(4),
            Source = reader.GetString(5),
            CreatedAt = ParseDate(reader.GetString(6))
        };
    }

    public async Task AddAiIdeaAsync(AiIdeaRecord record, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ai_ideas (id, prompt, reply, plan_json, strategy_id, source, created_at)
            VALUES ($id, $prompt, $reply, $plan, $strategy, $source, $created)
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$prompt", record.Prompt);
        command.Parameters.AddWithValue("$reply", record.Reply);
        command.Parameters.AddWithValue("$plan", record.PlanJson);
        command.Parameters.AddWithValue("$strategy", record.StrategyId);
        command.Parameters.AddWithValue("$source", record.Source);
        command.Parameters.AddWithValue("$created", ToText(record.CreatedAt));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteAiIdeaAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM ai_ideas WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    // ---------------- 财报研读（按《手把手教你读财报》提取） ----------------

    public async Task<List<FilingRecord>> ListFilingsAsync(CancellationToken ct = default)
    {
        var result = new List<FilingRecord>();
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        // 列表不带整份 analysis_json，打开某一份时再读取。
        command.CommandText = """
            SELECT id, stock_code, stock_name, company_name, title, report_type, period, source, source_url,
                   local_path, file_hash, page_count, verdict, score, summary, '{}', created_at
            FROM filings ORDER BY created_at DESC LIMIT 200
            """;
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
            result.Add(ReadFiling(reader));
        return result;
    }

    public async Task<FilingRecord?> GetFilingAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, stock_code, stock_name, company_name, title, report_type, period, source, source_url,
                   local_path, file_hash, page_count, verdict, score, summary, analysis_json, created_at
            FROM filings WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadFiling(reader) : null;
    }

    public async Task AddFilingAsync(FilingRecord record, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO filings (id, stock_code, stock_name, company_name, title, report_type, period, source,
                source_url, local_path, file_hash, page_count, verdict, score, summary, analysis_json, created_at)
            VALUES ($id, $code, $name, $company, $title, $type, $period, $source, $url, $path, $hash, $pages,
                $verdict, $score, $summary, $json, $created)
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$code", record.StockCode);
        command.Parameters.AddWithValue("$name", record.StockName);
        command.Parameters.AddWithValue("$company", record.CompanyName);
        command.Parameters.AddWithValue("$title", record.Title);
        command.Parameters.AddWithValue("$type", record.ReportType);
        command.Parameters.AddWithValue("$period", record.Period);
        command.Parameters.AddWithValue("$source", record.Source);
        command.Parameters.AddWithValue("$url", record.SourceUrl);
        command.Parameters.AddWithValue("$path", record.LocalPath);
        command.Parameters.AddWithValue("$hash", record.FileHash);
        command.Parameters.AddWithValue("$pages", record.PageCount);
        command.Parameters.AddWithValue("$verdict", record.Verdict);
        command.Parameters.AddWithValue("$score", record.Score);
        command.Parameters.AddWithValue("$summary", record.Summary);
        command.Parameters.AddWithValue("$json", record.AnalysisJson);
        command.Parameters.AddWithValue("$created", ToText(record.CreatedAt));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteFilingAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM filings WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static FilingRecord ReadFiling(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        StockCode = reader.GetString(1),
        StockName = reader.GetString(2),
        CompanyName = reader.GetString(3),
        Title = reader.GetString(4),
        ReportType = reader.GetString(5),
        Period = reader.GetString(6),
        Source = reader.GetString(7),
        SourceUrl = reader.GetString(8),
        LocalPath = reader.GetString(9),
        FileHash = reader.GetString(10),
        PageCount = reader.GetInt32(11),
        Verdict = reader.GetString(12),
        Score = reader.GetInt32(13),
        Summary = reader.GetString(14),
        AnalysisJson = reader.GetString(15),
        CreatedAt = ParseDate(reader.GetString(16))
    };

    // ---------------- 海龟交易法则分析 ----------------

    public async Task<List<TurtleRecord>> ListTurtleAnalysesAsync(CancellationToken ct = default)
    {
        var result = new List<TurtleRecord>();
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, code, name, source, as_of, close, n_value, verdict, summary, '{}', created_at
            FROM turtle_analyses ORDER BY created_at DESC LIMIT 200
            """;
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
            result.Add(ReadTurtle(reader));
        return result;
    }

    public async Task<TurtleRecord?> GetTurtleAnalysisAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, code, name, source, as_of, close, n_value, verdict, summary, analysis_json, created_at
            FROM turtle_analyses WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadTurtle(reader) : null;
    }

    public async Task AddTurtleAnalysisAsync(TurtleRecord record, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO turtle_analyses (id, code, name, source, as_of, close, n_value, verdict, summary,
                analysis_json, created_at)
            VALUES ($id, $code, $name, $source, $asof, $close, $n, $verdict, $summary, $json, $created)
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$code", record.Code);
        command.Parameters.AddWithValue("$name", record.Name);
        command.Parameters.AddWithValue("$source", record.Source);
        command.Parameters.AddWithValue("$asof", record.AsOf);
        command.Parameters.AddWithValue("$close", record.Close);
        command.Parameters.AddWithValue("$n", record.NValue);
        command.Parameters.AddWithValue("$verdict", record.Verdict);
        command.Parameters.AddWithValue("$summary", record.Summary);
        command.Parameters.AddWithValue("$json", record.AnalysisJson);
        command.Parameters.AddWithValue("$created", ToText(record.CreatedAt));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteTurtleAnalysisAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM turtle_analyses WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static TurtleRecord ReadTurtle(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        Code = reader.GetString(1),
        Name = reader.GetString(2),
        Source = reader.GetString(3),
        AsOf = reader.GetString(4),
        Close = reader.GetDouble(5),
        NValue = reader.GetDouble(6),
        Verdict = reader.GetString(7),
        Summary = reader.GetString(8),
        AnalysisJson = reader.GetString(9),
        CreatedAt = ParseDate(reader.GetString(10))
    };

    // ---------------- 个股档案（F10 简况 + 走势形态） ----------------

    public async Task<List<ProfileRecord>> ListProfilesAsync(CancellationToken ct = default)
    {
        var result = new List<ProfileRecord>();
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, code, name, source, as_of, close, verdict, summary, '{}', created_at
            FROM stock_profiles ORDER BY created_at DESC LIMIT 200
            """;
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
            result.Add(ReadProfile(reader));
        return result;
    }

    public async Task<ProfileRecord?> GetProfileAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, code, name, source, as_of, close, verdict, summary, analysis_json, created_at
            FROM stock_profiles WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadProfile(reader) : null;
    }

    public async Task AddProfileAsync(ProfileRecord record, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO stock_profiles (id, code, name, source, as_of, close, verdict, summary, analysis_json, created_at)
            VALUES ($id, $code, $name, $source, $asof, $close, $verdict, $summary, $json, $created)
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$code", record.Code);
        command.Parameters.AddWithValue("$name", record.Name);
        command.Parameters.AddWithValue("$source", record.Source);
        command.Parameters.AddWithValue("$asof", record.AsOf);
        command.Parameters.AddWithValue("$close", record.Close);
        command.Parameters.AddWithValue("$verdict", record.Verdict);
        command.Parameters.AddWithValue("$summary", record.Summary);
        command.Parameters.AddWithValue("$json", record.AnalysisJson);
        command.Parameters.AddWithValue("$created", ToText(record.CreatedAt));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteProfileAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM stock_profiles WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static ProfileRecord ReadProfile(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        Code = reader.GetString(1),
        Name = reader.GetString(2),
        Source = reader.GetString(3),
        AsOf = reader.GetString(4),
        Close = reader.GetDouble(5),
        Verdict = reader.GetString(6),
        Summary = reader.GetString(7),
        AnalysisJson = reader.GetString(8),
        CreatedAt = ParseDate(reader.GetString(9))
    };

    // ---------------- 自选股 ----------------

    public async Task<List<WatchItem>> ListWatchlistAsync(CancellationToken ct = default)
    {
        var result = new List<WatchItem>();
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT code, name, note, added_at FROM watchlist ORDER BY added_at DESC";
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            result.Add(new WatchItem
            {
                Code = reader.GetString(0),
                Name = reader.GetString(1),
                Note = reader.GetString(2),
                AddedAt = ParseDate(reader.GetString(3))
            });
        }

        return result;
    }

    public async Task AddWatchAsync(WatchItem item, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO watchlist (code, name, note, added_at) VALUES ($code, $name, $note, $added)
            ON CONFLICT(code) DO UPDATE SET name = excluded.name, note = excluded.note
            """;
        command.Parameters.AddWithValue("$code", item.Code);
        command.Parameters.AddWithValue("$name", item.Name);
        command.Parameters.AddWithValue("$note", item.Note);
        command.Parameters.AddWithValue("$added", ToText(item.AddedAt));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task RemoveWatchAsync(string code, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM watchlist WHERE code = $code";
        command.Parameters.AddWithValue("$code", code);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        return connection;
    }

    private static string ToText(DateTime value) => value.ToString("o", CultureInfo.InvariantCulture);

    private static DateTime ParseDate(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : DateTime.Now;
}
