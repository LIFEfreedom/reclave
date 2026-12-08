using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Reclave.Rendering;

/// <summary>Fly camera in the game's Z-up space: yaw turns around Z, pitch looks up and down.</summary>
public sealed class FreeCamera
{
    private const float Speed = 400f;
    private const float MouseDegreesPerPixel = 0.2f;

    private MouseState _previousMouse;

    public Vector3 Position { get; set; }

    /// <summary>Degrees; 0 looks along +X, 90 along +Y.</summary>
    public float Yaw { get; set; }

    /// <summary>Degrees; positive looks up.</summary>
    public float Pitch { get; set; }

    public Vector3 Forward
    {
        get
        {
            var yaw = MathHelper.ToRadians(Yaw);
            var pitch = MathHelper.ToRadians(Pitch);
            return new Vector3(MathF.Cos(yaw) * MathF.Cos(pitch), MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch));
        }
    }

    public Matrix View => Matrix.CreateLookAt(Position, Position + Forward, Vector3.UnitZ);

    public void Update(GameTime time, KeyboardState keys, MouseState mouse)
    {
        if (mouse.RightButton == ButtonState.Pressed && _previousMouse.RightButton == ButtonState.Pressed)
        {
            Yaw -= (mouse.X - _previousMouse.X) * MouseDegreesPerPixel;
            Pitch = MathHelper.Clamp(Pitch - ((mouse.Y - _previousMouse.Y) * MouseDegreesPerPixel), -89f, 89f);
        }

        _previousMouse = mouse;
        var forward = Forward;
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
        var move = Vector3.Zero;
        move += keys.IsKeyDown(Keys.W) ? forward : Vector3.Zero;
        move -= keys.IsKeyDown(Keys.S) ? forward : Vector3.Zero;
        move += keys.IsKeyDown(Keys.D) ? right : Vector3.Zero;
        move -= keys.IsKeyDown(Keys.A) ? right : Vector3.Zero;
        move += keys.IsKeyDown(Keys.Space) ? Vector3.UnitZ : Vector3.Zero;
        move -= keys.IsKeyDown(Keys.C) ? Vector3.UnitZ : Vector3.Zero;
        var speed = keys.IsKeyDown(Keys.LeftShift) ? Speed * 4 : Speed;
        Position += move * speed * (float)time.ElapsedGameTime.TotalSeconds;
    }
}
