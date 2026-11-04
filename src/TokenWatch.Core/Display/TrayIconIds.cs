using System.Security.Cryptography;
using System.Text;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Display;

// Windows binds the id of a tray icon to the path of the exe and refuses it from any other path.
// TokenWatch is portable, so the ids follow the path: the same folder keeps its place, a moved one gets new icons.
public static class TrayIconIds
{
    public static Guid App(string exePath) => From(exePath, "app");

    public static Guid For(string exePath, ToolId tool) => From(exePath, tool.ToString());

    private static Guid From(string exePath, string slot)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes($"{exePath.ToUpperInvariant()}|{slot}"));
        return new Guid(bytes);
    }
}
