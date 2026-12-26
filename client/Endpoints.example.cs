// Optional. Copy to Endpoints.local.cs to customize your own builds.
// The four values are compiled into the executable. Never put secrets here.
namespace LaoWu
{
    internal static partial class Endpoints
    {
        static partial void Configure(ref string primary, ref string backup, ref string origin, ref string mirror)
        {
            primary = ""; // Lobby URL. An empty value starts offline.
            backup = "";  // Optional second entrance to the same lobby.
            origin = "";  // HTTPS update origin. Requires releases/public-key.xml.
            mirror = "";  // Optional HTTPS mirror serving the same signed files.
        }
    }
}
