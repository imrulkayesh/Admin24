// Services/ErrorLogging/ErrorLoggerProvider.cs
// An ILoggerProvider next to the console/debug loggers: every log call at "ErrorLog:MinLevel" (default Error)
// or higher - from any controller, repository, service, background task or the framework itself - becomes an
// APP_ERROR_LOG entry. The ~75 existing "_logger.LogError(ex, ...)" calls in the modules are therefore captured
// without changing them, and the framework's "unhandled exception" log (ExceptionHandlerMiddleware) gives the
// crash entries. Request context (module, controller/action, URL, user, IP) is read from the current HttpContext.
// Never throws: logging must not break the request that is logging.
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Http.Features;

namespace AlphaCare.Services.ErrorLogging
{
    public sealed class ErrorLoggerProvider : ILoggerProvider
    {
        private readonly ErrorLogQueue _queue;
        private readonly IHttpContextAccessor _http;
        private readonly ErrorLogOptions _options;
        private readonly string _environment;
        private readonly LogLevel _minLevel;

        public ErrorLoggerProvider(ErrorLogQueue queue, IHttpContextAccessor http, ErrorLogOptions options, string environment)
        {
            _queue = queue;
            _http = http;
            _options = options;
            _environment = environment;
            _minLevel = Enum.TryParse<LogLevel>(options.MinLevel, true, out var l) && l >= LogLevel.Warning && l < LogLevel.None ? l : LogLevel.Error;
        }

        public ILogger CreateLogger(string categoryName) => new ErrorLogger(categoryName, this);
        public void Dispose() { }

        // the error log's own classes (writer / repository) must not log into themselves (endless loop when the DB is down)
        private static bool Excluded(string category) =>
            category.StartsWith("AlphaCare.Services.ErrorLogging", StringComparison.Ordinal) ||
            category.EndsWith(".ErrorLogRepository", StringComparison.Ordinal);

        private sealed class ErrorLogger : ILogger
        {
            private readonly string _category;
            private readonly ErrorLoggerProvider _p;
            private readonly bool _excluded;

            public ErrorLogger(string category, ErrorLoggerProvider p)
            {
                _category = category;
                _p = p;
                _excluded = Excluded(category);
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) =>
                _p._options.Enabled && !_excluded && logLevel >= _p._minLevel && logLevel != LogLevel.None;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel)) return;
                try
                {
                    string message;
                    try { message = formatter(state, exception) ?? ""; } catch { message = state?.ToString() ?? ""; }

                    bool unhandled = exception != null &&
                        (_category.StartsWith("Microsoft.AspNetCore.Diagnostics", StringComparison.Ordinal) ||
                         _category.StartsWith("Microsoft.AspNetCore.Server", StringComparison.Ordinal));

                    ErrorLogCapture.Capture(_p._queue, _p._options, _p._environment, _p._http.HttpContext,
                                            exception, message, logLevel.ToString(), _category, !unhandled);
                }
                catch
                {
                    // never let logging break the caller
                }
            }
        }
    }

    // builds the entries (used by the logger provider and by the global unhandled-exception hooks)
    public static class ErrorLogCapture
    {
        private const string ItemErrorId = "__ErrorLog.ErrorId";
        private const string ItemLogged = "__ErrorLog.Logged";
        internal const string ItemSession = "__ErrorLog.Session";

        // the Error ID of the error that happened in this request (shown on the error page / in the JSON answer)
        public static string? GetErrorId(HttpContext? context) =>
            context?.Items.TryGetValue(ItemErrorId, out var v) == true ? v as string : null;

        public static string? Capture(ErrorLogQueue queue, ErrorLogOptions options, string environment, HttpContext? ctx,
                                      Exception? ex, string message, string level, string logger, bool handled,
                                      Action<ErrorLogEntry>? writeDirect = null)
        {
            // the same exception object logged twice in one request (repository logs + rethrows, the controller or
            // the exception handler logs it again) -> one entry; the first Error ID stays the reference
            List<(Exception Ex, string Id)>? logged = null;
            if (ctx != null && ex != null)
            {
                logged = ctx.Items.TryGetValue(ItemLogged, out var o) && o is List<(Exception, string)> l ? l : null;
                if (logged != null)
                    foreach (var (e, id) in logged)
                        if (ReferenceEquals(e, ex))
                        {
                            if (!handled) ctx.Items[ItemErrorId] = id;
                            return id;
                        }
            }

            var now = DateTime.Now;
            var entry = new ErrorLogEntry
            {
                ErrorId = ErrorLogEntry.NewErrorId(now),
                LogTime = now,
                LogLevel = level,
                IsHandled = handled,
                Source = ctx != null ? "Request" : "Background",
                Logger = Cut(logger, 200),
                MachineName = Cut(System.Environment.MachineName, 100),
                AppName = Cut(options.AppName, 50),
                Environment = Cut(environment, 30)
            };

            // ---- exception ----
            string text = message.Trim();
            if (ex != null)
            {
                var root = ex is AggregateException ag && ag.InnerExceptions.Count == 1 ? ag.InnerExceptions[0] : ex;
                entry.ExceptionType = Cut(root.GetType().FullName, 200);
                (entry.ErrorType, entry.ErrorCode) = Classify(ex, logger);
                string baseMsg = root.GetBaseException().Message;
                if (text.Length == 0) text = root.Message;
                if (!string.IsNullOrWhiteSpace(baseMsg) && !text.Contains(baseMsg, StringComparison.Ordinal)) text += " -> " + baseMsg;
                entry.StackTrace = ErrorLogSanitizer.Text(ex.ToString(), 30000);
            }
            else
            {
                entry.ErrorType = logger.Contains("HttpClient", StringComparison.Ordinal) || logger.EndsWith("ApiService", StringComparison.Ordinal)
                    ? "API" : "Application";
            }
            entry.Message = ErrorLogSanitizer.Text(text.Length == 0 ? "(no message)" : text, 1000)!;

            // ---- request ----
            if (ctx != null)
            {
                try
                {
                    var rv = ctx.Request.RouteValues;
                    entry.Controller = Cut(rv.TryGetValue("controller", out var c) ? c?.ToString() : null, 100);
                    entry.Action = Cut(rv.TryGetValue("action", out var a) ? a?.ToString() : null, 100);
                    entry.HttpMethod = Cut(ctx.Request.Method, 10);
                    entry.RequestUrl = ErrorLogSanitizer.Url(ctx.Request.PathBase.Value, ctx.Request.Path.Value, ctx.Request.QueryString.Value);
                    entry.ClientIp = Cut(ctx.Connection.RemoteIpAddress?.ToString(), 50);
                    entry.TraceId = Cut(Activity.Current?.Id ?? ctx.TraceIdentifier, 100);
                }
                catch { /* a request in an odd state - keep what we have */ }

                try
                {
                    // an unhandled exception is logged after the session middleware has detached the session ->
                    // the reference kept by UseErrorLogContext (Program.cs, right after UseSession) is used then
                    var session = ctx.Features.Get<ISessionFeature>()?.Session
                                  ?? (ctx.Items.TryGetValue(ItemSession, out var so) ? so as ISession : null);
                    if (session != null && session.IsAvailable)
                    {
                        entry.StaffId = Cut(session.GetString("STAFFID"), 50);
                        entry.UserId = Cut(session.GetString("USERID"), 50);
                        entry.UserName = Cut(session.GetString("USERNAME"), 100);
                    }
                }
                catch { /* session not available for this request */ }
                if (string.IsNullOrEmpty(entry.UserName)) entry.UserName = Cut(ctx.User?.Identity?.Name, 100);
            }
            entry.Module = Cut(ModuleOf(entry.Controller, logger), 50);

            if (writeDirect != null) { writeDirect(entry); return entry.ErrorId; }   // process crash: no time for the queue
            if (!queue.Enqueue(entry)) return null;      // flood guard: identical error repeating too often

            if (ctx != null)
            {
                try
                {
                    if (ex != null)
                    {
                        if (logged == null) ctx.Items[ItemLogged] = logged = new List<(Exception, string)>();
                        logged.Add((ex, entry.ErrorId));
                    }
                    if (!handled || !ctx.Items.ContainsKey(ItemErrorId)) ctx.Items[ItemErrorId] = entry.ErrorId;
                }
                catch { }
            }
            return entry.ErrorId;
        }

        // Database (Oracle / any ADO.NET), API (HTTP calls), Email (SMTP), else Application
        internal static (string Type, string? Code) Classify(Exception ex, string logger)
        {
            for (Exception? e = ex; e != null; e = e.InnerException)
            {
                if (e is AggregateException ag && ag.InnerExceptions.Count > 0 && ag.InnerException != null && !ReferenceEquals(ag.InnerException, e))
                {
                    var inner = Classify(ag.InnerException, logger);
                    if (inner.Type != "Application") return inner;
                }
                if (e is Oracle.ManagedDataAccess.Client.OracleException ora) return ("Database", "ORA-" + ora.Number.ToString("00000"));
                if (e is DbException db) return ("Database", db.ErrorCode != 0 ? db.ErrorCode.ToString() : null);
                if (e is HttpRequestException hre) return ("API", hre.StatusCode.HasValue ? "HTTP " + (int)hre.StatusCode.Value : null);
                if (e is TaskCanceledException && e.InnerException is TimeoutException) return ("API", "TIMEOUT");
                if (e is WebException we) return ("API", we.Response is HttpWebResponse r ? "HTTP " + (int)r.StatusCode : we.Status.ToString());
                if (e.GetType().FullName is "System.Net.Mail.SmtpException" or "System.Net.Mail.SmtpFailedRecipientException"
                    or "MailKit.Net.Smtp.SmtpCommandException" or "MailKit.Net.Smtp.SmtpProtocolException") return ("Email", null);
            }
            if (logger.Contains("HttpClient", StringComparison.Ordinal) || logger.EndsWith("ApiService", StringComparison.Ordinal)) return ("API", null);
            return ("Application", null);
        }

        // module name for the report: from the controller, else from the class that logged (background work)
        private static readonly (string Key, string Module)[] Modules =
        {
            ("Dispatch", "Dispatch"), ("Meeting", "Meeting"), ("RoomDisplay", "Meeting"), ("RegisterKhata", "Register Khata"),
            ("UserManagement", "User Management"), ("UserActivity", "User Activity"), ("LoginLog", "User Activity"),
            ("ErrorLog", "Error Log"), ("MultiCompany", "Admin"), ("AdminSetup", "Admin"), ("Admin", "Admin"),
            ("Accounts", "Login / Accounts"), ("Login", "Login / Accounts"), ("Service", "Service"), ("Email", "Email"),
            ("Home", "Home / Dashboard"), ("Module", "Home / Dashboard")
        };

        internal static string ModuleOf(string? controller, string? logger)
        {
            if (!string.IsNullOrEmpty(controller))
            {
                foreach (var (key, module) in Modules)
                    if (controller.StartsWith(key, StringComparison.OrdinalIgnoreCase)) return module;
                return controller;
            }
            string cls = (logger ?? "").Split('.').LastOrDefault() ?? "";
            foreach (var (key, module) in Modules)
                if (cls.StartsWith(key, StringComparison.OrdinalIgnoreCase)) return module;
            if ((logger ?? "").StartsWith("Microsoft.", StringComparison.Ordinal) || (logger ?? "").StartsWith("System.", StringComparison.Ordinal)) return "Framework";
            return string.IsNullOrEmpty(cls) ? "System" : cls;
        }

        private static string? Cut(string? s, int max) =>
            string.IsNullOrWhiteSpace(s) ? null : (s.Length <= max ? s.Trim() : s.Trim()[..max]);
    }
}
