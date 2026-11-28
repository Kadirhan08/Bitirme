using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
#if OPENCVSHARP
using OpenCvSharp;
#endif

public static class WeChatQr
{
    public struct Hit
    {
        public string text;
        public Vector2[] corners;
    }

#if OPENCVSHARP
    static WeChatQRCode detector;

    public static bool Available => detector != null;

    public static string Init(string modelDir)
    {
        try
        {
            string[] f = { "detect.prototxt", "detect.caffemodel", "sr.prototxt", "sr.caffemodel" };
            bool haveModels = Array.TrueForAll(f, n => File.Exists(Path.Combine(modelDir, n)));
            detector = haveModels
                ? new WeChatQRCode(Path.Combine(modelDir, f[0]), Path.Combine(modelDir, f[1]),
                                   Path.Combine(modelDir, f[2]), Path.Combine(modelDir, f[3]))
                : new WeChatQRCode();
            return haveModels ? null : "Model dosyaları bulunamadı (" + modelDir + "); modelsiz çalışıyor, okuma daha zayıf olur.";
        }
        catch (Exception e)
        {
            detector = null;
            string msg = e.GetType().Name + ": " + e.Message;
            for (var inner = e.InnerException; inner != null; inner = inner.InnerException)
                msg += " → " + inner.GetType().Name + ": " + inner.Message;
            return msg;
        }
    }

    public static List<Hit> Decode(byte[] gray, int w, int h)
    {
        var list = new List<Hit>();
        if (detector == null) return list;
        using (var mat = new Mat(h, w, MatType.CV_8UC1))
        {
            mat.SetArray(gray);
            string[] texts = detector.DetectAndDecode(mat, out Point2f[][] pts);
            for (int i = 0; i < texts.Length; i++)
            {
                if (string.IsNullOrEmpty(texts[i])) continue;
                var c = new Vector2[4];
                if (pts != null && i < pts.Length && pts[i] != null && pts[i].Length >= 4)
                    for (int k = 0; k < 4; k++) c[k] = new Vector2(pts[i][k].X, pts[i][k].Y);
                list.Add(new Hit { text = texts[i], corners = c });
            }
        }
        return list;
    }
#else
    public static bool Available => false;
    public static string Init(string modelDir) => "OpenCvSharp etkin değil (Scripting Define Symbols'a OPENCVSHARP eklenmemiş).";
    public static List<Hit> Decode(byte[] gray, int w, int h) => new List<Hit>();
#endif
}
