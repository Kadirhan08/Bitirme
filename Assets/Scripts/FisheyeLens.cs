using System;
using System.Collections.Generic;
using UnityEngine;

public class FisheyeLens
{
    public float fx, fy, cx, cy;
    public readonly float[] k = new float[4];
    public string Source = "";

    public bool Project(Vector3 dir, out Vector2 px)
    {
        px = Vector2.zero;
        dir.Normalize();
        float x = dir.x, y = -dir.y, z = dir.z;
        float r = Mathf.Sqrt(x * x + y * y);
        float th = Mathf.Atan2(r, z);
        if (th > Mathf.PI * 0.75f) return false;
        float t2 = th * th;
        float thd = th * (1f + t2 * (k[0] + t2 * (k[1] + t2 * (k[2] + t2 * k[3]))));
        float s = r > 1e-6f ? thd / r : 0f;
        px = new Vector2(cx + fx * x * s, cy + fy * y * s);
        return true;
    }

    public Vector3 Unproject(Vector2 px, out float theta)
    {
        float x = (px.x - cx) / fx, y = (px.y - cy) / fy;
        float thd = Mathf.Sqrt(x * x + y * y);
        theta = SolveTheta(thd);
        if (thd < 1e-6f) return Vector3.forward;
        float s = Mathf.Sin(theta) / thd;
        return new Vector3(x * s, -y * s, Mathf.Cos(theta));
    }

    float SolveTheta(float thd)
    {
        float th = thd;
        for (int i = 0; i < 12; i++)
        {
            float t2 = th * th;
            float f = th * (1f + t2 * (k[0] + t2 * (k[1] + t2 * (k[2] + t2 * k[3])))) - thd;
            float df = 1f + t2 * (3f * k[0] + t2 * (5f * k[1] + t2 * (7f * k[2] + t2 * 9f * k[3])));
            if (Mathf.Abs(df) < 1e-6f) break;
            float step = f / df;
            th -= step;
            if (Mathf.Abs(step) < 1e-6f) break;
        }
        return Mathf.Clamp(th, 0f, Mathf.PI);
    }

    public FisheyeLens Scaled(float s)
    {
        var l = new FisheyeLens { fx = fx * s, fy = fy * s, cx = cx, cy = cy, Source = Source };
        Array.Copy(k, l.k, k.Length);
        return l;
    }

    public static FisheyeLens Equidistant(int w, int h, float fovDeg)
    {
        float f = (w * 0.5f) / (fovDeg * 0.5f * Mathf.Deg2Rad);
        return new FisheyeLens { fx = f, fy = f, cx = w * 0.5f, cy = h * 0.5f, Source = $"yedek: eşit uzaklıklı {fovDeg:F0}°" };
    }

    public Mesh BuildDome(RectInt eye, int fullW, int fullH, bool topDown, float radius, float maxThetaDeg, int grid = 48)
    {
        int n = grid + 1;
        var verts = new Vector3[n * n];
        var uvs = new Vector2[n * n];
        var ok = new bool[n * n];
        float maxTh = maxThetaDeg * Mathf.Deg2Rad;
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                var p = new Vector2(eye.width * i / (float)grid, eye.height * j / (float)grid);
                Vector3 d = Unproject(p, out float th);
                int idx = j * n + i;
                ok[idx] = th <= maxTh;
                verts[idx] = d * radius;
                float u = (eye.x + p.x) / fullW, v = (eye.y + p.y) / fullH;
                uvs[idx] = new Vector2(u, topDown ? v : 1f - v);
            }
        var tris = new List<int>(grid * grid * 6);
        for (int j = 0; j < grid; j++)
            for (int i = 0; i < grid; i++)
            {
                int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
                if (!(ok[a] && ok[b] && ok[c] && ok[d])) continue;
                tris.Add(a); tris.Add(b); tris.Add(c);
                tris.Add(b); tris.Add(d); tris.Add(c);
            }
        var mesh = new Mesh { name = "FisheyeDome" };
        if (verts.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    public override string ToString() =>
        $"odak ({fx:F1}, {fy:F1}) merkez ({cx:F1}, {cy:F1}) k [{string.Join(", ", Array.ConvertAll(k, v => v.ToString("F4")))}] ({Source})";
}
