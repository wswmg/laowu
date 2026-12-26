// Reserved, non-resolving names. Both suites supply an in-memory transport.
namespace LaoWu
{
    internal static partial class Endpoints
    {
        static partial void Configure(ref string primary, ref string backup, ref string origin, ref string mirror)
        {
            origin = "https://updates.example.invalid";
            mirror = "https://mirror.example.invalid/";
        }
    }
}
