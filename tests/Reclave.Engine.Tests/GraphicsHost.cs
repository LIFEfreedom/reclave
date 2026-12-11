using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;
using XnaGame = Microsoft.Xna.Framework.Game;

namespace Reclave.Engine.Tests;

/// <summary>
/// A real graphics device for the tests of the renderer (ReviewV11 I11-5): one window that is never shown,
/// on a thread of its own, since OpenGL belongs to the thread of its context and xunit changes threads
/// between tests. Where there is no device (a build machine), the tests are named as skipped.
/// </summary>
internal sealed class GraphicsHost
{
    private static readonly Lazy<GraphicsHost> Only = new(() => new GraphicsHost());
    private readonly System.Collections.Concurrent.BlockingCollection<Action> _work = [];
    private XnaGame? _game;
    private Effect? _effect;

    private GraphicsHost()
    {
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            try { Open(); }
            finally { ready.Set(); }
            foreach (var work in _work.GetConsumingEnumerable()) { work(); }
        }) { IsBackground = true, Name = "graphics tests" };
        thread.Start();
        ready.Wait();
    }

    /// <summary>Why there is no device here, or null.</summary>
    public static string? MissingReason => Only.Value.Missing;

    private string? Missing { get; set; }

    /// <summary>Runs a test on the device's thread; what it throws comes back.</summary>
    public static void Run(Action<GraphicsDevice, Effect> test)
    {
        var host = Only.Value;
        using var done = new ManualResetEventSlim();
        ExceptionDispatchInfo? failure = null;
        host._work.Add(() =>
        {
            try { test(host._game!.GraphicsDevice, host.Effect); }
            catch (Exception e) { failure = ExceptionDispatchInfo.Capture(e); }
            finally { done.Set(); }
        });
        Assert.True(done.Wait(TimeSpan.FromMinutes(1)), "The test of the renderer did not end.");
        failure?.Throw();
    }

    private void Open()
    {
        // MonoGame takes the first thread that comes to its Threading for the one of OpenGL.
        typeof(XnaGame).Assembly.GetType("Microsoft.Xna.Framework.Threading")
            ?.GetField("_mainThreadId", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, Environment.CurrentManagedThreadId);
        try
        {
            _game = new XnaGame();
            var manager = new GraphicsDeviceManager(_game)
            {
                PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64, GraphicsProfile = GraphicsProfile.HiDef,
                PreferredDepthStencilFormat = DepthFormat.Depth24Stencil8,
            };
            ((IGraphicsDeviceManager)manager).CreateDevice();
        }
        catch (Exception e)
        {
            // A machine without a display or with OpenGL 1.1 fails in SDL or in the first call MonoGame has no entry for.
            Missing = $"{e.GetType().Name}: {e.Message}";
        }
    }

    // Loaded by the first test, not with the device: a shader that does not load is a failure, not a reason to skip.
    private Effect Effect
    {
        get
        {
            _game!.Content.RootDirectory = Path.Combine(AppContext.BaseDirectory, "Content");
            return _effect ??= _game.Content.Load<Effect>("Layer");
        }
    }
}

/// <summary>A test that draws: skipped, and named so, on a machine without a graphics device.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class GraphicsFactAttribute : FactAttribute
{
    public GraphicsFactAttribute()
    {
        if (GraphicsHost.MissingReason is { } reason) { Skip = "No graphics device here: " + reason; }
    }
}
