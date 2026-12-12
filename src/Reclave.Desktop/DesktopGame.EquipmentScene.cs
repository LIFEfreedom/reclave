using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Reclave.Engine.Client;
using Reclave.Rendering;
using Num = System.Numerics;

namespace Reclave.Desktop;

internal sealed partial class DesktopGame
{
    private RenderTarget2D? _equipmentScene;
    // The targets before the scene, into a kept array (review V9, R9-3): GetRenderTargets() is a new one each call.
    private RenderTargetBinding[] _equipmentTargets = [];

    /// <summary>
    /// The hero of the equipment screen. In the original it is no separate preview: the hero stands
    /// in the world campaign.xw on its info_player_start (GC:10040655), the client looks through the
    /// path player1 (GC:1003F285), and the window lays a foreground frame with alpha over it — the
    /// lower wing and the panel (GW:1005C0D0). The world has nothing to draw but its objects — its BSP
    /// is *NODRAW and *PHYSICAL. Here the world view goes to a full-screen layer with a clear background
    /// that the window lays between its background videos and that foreground.
    /// </summary>
    private void RenderEquipmentScene()
    {
        if (_campaignWindow is not { EquipmentSceneVisible: true } || _client is not { } world || _renderer is not { } renderer) { return; }

        var viewport = GraphicsDevice.Viewport;
        if (_equipmentScene is null || _equipmentScene.Width != viewport.Width || _equipmentScene.Height != viewport.Height)
        {
            _equipmentScene?.Dispose();
            _equipmentScene = new RenderTarget2D(GraphicsDevice, viewport.Width, viewport.Height, false, SurfaceFormat.Color, DepthFormat.Depth24);
        }

        if (_equipmentTargets.Length != GraphicsDevice.RenderTargetCount) { _equipmentTargets = new RenderTargetBinding[GraphicsDevice.RenderTargetCount]; }
        GraphicsDevice.GetRenderTargets(_equipmentTargets);
        var targets = _equipmentTargets;
        try
        {
            GraphicsDevice.SetRenderTarget(_equipmentScene);
            GraphicsDevice.Viewport = new Viewport(0, 0, viewport.Width, viewport.Height);
            var (eye, forward, up, fieldOfView, far, lodFieldOfView) = View();
            var projection = Matrix.CreatePerspectiveFieldOfView(fieldOfView, GraphicsDevice.Viewport.AspectRatio, NearPlane, far);
            renderer.Begin(world, new FrameView(Matrix.CreateLookAt(eye, eye + forward, up), projection, eye, world.SurfaceTime, lodFieldOfView, far));
            world.Render(renderer, new Num.Vector3(eye.X, eye.Y, eye.Z));
            renderer.End(Color.Transparent);
            renderer.Overlay.CoverBodies();
        }
        finally
        {
            GraphicsDevice.SetRenderTargets(targets);
            GraphicsDevice.Viewport = viewport;
        }
    }

    private void DrawEquipmentScene(IOverlaySink _)
    {
        if (_equipmentScene is not null) { _renderer!.Overlay.Image(_equipmentScene, new Num.Vector4(0, 0, 640, 480), uint.MaxValue); }
    }
}
