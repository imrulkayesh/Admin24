// Controllers/ErrorController.cs
// Global exception handling - target of app.UseExceptionHandler("/Error") (Program.cs, non-Development).
// (Program.cs pointed at "/Home/Error", an action that does not exist, so a crash ended in an empty 500 page.)
// The crash itself is already logged by the time this runs (the framework logs it -> ErrorLoggerProvider ->
// APP_ERROR_LOG); this only shows the user a friendly page with the Error ID - no exception text, no stack trace.
//   page requests          -> Views/Error/Index.cshtml (stand-alone page, no layout/menu: those may be what failed)
//   AJAX / fetch / JSON    -> { success = false, message, errorId } with status 500, so SD.post & co. show a message
using AlphaCare.Services.ErrorLogging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace QCMS.Controllers
{
    [AllowAnonymous]
    [ApiExplorerSettings(IgnoreApi = true)]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public class ErrorController : Controller
    {
        [Route("Error")]
        [IgnoreAntiforgeryToken]
        public IActionResult Index()
        {
            string? errorId = ErrorLogCapture.GetErrorId(HttpContext);
            if (Response.StatusCode < 400) Response.StatusCode = 500;

            string text = "Something went wrong while processing your request. Please try again"
                          + (errorId != null ? $" - if it happens again, report Error ID {errorId} to the IT team." : ".");

            if (WantsJson())
                return new JsonResult(new { success = false, message = text, errorId }) { StatusCode = Response.StatusCode };

            ViewData["ErrorId"] = errorId;
            ViewData["Path"] = HttpContext.Features.Get<IExceptionHandlerPathFeature>()?.Path;
            return View("~/Views/Error/Index.cshtml");
        }

        private bool WantsJson()
        {
            var h = Request.Headers;
            if (string.Equals(h["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase)) return true;
            string accept = h.Accept.ToString();
            if (accept.Contains("application/json", StringComparison.OrdinalIgnoreCase) && !accept.Contains("text/html", StringComparison.OrdinalIgnoreCase)) return true;
            string? path = HttpContext.Features.Get<IExceptionHandlerPathFeature>()?.Path;
            return path != null && path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);
        }
    }
}
