using System.Numerics;

namespace VrCommand.Desktop.Video
{
    /// <summary>
    /// Where the camera picture is on screen, as a mapping between window pixels and image pixels.
    /// The flat 2D view and the 3D room both implement it, so gaze, QR outlines and the self-test work in either.
    /// </summary>
    public interface IPictureView
    {
        /// <summary>Window pixel → image pixel; false when the point is not on the picture.</summary>
        bool WindowToImage(Vector2 window, out Vector2 image);

        /// <summary>Image pixel → window pixel; false when that part of the picture is not visible.</summary>
        bool ImageToWindow(Vector2 image, out Vector2 window);
    }
}
