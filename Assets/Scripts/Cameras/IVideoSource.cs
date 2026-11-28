using UnityEngine;

public interface IVideoSource
{
    string Name { get; }
    Texture2D Texture { get; }
    int Width { get; }
    int Height { get; }
    bool TopDown { get; }
    int FrameCount { get; }
    float LastFrameTime { get; }
    string Status { get; }
    string Start();
    bool Update();
    void CopyTopDown(Color32[] dst);
    void Stop();
}
