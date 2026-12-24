// Services/ErrorLogging/ErrorLoggingExtensions.cs
// Wiring of the centralized error log - two lines in Program.cs:
//     builder.AddErrorLogging();      // queue + writer + logger provider + repository of the admin pages
//     app.UseErrorLogging();          // last-chance hooks (crashes outside requests, unobserved tasks)
//     app.UseErrorLogContext();       // right after app.UseSession() - user of unhandled exceptions
// plus app.UseExceptionHandler("/Error") (ErrorController shows the Error ID to the user).
using AlphaCare.Interface;
using Admin360.Repositories;

namespace AlphaCare.Services.ErrorLogging
{
    public static class ErrorLoggingExtensions
    {
        private static ErrorLogQueue? _queue;
        private static ErrorLogOptions? _options;
        private static string _environment = "";
        private static string _fallbackFolder = "";

        public static WebApplicationBuilder AddErrorLogging(this WebApplicationBuilder builder)
        {
            var options = new ErrorLogOptions();
            builder.Configuration.GetSection("ErrorLog").Bind(options);
            var queue = new ErrorLogQueue(options);
            _queue = queue;
            _options = options;
            _environment = builder.Environment.EnvironmentName;
            _fallbackFolder = ErrorLogWriter.FallbackFolder(options, builder.Environment);

            builder.Services.AddHttpContextAccessor();
            builder.Services.AddSingleton(options);
            builder.Services.AddSingleton(queue);
            builder.Services.AddHostedService<ErrorLogWriter>();
            builder.Services.AddScoped<IErrorLogRepository, ErrorLogRepository>();     // admin pages (/ErrorLog)

            // next to the console/debug providers - every ILogger in the app now also feeds the error log
            builder.Services.AddSingleton<ILoggerProvider>(sp =>
                new ErrorLoggerProvider(queue, sp.GetRequiredService<IHttpContextAccessor>(), options, builder.Environment.EnvironmentName));
            return builder;
        }

        public static WebApplication UseErrorLogging(this WebApplication app)
        {
            // crashes that never reach a logger: an exception on a thread outside a request, a faulted Task nobody awaited
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                Background(e.ExceptionObject as Exception, "Unhandled exception (process level)", "AppDomain.UnhandledException", "Critical",
                           e.IsTerminating ? entry => ErrorLogWriter.WriteEmergency(entry, _fallbackFolder) : null);
            TaskScheduler.UnobservedTaskException += (_, e) =>
                Background(e.Exception, "Unobserved task exception (a background Task failed and nobody awaited it)", "TaskScheduler.UnobservedTaskException", "Error");
            return app;
        }

        // right after app.UseSession(): keeps the session reachable for the error log of an UNHANDLED exception
        // (the framework logs it after the session middleware has finished). Reads nothing, costs nothing.
        public static IApplicationBuilder UseErrorLogContext(this IApplicationBuilder app) =>
            app.Use(async (context, next) =>
            {
                try
                {
                    var session = context.Features.Get<Microsoft.AspNetCore.Http.Features.ISessionFeature>()?.Session;
                    if (session != null) context.Items[ErrorLogCapture.ItemSession] = session;
                }
                catch { }
                await next();
            });

        // for code that runs outside a request and wants an Error ID (e.g. a fire-and-forget task): returns the id or null
        public static string? LogBackground(Exception ex, string message, string source) =>
            Background(ex, message, source, "Error");

        private static string? Background(Exception? ex, string message, string source, string level, Action<ErrorLogEntry>? direct = null)
        {
            if (_queue == null || _options == null || !_options.Enabled) return null;
            try
            {
                return ErrorLogCapture.Capture(_queue, _options, _environment, null, ex, message, level, source, false, direct);
            }
            catch { return null; }
        }
    }
}
