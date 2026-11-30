using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using VrCommand.Desktop.Services;
using VrCommand.Iot;

namespace VrCommand.Desktop.Ui
{
    /// <summary>Desktop version of Assets/Scripts/Iot/IotMenu.cs: approvals, device list and live controls.</summary>
    public sealed class IotPanel
    {
        public bool Open;
        string selectedId;
        string pendingFocusId;   // a not-yet-approved device opened from a QR: its approval card is shown first
        bool focusNext;
        readonly Dictionary<string, float> sliderEdits = new Dictionary<string, float>();
        readonly IotService service;

        public IotPanel(IotService service)
        {
            this.service = service;
            service.CommandResult += OnCommandResult;
        }

        IotHub Hub => service.Hub;

        public string MenuLabel
        {
            get
            {
                var hub = Hub;
                if (hub == null) return "IoT";
                int n = hub.GetDevices().Count, p = hub.GetDevices(IotApproval.Pending).Count;
                return p > 0 ? $"IoT · {p} yeni" : n > 0 ? $"IoT ({n})" : "IoT";
            }
        }

        /// <summary>Opens the panel on a device (QR action "iot", or an IoT device that announced the QR).</summary>
        public bool OpenDevice(string id)
        {
            var d = Hub?.GetDevice(id);
            if (d == null) { Toasts.Show("IoT cihazı yok: " + id, Colors.Red); return false; }
            Open = true; focusNext = true;
            // Unity IotMenu.OpenDevice: a pending device opens its approval screen, an accepted one its controls.
            if (d.Approval == IotApproval.Pending) pendingFocusId = id;
            else { selectedId = id; pendingFocusId = null; }
            return true;
        }

        public void Draw()
        {
            if (!Open) return;
            var vp = ImGui.GetMainViewport();
            ImGui.SetNextWindowPos(vp.WorkPos + vp.WorkSize - new Vector2(10, 60), ImGuiCond.FirstUseEver, new Vector2(1, 1));
            ImGui.SetNextWindowSize(new Vector2(560, 360) * (ImGui.GetFontSize() / 16f), ImGuiCond.FirstUseEver);
            if (focusNext) { ImGui.SetNextWindowFocus(); focusNext = false; }
            if (ImGui.Begin("IoT", ref Open))
            {
                var hub = Hub;
                if (hub == null) { Txt.Colored(Colors.Orange, service.StartError ?? "IoT hub kapalı"); ImGui.End(); return; }
                Txt.Disabled("Hub: " + service.Status);

                var pending = hub.GetDevices(IotApproval.Pending);
                if (pendingFocusId != null && pending.All(x => x.Id != pendingFocusId)) pendingFocusId = null;   // decided
                if (pending.Count > 0)
                {
                    ImGui.SeparatorText("Onay bekleyen cihazlar");
                    var focused = pending.FirstOrDefault(x => x.Id == pendingFocusId);
                    if (focused != null) DrawApproval(hub, focused, true);
                    foreach (var d in pending) if (d != focused) DrawApproval(hub, d, false);
                }

                ImGui.SeparatorText("Cihazlar");
                var devices = hub.GetDevices();
                if (devices.Count == 0) Txt.Disabled("Kendini tanıtan cihaz yok");
                else
                {
                    if (selectedId == null || devices.All(x => x.Id != selectedId)) selectedId = devices[0].Id;
                    float listW = ImGui.GetFontSize() * 11;
                    if (ImGui.BeginChild("list", new Vector2(listW, 0), ImGuiChildFlags.Borders))
                    {
                        foreach (var d in devices)
                        {
                            if (!d.Online) ImGui.PushStyleColor(ImGuiCol.Text, Colors.Orange);
                            if (ImGui.Selectable(d.DisplayName + (d.Online ? "" : "  · çevrimdışı") + "##" + d.Id, d.Id == selectedId)) selectedId = d.Id;
                            if (!d.Online) ImGui.PopStyleColor();
                        }
                    }
                    ImGui.EndChild();
                    ImGui.SameLine();
                    if (ImGui.BeginChild("detail", Vector2.Zero, ImGuiChildFlags.Borders))
                    {
                        var sel = devices.FirstOrDefault(x => x.Id == selectedId);
                        if (sel != null) DrawDevice(hub, sel);
                    }
                    ImGui.EndChild();
                }
            }
            ImGui.End();
        }

        void DrawApproval(IotHub hub, IotDevice d, bool focused)
        {
            ImGui.PushID("approve" + d.Id);
            if (focused) Txt.Colored(Colors.Cyan, "▸ QR ile açıldı: önce onaylayın");
            Txt.Colored(Colors.Yellow, $"Yeni cihaz: {d.DisplayName}");
            Txt.Disabled($"{d.Type}  ·  {d.Id}  ·  {d.Endpoint?.Address}");
            Txt.Wrapped("Komutlar: " + string.Join(", ", d.Commands.Select(c => c.Label)));
            if (ImGui.Button("Kabul et")) { hub.Accept(d.Id); Toasts.Show(d.DisplayName + " kabul edildi", Colors.Green); selectedId = d.Id; pendingFocusId = null; }
            ImGui.SameLine();
            if (ImGui.Button("Reddet")) { hub.Reject(d.Id); Toasts.Show(d.DisplayName + " reddedildi", Colors.Orange); }
            ImGui.PopID();
        }

        void DrawDevice(IotHub hub, IotDevice d)
        {
            Txt.Plain(d.DisplayName);
            ImGui.SameLine();
            if (d.Online) Txt.Colored(Colors.Green, "çevrimiçi");
            else Txt.Colored(Colors.Orange, $"çevrimdışı ({d.SilentSec:F0} s)");
            Txt.Disabled($"{d.Type}  ·  {d.Id}  ·  {d.Endpoint}" + (string.IsNullOrEmpty(d.Firmware) ? "" : "  ·  fw " + d.Firmware));
            ImGui.Separator();
            if (d.Commands.Count == 0) Txt.Disabled("Cihaz komut bildirmedi");

            ImGui.BeginDisabled(!d.Online);
            foreach (var spec in d.Commands)
            {
                ImGui.PushID(spec.Id);
                object cur = d.State.TryGetValue(spec.Id, out var v) ? v : null;
                switch (spec.Type)
                {
                    case IotCommandType.Button:
                        if (ImGui.Button(spec.Label)) Send(hub, d, spec, null);
                        break;
                    case IotCommandType.Toggle:
                    {
                        bool on = cur is bool b && b;
                        if (ImGui.Checkbox(spec.Label, ref on)) Send(hub, d, spec, on);
                        ImGui.SameLine(); Txt.Disabled(spec.Format(cur));
                        break;
                    }
                    case IotCommandType.Slider:
                    {
                        string key = d.Id + "/" + spec.Id;
                        float val = sliderEdits.TryGetValue(key, out var e) ? e : cur is double x ? (float)x : (float)spec.Min;
                        if (ImGui.Button("−")) Send(hub, d, spec, (double)val - spec.Step);
                        ImGui.SameLine();
                        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 12);
                        if (ImGui.SliderFloat("##s", ref val, (float)spec.Min, (float)spec.Max, Txt.Esc(spec.Format((double)val)))) sliderEdits[key] = val;
                        if (ImGui.IsItemDeactivatedAfterEdit()) { Send(hub, d, spec, (double)val); sliderEdits.Remove(key); }
                        ImGui.SameLine();
                        if (ImGui.Button("+")) Send(hub, d, spec, (double)val + spec.Step);
                        ImGui.SameLine(); Txt.Plain(spec.Label);
                        break;
                    }
                    case IotCommandType.Enum:
                    {
                        var opts = spec.Options.ToArray();
                        int k = System.Array.IndexOf(opts, cur as string);
                        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 12);
                        if (ImGui.Combo(spec.Label, ref k, opts, opts.Length) && k >= 0) Send(hub, d, spec, opts[k]);
                        break;
                    }
                }
                ImGui.PopID();
            }
            ImGui.EndDisabled();

            var extra = d.State.Where(kv => d.FindCommand(kv.Key) == null).ToList();
            if (extra.Count > 0 && ImGui.BeginTable("state", 2, ImGuiTableFlags.BordersInnerH))
            {
                foreach (var kv in extra)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); Txt.Disabled(kv.Key);
                    ImGui.TableNextColumn(); Txt.Plain(System.Convert.ToString(kv.Value, CultureInfo.InvariantCulture));
                }
                ImGui.EndTable();
            }
            ImGui.Spacing();
            if (ImGui.SmallButton("Unut")) { hub.Forget(d.Id); Toasts.Show(d.DisplayName + " unutuldu", Colors.Orange); selectedId = null; }
            if (ImGui.IsItemHovered()) Txt.Tooltip("Onay kararını sil; cihaz yeniden tanıtınca tekrar sorulur");
        }

        static void Send(IotHub hub, IotDevice d, IotCommandSpec spec, object value)
        {
            long r = hub.SendCommand(d.Id, spec.Id, value, out string err);
            if (r == 0) { Toasts.Show(err, Colors.Red); return; }
            string shown = spec.Type == IotCommandType.Button ? "" : " → " + spec.Format(spec.Normalize(value, out var nv, out _) ? nv : value);
            Toasts.Show(spec.Label + shown + " gönderildi…", Colors.Cyan);
        }

        void OnCommandResult(IotEvent e)
        {
            var d = Hub?.GetDevice(e.DeviceId);
            string name = d != null ? d.DisplayName : e.DeviceId;
            var spec = d?.FindCommand(e.CommandId);
            string label = spec != null ? spec.Label : e.CommandId;
            if (e.Ok)
            {
                string v = spec != null && spec.Type != IotCommandType.Button && d.State.TryGetValue(spec.Id, out var x) ? ": " + spec.Format(x) : " çalıştı";
                Toasts.Show("✓ " + name + " · " + label + v, Colors.Green);
            }
            else Toasts.Show("✗ " + name + " · " + label + ": " + (string.IsNullOrEmpty(e.Message) ? "hata" : e.Message), Colors.Red);
        }
    }
}
