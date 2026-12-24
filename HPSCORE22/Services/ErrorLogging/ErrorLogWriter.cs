// Services/ErrorLogging/ErrorLogWriter.cs
// Background service: takes the queued entries and writes them to APP_ERROR_LOG (Oracle, ConnectionStrings:hps)
// in small batches. When the database cannot be written (down, table not created yet ...) the entries go to
// <FallbackFolder>/error-log-yyyyMMdd.jsonl instead (one JSON object per line) - nothing is lost - and those files
// are imported into the table automatically once a database write works again (file renamed *.imported).
// Its own problems are written to the console / debug log only (its category is excluded from the error log).
using System.Text.Json;
using Oracle.ManagedDataAccess.Client;

namespace AlphaCare.Services.ErrorLogging
{
    public sealed class ErrorLogWriter : BackgroundService
    {
        private const int BatchSize = 50;
        private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

        private readonly ErrorLogQueue _queue;
        private readonly ErrorLogOptions _options;
        private readonly IConfiguration _config;
        private readonly ILogger<ErrorLogWriter> _logger;
        private readonly string _folder;
        private DateTime _lastImportTry = DateTime.MinValue, _lastRetention = DateTime.MinValue;

        public ErrorLogWriter(ErrorLogQueue queue, ErrorLogOptions options, IConfiguration config, IHostEnvironment env, ILogger<ErrorLogWriter> logger)
        {
            _queue = queue;
            _options = options;
            _config = config;
            _logger = logger;
            _folder = FallbackFolder(options, env);
        }

        public static string FallbackFolder(ErrorLogOptions options, IHostEnvironment env) =>
            string.IsNullOrWhiteSpace(options.FallbackFolder)
                ? Path.Combine(env.ContentRootPath, "App_Data", "ErrorLogs")
                : options.FallbackFolder!;

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var batch = new List<ErrorLogEntry>(BatchSize);
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);      // let the app start first
                TryImportOnly();                                                  // files left from a DB outage / crash
                while (!stoppingToken.IsCancellationRequested)
                {
                    // wake up for new entries, or every 5 minutes for the file import / retention
                    var wait = _queue.Reader.WaitToReadAsync(stoppingToken).AsTask();
                    var done = await Task.WhenAny(wait, Task.Delay(TimeSpan.FromMinutes(5), stoppingToken));
                    if (done == wait && !await wait) break;                       // queue completed

                    batch.Clear();
                    while (batch.Count < BatchSize && _queue.Reader.TryRead(out var e)) batch.Add(e);
                    if (batch.Count > 0) Flush(batch);
                    else TryImportOnly();
                    Housekeeping();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _logger.LogWarning("Error log writer stopped: {Reason}", ex.Message);       // never take the app down
            }
            finally
            {
                // app shutting down: write what is still queued
                batch.Clear();
                while (_queue.Reader.TryRead(out var e)) batch.Add(e);
                if (batch.Count > 0) Flush(batch);
            }
        }

        private void TryImportOnly()
        {
            try
            {
                if (Directory.Exists(_folder) && Directory.EnumerateFiles(_folder, "error-log-*.jsonl").Any()) ImportFallbackFiles();
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Error log: fallback import skipped: {Reason}", ex.GetBaseException().Message);
            }
        }

        private void Flush(List<ErrorLogEntry> batch)
        {
            try
            {
                Insert(batch);
                ImportFallbackFiles();                 // the database works (again) -> bring the file entries in
            }
            catch (Exception ex)
            {
                _logger.LogWarning("APP_ERROR_LOG not writable ({Reason}) - {Count} entr(ies) written to {Folder}",
                                   ex.GetBaseException().Message, batch.Count, _folder);
                WriteFile(batch);
            }
        }

        private OracleConnection Open()
        {
            string cs = _config.GetConnectionString("hps") ?? throw new InvalidOperationException("connection string 'hps' missing");
            var conn = new OracleConnection(cs);
            conn.Open();
            return conn;
        }

        private const string InsertSql = @"
            INSERT INTO APP_ERROR_LOG
                   (ID, ERROR_ID, LOG_TIME, LOG_LEVEL, ERROR_TYPE, SOURCE, IS_HANDLED, MODULE, CONTROLLER, ACTION,
                    HTTP_METHOD, REQUEST_URL, STAFF_ID, USER_ID, USER_NAME, CLIENT_IP, LOGGER, EXCEPTION_TYPE, ERROR_CODE,
                    MESSAGE, STACK_TRACE, TRACE_ID, MACHINE_NAME, APP_NAME, ENVIRONMENT, STATUS)
            VALUES (SEQ_APP_ERROR_LOG.NEXTVAL, :ErrorId, :LogTime, :LogLevel, :ErrorType, :Source, :Handled, :Module, :Ctrl, :Act,
                    :HttpMethod, :Url, :StaffId, :UserId, :UserName, :Ip, :LoggerName, :ExType, :ErrCode,
                    :Msg, :Stack, :TraceId, :Machine, :AppName, :EnvName, 'NEW')";

        private void Insert(List<ErrorLogEntry> entries)
        {
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            foreach (var e in entries)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.BindByName = true;
                cmd.CommandText = InsertSql;
                Add(cmd, "ErrorId", e.ErrorId, 30);
                cmd.Parameters.Add("LogTime", OracleDbType.TimeStamp).Value = e.LogTime;
                Add(cmd, "LogLevel", e.LogLevel, 12);
                Add(cmd, "ErrorType", e.ErrorType, 20);
                Add(cmd, "Source", e.Source, 20);
                Add(cmd, "Handled", e.IsHandled ? "Y" : "N", 1);
                Add(cmd, "Module", e.Module, 50);
                Add(cmd, "Ctrl", e.Controller, 100);
                Add(cmd, "Act", e.Action, 100);
                Add(cmd, "HttpMethod", e.HttpMethod, 10);
                Add(cmd, "Url", e.RequestUrl, 1000);
                Add(cmd, "StaffId", e.StaffId, 50);
                Add(cmd, "UserId", e.UserId, 50);
                Add(cmd, "UserName", e.UserName, 100);
                Add(cmd, "Ip", e.ClientIp, 50);
                Add(cmd, "LoggerName", e.Logger, 200);
                Add(cmd, "ExType", e.ExceptionType, 200);
                Add(cmd, "ErrCode", e.ErrorCode, 30);
                Add(cmd, "Msg", string.IsNullOrEmpty(e.Message) ? "(no message)" : e.Message, 1000);
                cmd.Parameters.Add("Stack", OracleDbType.Clob).Value = (object?)e.StackTrace ?? DBNull.Value;
                Add(cmd, "TraceId", e.TraceId, 100);
                Add(cmd, "Machine", e.MachineName, 100);
                Add(cmd, "AppName", e.AppName, 50);
                Add(cmd, "EnvName", e.Environment, 30);
                try { cmd.ExecuteNonQuery(); }
                catch (OracleException ox) when (ox.Number == 1)          // ORA-00001: Error ID already there (re-import) -> skip
                { }
            }
            tx.Commit();
        }

        private static void Add(OracleCommand cmd, string name, string? value, int max)
        {
            string? v = string.IsNullOrEmpty(value) ? null : (value.Length > max ? value[..max] : value);
            cmd.Parameters.Add(name, OracleDbType.Varchar2, max).Value = (object?)v ?? DBNull.Value;
        }

        // ---------------------------------------------------------------------------------------------------
        // fallback files
        // ---------------------------------------------------------------------------------------------------
        private static readonly object FileLock = new();

        private void WriteFile(List<ErrorLogEntry> entries)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                string file = Path.Combine(_folder, $"error-log-{DateTime.Now:yyyyMMdd}.jsonl");
                var lines = entries.Select(e => JsonSerializer.Serialize(e, Json));
                lock (FileLock) File.AppendAllLines(file, lines);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Error log fallback file could not be written: {Reason}", ex.Message);
            }
        }

        // the process is going down (AppDomain.UnhandledException): straight to the file, imported at the next start
        public static void WriteEmergency(ErrorLogEntry entry, string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                lock (FileLock) File.AppendAllText(Path.Combine(folder, $"error-log-{DateTime.Now:yyyyMMdd}.jsonl"),
                                                   JsonSerializer.Serialize(entry, Json) + System.Environment.NewLine);
            }
            catch { }
        }

        private void ImportFallbackFiles()
        {
            if (DateTime.Now - _lastImportTry < TimeSpan.FromMinutes(2)) return;
            _lastImportTry = DateTime.Now;
            string[] files;
            try { files = Directory.Exists(_folder) ? Directory.GetFiles(_folder, "error-log-*.jsonl") : Array.Empty<string>(); }
            catch { return; }

            foreach (string file in files.OrderBy(f => f))
            {
                try
                {
                    List<ErrorLogEntry> entries;
                    lock (FileLock)
                    {
                        entries = File.ReadAllLines(file)
                            .Where(l => l.Trim().Length > 0)
                            .Select(l => { try { return JsonSerializer.Deserialize<ErrorLogEntry>(l, Json); } catch { return null; } })
                            .Where(e => e != null && !string.IsNullOrEmpty(e.ErrorId)).Select(e => e!).ToList();
                    }
                    for (int i = 0; i < entries.Count; i += BatchSize) Insert(entries.Skip(i).Take(BatchSize).ToList());
                    lock (FileLock) File.Move(file, Path.ChangeExtension(file, ".imported"), true);
                    _logger.LogInformation("Error log: {Count} entr(ies) imported from {File}", entries.Count, Path.GetFileName(file));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning("Error log: import of {File} failed, retried later: {Reason}", Path.GetFileName(file), ex.GetBaseException().Message);
                    return;
                }
            }
        }

        // optional: delete rows older than ErrorLog:RetentionDays (once a day; 0 = never)
        private void Housekeeping()
        {
            if (_options.RetentionDays <= 0 || DateTime.Now - _lastRetention < TimeSpan.FromHours(24)) return;
            _lastRetention = DateTime.Now;
            try
            {
                using var conn = Open();
                using var cmd = conn.CreateCommand();
                cmd.BindByName = true;
                cmd.CommandText = "DELETE FROM APP_ERROR_LOG WHERE LOG_TIME < SYSTIMESTAMP - NUMTODSINTERVAL(:Days, 'DAY')";
                cmd.Parameters.Add("Days", OracleDbType.Int32).Value = Math.Max(30, _options.RetentionDays);
                int n = cmd.ExecuteNonQuery();
                if (n > 0) _logger.LogInformation("Error log retention: {Count} row(s) older than {Days} days deleted", n, _options.RetentionDays);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Error log retention failed: {Reason}", ex.GetBaseException().Message);
            }
        }
    }
}
