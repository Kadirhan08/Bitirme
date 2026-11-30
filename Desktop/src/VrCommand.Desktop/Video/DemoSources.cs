using System;
using System.Collections.Generic;
using System.IO;
using VrCommand.Desktop.Config;
using VrCommand.Desktop.Util;
using ZXing;
using ZXing.QrCode;

namespace VrCommand.Desktop.Video
{
    /// <summary>
    /// Built-in sources that need no camera:
    /// <list type="bullet">
    /// <item><c>demo_qr</c> (the default): the emulated headset passthrough, a 3D room whose devices carry QR
    /// codes (Scene/World3D). Drawn by the app itself, not ffmpeg.</item>
    /// <item><c>qr_sheet</c>: a still image with one QR code per configured object, played through ffmpeg like a
    /// real camera (shown as the head-locked camera panel).</item>
    /// <item><c>test_pattern</c>: ffmpeg's moving test pattern, to check the decode/render frame rate.</item>
    /// </list>
    /// </summary>
    public static class DemoSources
    {
        public const string QrId = "demo_qr", SheetId = "qr_sheet", PatternId = "test_pattern";
        /// <summary>Camera format of the built-in room: no ffmpeg, the app draws it.</summary>
        public const string RoomFormat = "room";
        public const string UnregisteredQr = "kayitsiz_ornek";

        public static CameraEntry[] Create(AppConfigData cfg)
        {
            var list = new List<CameraEntry>
            {
                new CameraEntry { id = QrId, name = "Passthrough: sanal oda + QR (demo_qr)", format = RoomFormat, url = "", builtIn = true },
            };
            try
            {
                string path = WriteQrImage(cfg, Path.Combine(Path.GetTempPath(), "vrcommand-desktop", "qr_sheet.pgm"));
                list.Add(new CameraEntry
                {
                    id = SheetId, name = "QR kağıdı (yerleşik görüntü)", url = path, format = "image2",
                    extraInputArgs = "-re -loop 1 -framerate 10", builtIn = true,
                });
            }
            catch (Exception e) { Log.Warn("[Demo] QR görüntüsü yazılamadı: " + e.Message); }
            list.Add(new CameraEntry
            {
                id = PatternId, name = "Test deseni 1280x720@30 (yerleşik)", url = "testsrc2=size=1280x720:rate=30",
                format = "lavfi", extraInputArgs = "-re", builtIn = true,
            });
            return list.ToArray();
        }

        public static List<string> QrTexts(AppConfigData cfg)
        {
            var texts = new List<string>();
            foreach (var o in cfg.objects) if (!string.IsNullOrWhiteSpace(o.qr) && !texts.Contains(o.qr)) texts.Add(o.qr);
            texts.Add(UnregisteredQr);
            return texts;
        }

        /// <summary>Writes a 1280x720 greyscale PGM (ffmpeg reads it natively) with the QR codes in a grid.</summary>
        public static string WriteQrImage(AppConfigData cfg, string path, int width = 1280, int height = 720)
        {
            var texts = QrTexts(cfg);
            var img = new byte[width * height];
            Array.Fill(img, (byte)200);
            int cols = Math.Min(3, texts.Count), rows = (texts.Count + cols - 1) / cols;
            int cell = Math.Min(width / cols, height / rows);
            int qr = (int)(cell * 0.72f);
            var writer = new QRCodeWriter();
            var hints = new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = 2 };
            for (int i = 0; i < texts.Count; i++)
            {
                var m = writer.encode(texts[i], BarcodeFormat.QR_CODE, qr, qr, hints);
                int cx = (i % cols) * (width / cols) + (width / cols - m.Width) / 2;
                int cy = (i / cols) * (height / rows) + (height / rows - m.Height) / 2;
                for (int y = 0; y < m.Height; y++)
                    for (int x = 0; x < m.Width; x++)
                    {
                        int px = cx + x, py = cy + y;
                        if (px >= 0 && py >= 0 && px < width && py < height) img[py * width + px] = m[x, y] ? (byte)20 : (byte)250;
                    }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var fs = File.Create(path))
            {
                var header = System.Text.Encoding.ASCII.GetBytes($"P5\n{width} {height}\n255\n");
                fs.Write(header, 0, header.Length);
                fs.Write(img, 0, img.Length);
            }
            return path;
        }
    }
}
