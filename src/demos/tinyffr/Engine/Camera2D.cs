// SPDX-License-Identifier: MIT

using System.Numerics;
using Egodystonic.TinyFFR;
using Egodystonic.TinyFFR.Environment.Input;
using Egodystonic.TinyFFR.World;

namespace fennecs.demos.tinyffr.Engine;

/// <summary>
///     Draws the 2D demos on a plane in front of an orthographic camera, mapping Godot's 2D conventions
///     (pixels, +x right, +y down, angles clockwise) onto it. Right or middle mouse button pans, the
///     mouse wheel zooms.
/// </summary>
public sealed class Camera2D : IDisposable
{
    // One simulation pixel in world units. Keeps coordinates small for the 3D camera.
    public const float UnitsPerPixel = 0.01f;

    // At zoom 1, this many simulation pixels fit the height of the window.
    public const float ReferenceHeight = 1080f;

    private const float CameraDistance = 50f;

    private readonly DemoHost _host;
    private readonly float _minZoom;
    private readonly float _maxZoom;

    private Vector2 _center;
    private Vector2 _goalCenter;
    private float _zoom;
    private float _goalZoom;

    public Camera Camera { get; }


    public Camera2D(DemoHost host, Vector2 center, float zoom, float minZoom, float maxZoom)
    {
        _host = host;
        _center = _goalCenter = center;
        _zoom = _goalZoom = zoom;
        _minZoom = minZoom;
        _maxZoom = maxZoom;

        Camera = host.Factory.CameraBuilder.CreateCamera(new CameraCreationConfig
        {
            Position = ToLocation(center, -CameraDistance),
            ViewDirection = Direction.Forward,
            UpDirection = Direction.Up,
            ProjectionType = CameraProjectionType.Orthographic,
            OrthographicHeight = ReferenceHeight / zoom * UnitsPerPixel,
            NearPlaneDistance = 1f,
            FarPlaneDistance = CameraDistance * 2f,
        });
    }


    /// <summary>
    ///     Maps a 2D simulation position onto the plane. TinyFFR's +X points left and +Y up when
    ///     looking forward along +Z, hence both flips. Greater depth is further from the camera.
    /// </summary>
    public static Location ToLocation(Vector2 position, float depth = 0f) =>
        new(-position.X * UnitsPerPixel, -position.Y * UnitsPerPixel, depth);


    public void Update(float dt)
    {
        var input = _host.Input;

        var wheel = input.MouseScrollWheelDelta;
        if (wheel != 0) _goalZoom = Math.Clamp(_goalZoom * MathF.Pow(1.15f, wheel), _minZoom, _maxZoom);

        if (input.KeyIsCurrentlyDown(KeyboardOrMouseKey.MouseRight) || input.KeyIsCurrentlyDown(KeyboardOrMouseKey.MouseMiddle))
        {
            var drag = input.MouseCursorDelta;
            var pixelsPerScreenPixel = ReferenceHeight / _zoom / Math.Max(1, _host.Window.Size.Y);
            _goalCenter -= new Vector2(drag.X, drag.Y) * pixelsPerScreenPixel;
        }

        var blend = 1f - MathF.Exp(-12f * dt);
        _zoom = float.Lerp(_zoom, _goalZoom, blend);
        _center = Vector2.Lerp(_center, _goalCenter, blend);

        Camera.SetPosition(ToLocation(_center, -CameraDistance));
        Camera.SetOrthographicHeight(ReferenceHeight / _zoom * UnitsPerPixel);
    }


    public void Dispose() => Camera.Dispose();
}
