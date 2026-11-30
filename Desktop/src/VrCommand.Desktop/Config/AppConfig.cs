using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using System.IO;
using System.Text.Json;
using VrCommand.Desktop.Util;

namespace VrCommand.Desktop.Config
{
    // Mirrors Assets/Scripts/AppConfig.cs (Unity) field for field, so both apps read the same vr_command.json.
    // The Unity classes cannot be shared directly because they carry UnityEngine attributes.

    public class CameraEntry
    {
        public string id = "", name = "", url = "", format = "h264", extraInputArgs = "";
        public float hfov = 62f;
        public bool builtIn;   // desktop only: demo / test sources that are not in vr_command.json
        public string DisplayName => string.IsNullOrEmpty(name) ? id : name;
    }

    public class VehicleConfig
    {
        public bool enabled = true;
        public string connection = "tcp:127.0.0.1:5760";
        public float takeoffAlt = 3f, speed = 1f, yawRate = 0.5f, moveTime = 1f;
        public int intentUdpPort = 14600;
    }

    public class ObjectEntry
    {
        public string qr = "", name = "", type = "udp", host = "", command = "toggle";
        public int port = 4210;
        public string DisplayName => string.IsNullOrEmpty(name) ? qr : name;
    }

    public class IotConfig
    {
        public bool enabled = true;
        public string hubName = "bitirme-hub";
        public bool mdns = true;
        public int port = 4200;
        public string sharedKey = "";
        public bool requireKey = true, autoAccept = false;
        public float offlineFactor = 3f, removeAfterSec = 300f;
        public string devicesFile = "iot_devices.json";
    }

    public class BlinkOverrides { public float shortMin = -1, shortMax = -1, doubleWindow = -1, closedThreshold = -1, openThreshold = -1; }
    public class GazeOverrides { public float dwellBeforeBlink = -1, rememberAfterLeave = -1; }

    public class AppConfigData
    {
        public string ffmpegPath = "ffmpeg";
        public CameraEntry[] cameras = Array.Empty<CameraEntry>();
        public VehicleConfig vehicle = new VehicleConfig();
        public ObjectEntry[] objects = Array.Empty<ObjectEntry>();
        public IotConfig iot = new IotConfig();
        public BlinkOverrides blink = new BlinkOverrides();
        public GazeOverrides gaze = new GazeOverrides();

        public CameraEntry FindCamera(string id) =>
            Array.Find(cameras, c => string.Equals(c.id, id, StringComparison.OrdinalIgnoreCase));
    }

    public static class AppConfig
    {
        public const string FileName = "vr_command.json";

        static readonly JsonSerializerOptions json = new JsonSerializerOptions
        {
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };

        public static AppConfigData Data { get; private set; } = new AppConfigData();
        public static string FilePath { get; private set; }
        public static string LoadError { get; private set; }
        public static string Directory => FilePath != null ? Path.GetDirectoryName(FilePath) : AppContext.BaseDirectory;

        /// <summary>
        /// Order: explicit path, $VRCOMMAND_CONFIG, ./vr_command.json, next to the executable,
        /// then Assets/StreamingAssets/vr_command.json found by walking up (running from the repo).
        /// </summary>
        public static string Locate(string explicitPath)
        {
            if (!string.IsNullOrEmpty(explicitPath)) return Path.GetFullPath(explicitPath);
            string env = Environment.GetEnvironmentVariable("VRCOMMAND_CONFIG");
            if (!string.IsNullOrEmpty(env)) return Path.GetFullPath(env);
            foreach (var dir in new[] { System.IO.Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                string f = Path.Combine(dir, FileName);
                if (File.Exists(f)) return Path.GetFullPath(f);
            }
            foreach (var start in new[] { System.IO.Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                {
                    string f = Path.Combine(d.FullName, "Assets", "StreamingAssets", FileName);
                    if (File.Exists(f)) return f;
                }
            }
            return null;
        }

        /// <summary>Set when the file loads here but Unity's stricter JsonUtility would not read it the same way.</summary>
        public static string UnityWarning { get; private set; }

        public static void Load(string explicitPath)
        {
            LoadError = null;
            UnityWarning = null;
            FilePath = Locate(explicitPath);
            try
            {
                if (FilePath == null || !File.Exists(FilePath))
                {
                    LoadError = $"{explicitPath ?? FileName} bulunamadı, varsayılanlar kullanılıyor";
                    Data = new AppConfigData();
                }
                else
                {
                    string text = File.ReadAllText(FilePath);
                    Data = Parse(text);
                    UnityWarning = UnityProblems(text);
                }
            }
            catch (Exception e)
            {
                LoadError = $"{FileName} okunamadı ({e.Message}), varsayılanlar kullanılıyor";
                Data = new AppConfigData();
            }
            if (UnityWarning != null) Log.Warn("[AppConfig] " + UnityWarning);
            if (LoadError != null) Log.Warn("[AppConfig] " + LoadError);
            else Log.Info($"[AppConfig] {FilePath}: {Data.cameras.Length} kamera, {Data.objects.Length} nesne, araç: {(Data.vehicle.enabled ? Data.vehicle.connection : "kapalı")}");
        }

        public static AppConfigData Parse(string text)
        {
            var d = JsonSerializer.Deserialize<AppConfigData>(text, json) ?? new AppConfigData();
            d.cameras ??= Array.Empty<CameraEntry>();
            d.objects ??= Array.Empty<ObjectEntry>();
            d.vehicle ??= new VehicleConfig();
            d.iot ??= new IotConfig();
            d.blink ??= new BlinkOverrides();
            d.gaze ??= new GazeOverrides();
            foreach (var c in d.cameras) c.builtIn = false;
            return d;
        }

        /// <summary>
        /// This loader is lenient (comments, trailing commas, any key casing); Unity's JsonUtility is not: it fails
        /// on comments and trailing commas (the Unity app then runs with defaults: no cameras, no objects) and
        /// silently ignores a key whose casing differs from the field. Returns a warning, or null if Unity is fine.
        /// </summary>
        public static string UnityProblems(string text)
        {
            try { using var _ = JsonDocument.Parse(text); }
            catch (JsonException e)
            {
                return $"Unity bu {FileName} dosyasını okuyamaz (yorum ya da fazladan virgül?): {e.Message}";
            }
            var wrong = new List<string>();
            using (var doc = JsonDocument.Parse(text)) CheckKeys(doc.RootElement, typeof(AppConfigData), "", wrong);
            if (wrong.Count == 0) return null;
            return $"Unity {FileName} içinde şu anahtarları tanımaz (büyük/küçük harf): " + string.Join(", ", wrong.Take(4)) + (wrong.Count > 4 ? " …" : "");
        }

        static void CheckKeys(JsonElement e, Type t, string path, List<string> wrong)
        {
            if (e.ValueKind != JsonValueKind.Object) return;
            var fields = t.GetFields(BindingFlags.Public | BindingFlags.Instance);
            foreach (var p in e.EnumerateObject())
            {
                var f = fields.FirstOrDefault(x => x.Name == p.Name);
                if (f == null)
                {
                    var near = fields.FirstOrDefault(x => string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase));
                    if (near != null) wrong.Add($"{path}{p.Name} → {near.Name}");
                    continue;
                }
                var ft = f.FieldType;
                if (ft.IsArray && ft.GetElementType().IsClass && ft.GetElementType() != typeof(string) && p.Value.ValueKind == JsonValueKind.Array)
                {
                    int i = 0;
                    foreach (var item in p.Value.EnumerateArray()) CheckKeys(item, ft.GetElementType(), $"{path}{p.Name}[{i++}].", wrong);
                }
                else if (ft.IsClass && ft != typeof(string)) CheckKeys(p.Value, ft, $"{path}{p.Name}.", wrong);
            }
        }

        /// <summary>Relative paths in the config are resolved against the config file's folder (Unity: StreamingAssets).</summary>
        public static string Resolve(string path) =>
            string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) ? path : Path.Combine(Directory, path);
    }
}
