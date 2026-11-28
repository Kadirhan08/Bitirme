using System;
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

        public static void Load(string explicitPath)
        {
            LoadError = null;
            FilePath = Locate(explicitPath);
            try
            {
                if (FilePath == null || !File.Exists(FilePath))
                {
                    LoadError = $"{explicitPath ?? FileName} bulunamadı, varsayılanlar kullanılıyor";
                    Data = new AppConfigData();
                }
                else Data = Parse(File.ReadAllText(FilePath));
            }
            catch (Exception e)
            {
                LoadError = $"{FileName} okunamadı ({e.Message}), varsayılanlar kullanılıyor";
                Data = new AppConfigData();
            }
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

        /// <summary>Relative paths in the config are resolved against the config file's folder (Unity: StreamingAssets).</summary>
        public static string Resolve(string path) =>
            string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) ? path : Path.Combine(Directory, path);
    }
}
