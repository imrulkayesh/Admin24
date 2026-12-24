// Services/ErrorLogging/ErrorLogSanitizer.cs
// Removes secrets and personal data from everything the error log stores (message, stack trace, URL).
// The error log never reads the request body, form fields, headers or cookies at all - this class covers
// what can still leak through exception messages / logged values / query strings:
//   - password / token / secret / key / otp / pin ... values  (key=value, key: value, "key":"value", <key>value</key>)
//   - "Authorization: Bearer|Basic ...", JWTs, connection-string passwords
//   - e-mail addresses, Bangladeshi mobile numbers, card-like numbers
using System.Text;
using System.Text.RegularExpressions;

namespace AlphaCare.Services.ErrorLogging
{
    public static class ErrorLogSanitizer
    {
        public const string Mask = "***";

        // names whose VALUE is never stored. Long words may end a longer name ("newPassword", "access_token",
        // "jwtSigningKey"); short words (pin, otp, key ...) only as the whole name - so "Mapping.cs:line 9" or
        // "AuthService.cs:line 42" in a stack trace stay readable.
        private const string SecretName =
            @"(?:[A-Za-z0-9_\-]*(?:password|passwd|passcode|passphrase|pwd|secret|token|apikey|api_key|api-key|accesskey|access_key|" +
            @"privatekey|private_key|signingkey|signing_key|s_keyl|basicauth|authorization|cookie|sessionid|session_id|credentials?|signature)" +
            @"|otp|pin|cvv|sig|auth|key)";

        private static readonly Regex KeyValue = new(
            @"(?<![\w.\-])(?<k>" + SecretName + @")(?<sep>\s*[=:]\s*|""\s*:\s*""?|'\s*:\s*'?)(?<v>""[^""]*""|'[^']*'|[^\s;&,""'<>}\]]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

        private static readonly Regex XmlValue = new(
            @"<(?<k>" + SecretName + @")>[^<]*</\k<k>>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

        private static readonly Regex AuthHeader = new(@"\b(Bearer|Basic|Digest|Negotiate)\s+[A-Za-z0-9\-._~+/=]{6,}",
            RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

        private static readonly Regex Jwt = new(@"\beyJ[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]*",
            RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

        private static readonly Regex Email = new(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}",
            RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

        // +8801XXXXXXXXX / 8801... / 01XXXXXXXXX (11 digits) - not part of a longer number
        private static readonly Regex Mobile = new(@"(?<![\d])(?:\+?88)?01[3-9]\d{8}(?![\d])",
            RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

        // 13-19 digits (optionally grouped by space / dash) = possible card number
        private static readonly Regex Card = new(@"(?<![\d])(?:\d[ \-]?){12,18}\d(?![\d])",
            RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

        private static readonly Regex SecretQueryName = new(@"^" + SecretName + @"$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

        public static string? Text(string? text, int maxLength = 0)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string s = text;
            try
            {
                s = AuthHeader.Replace(s, m => m.Groups[1].Value + " " + Mask);      // before KeyValue: "Authorization: Bearer x"
                s = Jwt.Replace(s, Mask);
                s = XmlValue.Replace(s, m => $"<{m.Groups["k"].Value}>{Mask}</{m.Groups["k"].Value}>");
                s = KeyValue.Replace(s, m => m.Groups["k"].Value + m.Groups["sep"].Value + Mask);
                s = Email.Replace(s, "[email]");
                s = Mobile.Replace(s, "[mobile]");
                s = Card.Replace(s, "[number]");
            }
            catch (RegexMatchTimeoutException)
            {
                s = "[message removed - it could not be checked for sensitive data]";
            }
            if (maxLength > 0 && s.Length > maxLength) s = s[..(maxLength - 3)] + "...";
            return s;
        }

        // path + query: the values of secret parameters and personal values are masked, everything else kept
        public static string? Url(string? pathBase, string? path, string? query, int maxLength = 1000)
        {
            var sb = new StringBuilder();
            sb.Append(pathBase).Append(path);
            if (!string.IsNullOrEmpty(query) && query != "?")
            {
                sb.Append('?');
                bool first = true;
                foreach (string part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!first) sb.Append('&');
                    first = false;
                    int eq = part.IndexOf('=');
                    string name = eq < 0 ? part : part[..eq];
                    string value = eq < 0 ? "" : part[(eq + 1)..];
                    string decodedName = SafeDecode(name);
                    sb.Append(name);
                    if (eq < 0) continue;
                    sb.Append('=');
                    if (SecretQueryName.IsMatch(decodedName)) sb.Append(Mask);
                    else
                    {
                        string decoded = SafeDecode(value);
                        string clean = Text(decoded) ?? "";
                        sb.Append(clean == decoded ? value : Uri.EscapeDataString(clean));
                    }
                }
            }
            string url = sb.ToString();
            return url.Length > maxLength ? url[..(maxLength - 3)] + "..." : url;
        }

        private static string SafeDecode(string s)
        {
            try { return Uri.UnescapeDataString(s.Replace('+', ' ')); }
            catch { return s; }
        }
    }
}
