# Admin24/7 - Centralized Error Logging

## Deploy (in this order)
1. **Database** - run `HPSCORE22/App_Data/Sql/APP_ERROR_LOG.sql` SECTION 1 (table + sequence + indexes) in the
   schema of ConnectionStrings:hps. Then SECTION 2 (menu rows) with your MODULEID / PARENTID - grant to admin roles only.
   (Until the table exists nothing breaks: errors are kept in `App_Data/ErrorLogs/*.jsonl` and imported later.)
2. **Code** - copy the `HPSCORE22` folder over the project (new files + `Program.cs`).
   If your Program.cs is newer than the one in this package, apply only these 5 changes by hand:
   ```csharp
   using AlphaCare.Services.ErrorLogging;                       // top
   builder.AddErrorLogging();                                    // right after WebApplication.CreateBuilder(args)
   app.UseErrorLogging();                                        // right after builder.Build()
   app.UseExceptionHandler("/Error");                            // was "/Home/Error" (that action does not exist)
   app.UseErrorLogContext();                                     // right after app.UseSession()
   ```
   + the cookie-debug middleware is now Development-only and prints cookie NAMES only (it printed the login
   cookie / session values to the console on the live server).
3. **Server folder** - the app pool user needs write permission on `App_Data\ErrorLogs` (fallback files),
   and a publish must not delete that folder (same as App_Data\DataProtection-Keys).
4. **Check** - log in as super admin -> Error Log -> "Log a test error" -> Search: the entry appears with
   password / token / e-mail / mobile masked.

## Settings (optional - appsettings.json / appsettings.Production.json)
```json
"ErrorLog": {
  "Enabled": true,
  "MinLevel": "Error",            // Warning | Error | Critical
  "AppName": "Admin24",
  "FallbackFolder": "",           // default <app>\App_Data\ErrorLogs ; e.g. "D:\\AppLogs\\Admin247"
  "RetentionDays": 0,             // 0 = keep everything; >= 30 = delete older rows once a day
  "MaxPerSignaturePer5Min": 30    // flood guard for the same error repeating in a loop
}
```

## What is captured
| Source | How |
|---|---|
| Every `_logger.LogError/LogCritical(...)` in all modules (≈75 existing catch blocks) | ILoggerProvider - no module code changed |
| Unhandled exceptions in requests (user sees the error page / JSON with the Error ID) | framework log + `UseExceptionHandler("/Error")` |
| Database errors (Oracle `ORA-xxxxx`) | classified Database + error code |
| API failures (HttpClient / WebRequest, HTTP status, timeouts) | classified API |
| Background services, fire-and-forget tasks, process crashes | logger provider + TaskScheduler / AppDomain hooks |

Each row: Error ID, time, level, type, handled/unhandled, module, controller/action, method + URL, staff id /
user id / user name, client IP, exception type, error code, message, stack trace, trace id, server, environment.

## Never stored
Request body, form fields, headers, cookies. Masked in messages / stack traces / URLs: password, token, secret,
api key, S_KEYL, OTP, PIN, connection-string passwords, Bearer/Basic values, JWTs, e-mail addresses, mobile
numbers, card numbers. The user-facing error page shows only the Error ID.

## Pages (admin only: menu permission 'ErrorLog/Index' / 'ErrorLog/Report', super admin always)
- `/ErrorLog/Index` - filters (date, level, type, module, status, handled, user, Error ID / text), Excel (CSV),
  bulk Resolved / Ignore / Re-open with remarks, super admin "Log a test error".
- `/ErrorLog/Details/{ErrorId}` - full entry + stack trace, status change, "same exception" search.
- `/ErrorLog/Report` - date-wise totals, chart, per-day table (CSV), errors per module, most frequent errors.
