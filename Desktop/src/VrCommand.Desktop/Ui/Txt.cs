using System.Numerics;
using ImGuiNET;

namespace VrCommand.Desktop.Ui
{
    /// <summary>
    /// ImGui's Text/TextColored/TextDisabled/TextWrapped/SetTooltip are printf-style and ImGui.NET passes the
    /// string as the format, so a '%' in shown text (battery "%87", unit "%", log lines, device names from the
    /// network) would be parsed as a format specifier. Always show text through these helpers.
    /// </summary>
    public static class Txt
    {
        public static string Esc(string s) => string.IsNullOrEmpty(s) ? "" : s.Replace("%", "%%");
        public static void Plain(string s) => ImGui.TextUnformatted(s ?? "");
        public static void Colored(Vector4 c, string s) => ImGui.TextColored(c, Esc(s));
        public static void Disabled(string s) => ImGui.TextDisabled(Esc(s));
        public static void Wrapped(string s) => ImGui.TextWrapped(Esc(s));
        public static void Tooltip(string s) => ImGui.SetTooltip(Esc(s));
    }
}
