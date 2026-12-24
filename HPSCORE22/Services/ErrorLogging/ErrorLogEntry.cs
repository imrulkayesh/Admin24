// Services/ErrorLogging/ErrorLogEntry.cs
// One error-log row (table APP_ERROR_LOG, script App_Data/Sql/APP_ERROR_LOG.sql) + the settings.
// Every text in an entry is already sanitized (ErrorLogSanitizer) when it is created - nothing raw is queued.
using System.Security.Cryptography;

namespace AlphaCare.Services.ErrorLogging
{
    public class ErrorLogEntry
    {
        public string ErrorId { get; set; } = "";
        public DateTime LogTime { get; set; } = DateTime.Now;
        public string LogLevel { get; set; } = "Error";          // Error / Critical / Warning
        public string ErrorType { get; set; } = "Application";   // Application / Database / API
        public string Source { get; set; } = "Request";          // Request / Background
        public bool IsHandled { get; set; } = true;               // false = unhandled exception
        public string? Module { get; set; }
        public string? Controller { get; set; }
        public string? Action { get; set; }
        public string? HttpMethod { get; set; }
        public string? RequestUrl { get; set; }
        public string? StaffId { get; set; }
        public string? UserId { get; set; }
        public string? UserName { get; set; }
        public string? ClientIp { get; set; }
        public string? Logger { get; set; }
        public string? ExceptionType { get; set; }
        public string? ErrorCode { get; set; }
        public string Message { get; set; } = "";
        public string? StackTrace { get; set; }
        public string? TraceId { get; set; }
        public string? MachineName { get; set; }
        public string? AppName { get; set; }
        public string? Environment { get; set; }

        // E + yyMMdd + - + 6 random characters (no 0/O/1/I): short enough to read out on the phone
        private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        public static string NewErrorId(DateTime at)
        {
            Span<byte> b = stackalloc byte[6];
            RandomNumberGenerator.Fill(b);
            var c = new char[6];
            for (int i = 0; i < 6; i++) c[i] = Alphabet[b[i] % Alphabet.Length];
            return "E" + at.ToString("yyMMdd") + "-" + new string(c);
        }
    }

    // appsettings "ErrorLog" section (all optional)
    public class ErrorLogOptions
    {
        public bool Enabled { get; set; } = true;
        public string MinLevel { get; set; } = "Error";           // Warning / Error / Critical
        public string AppName { get; set; } = "Admin24";
        public string? FallbackFolder { get; set; }               // default: <content root>/App_Data/ErrorLogs
        public int RetentionDays { get; set; } = 0;               // 0 = keep everything (delete by hand, see the SQL script)
        public int MaxPerSignaturePer5Min { get; set; } = 30;     // the same error repeating in a loop is stored at most this often
        public int QueueCapacity { get; set; } = 5000;
    }
}
