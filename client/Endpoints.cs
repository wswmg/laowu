using System;
using System.Net;

namespace LaoWu
{
    // No network defaults. Only the optional local build file implements Configure.
    internal static partial class Endpoints
    {
        internal static readonly string Primary, Backup, Origin, Mirror;

        static partial void Configure(ref string primary, ref string backup, ref string origin, ref string mirror);

        static Endpoints()
        {
            string primary = "", backup = "", origin = "", mirror = "";
            Configure(ref primary, ref backup, ref origin, ref mirror);
            Primary = Address(primary) ?? "";
            Backup = Primary == "" ? "" : Address(backup) ?? "";
            Origin = UpdateRoot(origin);
            Mirror = Origin == "" ? "" : UpdateRoot(mirror);
        }

        internal static string UpdateRoot(string value)
        {
            Uri uri;
            if (!Uri.TryCreate(value, UriKind.Absolute, out uri) || !uri.IsWellFormedOriginalString() ||
                uri.Scheme != "https" || uri.Port <= 0 || uri.AbsolutePath != "/" ||
                uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "") return "";
            return uri.GetLeftPart(UriPartial.Authority) + "/";
        }

        internal static string Address(string raw)
        {
            string value = (raw ?? "").Trim();
            if (value.Length == 0) return "";
            Uri uri;
            if (value.IndexOfAny(new[] { '@', '?', '#', '\\', '%' }) >= 0 ||
                !Uri.TryCreate(value, UriKind.Absolute, out uri) || !uri.IsWellFormedOriginalString() ||
                (uri.Scheme != "wss" && uri.Scheme != "https" && uri.Scheme != "ws") ||
                (uri.HostNameType != UriHostNameType.Dns && uri.HostNameType != UriHostNameType.IPv4 &&
                 uri.HostNameType != UriHostNameType.IPv6) || uri.Port == 0 ||
                (uri.AbsolutePath != "/" && uri.AbsolutePath != "/ws" && uri.AbsolutePath != "/ws/")) return null;
            if (uri.Scheme == "ws")
            {
                IPAddress ip;
                string host = uri.Host.Trim('[', ']');
                if (!host.Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
                    !(IPAddress.TryParse(host, out ip) && IPAddress.IsLoopback(ip))) return null;
            }
            return (uri.Scheme == "ws" ? "ws://" : "wss://") + uri.Authority + "/ws";
        }

    }
}
