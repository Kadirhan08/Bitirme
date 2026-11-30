using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using VrCommand.Iot;
using Xunit;

namespace VrCommand.Desktop.Tests
{
    /// <summary>
    /// Runs Desktop/tools/fake_iot_device.py against the real (shared) IoT hub, end to end over UDP.
    /// Skipped when python3 is not installed.
    /// </summary>
    public class FakeIotDeviceTests
    {
        const string Key = "test-anahtar";

        static string Tool()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string f = Path.Combine(d.FullName, "Desktop", "tools", "fake_iot_device.py");
                if (File.Exists(f)) return f;
            }
            throw new FileNotFoundException("fake_iot_device.py not found");
        }

        static string Python()
        {
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                if (dir.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase)) continue;   // Microsoft Store stub, not Python
                foreach (var name in new[] { "python3", "python3.exe", "python.exe" })
                    if (File.Exists(Path.Combine(dir, name))) return Path.Combine(dir, name);
            }
            return null;
        }

        static Process Start(int hubPort, string key, string id, string kind, double seconds)
        {
            var psi = new ProcessStartInfo(Python())
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            foreach (var a in new[] { "-I", Tool(), "--hub", $"127.0.0.1:{hubPort}", "--key", key, "--id", id, "--kind", kind,
                                      "--hb", "300", "--seconds", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture) })
                psi.ArgumentList.Add(a);
            return Process.Start(psi);
        }

        static bool WaitFor(Func<bool> cond, double seconds = 5)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < until) { if (cond()) return true; Thread.Sleep(20); }
            return cond();
        }

        static bool CommandOk(IotHub hub, long reference)
        {
            bool ok = false;
            WaitFor(() =>
            {
                while (hub.Events.TryDequeue(out var e))
                    if (e.Kind == IotEventKind.CommandResult && e.Ref == reference) { ok = e.Ok; return true; }
                return false;
            });
            return ok;
        }

        [Fact]
        public void LampRegistersIsApprovedAndObeysEveryControlType()
        {
            if (Python() == null) return;
            var hub = new IotHub(new IotHubOptions { Port = 0, SharedKey = Key, Mdns = false });
            Assert.True(hub.Start(), hub.StartError);
            using var dev = Start(hub.Port, Key, "test-lamba", "lamp", 6);
            try
            {
                Assert.True(WaitFor(() => hub.GetDevices(IotApproval.Pending).Any(d => d.Id == "test-lamba")), "device did not register");
                var d0 = hub.GetDevice("test-lamba");
                Assert.Equal(new[] { "power", "bright", "color", "blink" }, d0.Commands.Select(c => c.Id));
                Assert.Equal(new[] { IotCommandType.Toggle, IotCommandType.Slider, IotCommandType.Enum, IotCommandType.Button }, d0.Commands.Select(c => c.Type));
                Assert.Null(hub.FindByQr("sahte_lamba"));                      // not claimed before approval
                Assert.Equal(0, hub.SendCommand("test-lamba", "power", true, out _));

                hub.Accept("test-lamba");
                Assert.Equal("test-lamba", hub.FindByQr("sahte_lamba")?.Id);

                Assert.True(CommandOk(hub, hub.SendCommand("test-lamba", "power", true, out var e1)), e1);
                Assert.True(CommandOk(hub, hub.SendCommand("test-lamba", "bright", 73, out var e2)), e2);
                Assert.True(CommandOk(hub, hub.SendCommand("test-lamba", "color", "sarı", out var e3)), e3);   // non-ASCII through HMAC both ways
                Assert.True(CommandOk(hub, hub.SendCommand("test-lamba", "blink", null, out var e4)), e4);
                var d1 = hub.GetDevice("test-lamba");
                Assert.Equal(true, d1.State["power"]);
                Assert.Equal(70.0, d1.State["bright"]);                         // snapped to the slider step
                Assert.Equal("sarı", d1.State["color"]);
                Assert.True(d1.Online);

                Assert.True(WaitFor(() => hub.GetDevice("test-lamba")?.Online == false, 12), "no bye / offline after exit");
            }
            finally
            {
                try { if (!dev.HasExited) dev.Kill(); } catch { }
                hub.Stop();
            }
        }

        [Fact]
        public void FanKindRegistersWithItsOwnControls()
        {
            if (Python() == null) return;
            var hub = new IotHub(new IotHubOptions { Port = 0, SharedKey = Key, Mdns = false, AutoAccept = true });
            Assert.True(hub.Start(), hub.StartError);
            using var dev = Start(hub.Port, Key, "test-fan", "fan", 6);
            try
            {
                Assert.True(WaitFor(() => hub.GetDevice("test-fan") != null));
                Assert.Equal(new[] { "power", "speed" }, hub.GetDevice("test-fan").Commands.Select(c => c.Id));
                Assert.True(CommandOk(hub, hub.SendCommand("test-fan", "speed", "yüksek", out var err)), err);
                Assert.Equal("yüksek", hub.GetDevice("test-fan").State["speed"]);
            }
            finally
            {
                try { if (!dev.HasExited) dev.Kill(); } catch { }
                hub.Stop();
            }
        }

        [Fact]
        public void WrongKeyIsRejected()
        {
            if (Python() == null) return;
            var hub = new IotHub(new IotHubOptions { Port = 0, SharedKey = Key, Mdns = false, AutoAccept = true });
            Assert.True(hub.Start(), hub.StartError);
            using var dev = Start(hub.Port, "baska-anahtar", "test-sahte", "lamp", 3);
            try
            {
                bool warned = WaitFor(() =>
                {
                    while (hub.Events.TryDequeue(out var e)) if (e.Kind == IotEventKind.Warning && e.Message.Contains("imza")) return true;
                    return false;
                });
                Assert.True(warned, "no signature warning");
                Assert.Null(hub.GetDevice("test-sahte"));
            }
            finally
            {
                try { if (!dev.HasExited) dev.Kill(); } catch { }
                hub.Stop();
            }
        }
    }
}
