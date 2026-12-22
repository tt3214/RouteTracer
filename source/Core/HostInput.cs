using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace RouteTracer.Core
{
    /// <summary>The result of cleaning up what the user typed.</summary>
    public sealed class HostInputResult
    {
        public bool IsValid => Error == null;
        /// <summary>A host name (ASCII, lower case) or an IP address in text form.</summary>
        public string Host { get; set; }
        public IPAddress Address { get; set; }
        public string Error { get; set; }
    }

    /// <summary>
    /// Turns "https://www.example.com/page?x=1", "WWW.Example.com.", "192.0.2.1:8080" or
    /// "[2001:db8::1]:443" into a plain host name or IP address, and rejects anything else.
    /// </summary>
    public static class HostInput
    {
        public const string DefaultHost = "www.microsoft.com";

        public static HostInputResult Normalise(string raw)
        {
            var s = (raw ?? "").Trim();
            if (s.Length == 0) return Fail("Type a website or an IP address first.");

            var scheme = s.IndexOf("://", StringComparison.Ordinal);
            if (scheme > 0) s = s.Substring(scheme + 3);
            if (s.StartsWith("//", StringComparison.Ordinal)) s = s.Substring(2);

            var cut = s.IndexOfAny(new[] { '/', '?', '#', '\\' });
            if (cut >= 0) s = s.Substring(0, cut);
            var at = s.LastIndexOf('@');
            if (at >= 0) s = s.Substring(at + 1);
            s = s.Trim();

            if (s.StartsWith("[", StringComparison.Ordinal))
            {
                var close = s.IndexOf(']');
                if (close < 0) return Fail("That address is not valid.");
                s = s.Substring(1, close - 1);
            }
            else if (s.Count(c => c == ':') == 1)
            {
                var colon = s.IndexOf(':');
                var port = s.Substring(colon + 1);
                if (port.Length > 0 && !port.All(char.IsDigit)) return Fail("That is not a website name or IP address.");
                s = s.Substring(0, colon);
            }

            s = s.TrimEnd('.');
            if (s.Length == 0) return Fail("Type a website or an IP address first.");
            if (s.Any(char.IsWhiteSpace)) return Fail("A website name cannot contain spaces.");

            if (s.Contains(":"))
            {
                // IPv6 (a scope id such as %12 is dropped).
                var pct = s.IndexOf('%');
                var text = pct >= 0 ? s.Substring(0, pct) : s;
                if (IPAddress.TryParse(text, out var v6) && v6.AddressFamily == AddressFamily.InterNetworkV6)
                    return new HostInputResult { Host = v6.ToString(), Address = v6 };
                return Fail("That is not a valid IP address.");
            }

            if (s.All(c => char.IsDigit(c) || c == '.'))
            {
                var parts = s.Split('.');
                if (parts.Length == 4 && parts.All(p => p.Length > 0 && p.Length <= 3) && IPAddress.TryParse(s, out var v4))
                    return new HostInputResult { Host = v4.ToString(), Address = v4 };
                return Fail("That is not a valid IP address. It needs four numbers from 0 to 255.");
            }

            string ascii;
            try { ascii = new IdnMapping().GetAscii(s).ToLowerInvariant(); }
            catch (ArgumentException) { return Fail("That is not a valid website name."); }
            if (ascii.Length > 253) return Fail("That website name is too long.");
            foreach (var label in ascii.Split('.'))
            {
                if (label.Length == 0 || label.Length > 63) return Fail("That is not a valid website name.");
                if (label[0] == '-' || label[label.Length - 1] == '-') return Fail("That is not a valid website name.");
                if (!label.All(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_'))
                    return Fail("A website name can only use letters, numbers, dots and hyphens.");
            }
            return new HostInputResult { Host = ascii };
        }

        private static HostInputResult Fail(string message) => new HostInputResult { Error = message };
    }
}
