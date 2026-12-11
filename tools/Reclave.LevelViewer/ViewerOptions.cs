using System.Globalization;

namespace Reclave.LevelViewer;

/// <summary>Thrown when --help or -h asks for usage instead of a world.</summary>
internal sealed class HelpRequestedException : Exception;

/// <summary>Command line; see <see cref="Usage"/>.</summary>
internal sealed class ViewerOptions
{
    public const string Usage = """
        usage: levelviewer [--game <Enclave dir>] [--world <name or .xw path>]
                           [--camera x,y,z,yaw,pitch] [--time <seconds>] [--detail <0..1>]
                           [--screenshot <out.png>] [--no-sky] [--no-fog] [--no-lightmaps] [--no-models]
                           [--help | -h]
                           [--no-characters] [--lightmaps-only]
          --game        the original install (default: the Steam path)
          --world       a world under Sbz1\Worlds, e.g. Csd01 (default), or a path to an .xw
          --camera      start position and view angles in degrees (Z is up)
          --time        start time of surface, sky and character animations, in seconds (default 0)
          --detail      tessellation of curved brushes, the engine's XR_SPLINETESSLEVEL (default 0.5)
          --screenshot  render one frame to a PNG and exit
          --no-sky, --no-fog, --no-lightmaps  start with the sky, the fog or the lightmaps off
          --no-models   leave out the .xmd models that objects place (trees, lamps, props)
          --no-characters  leave out the characters (skinned, animated at rest, items in hand)
          --lightmaps-only  draw lit surfaces white, to look at the lightmaps alone
          --help, -h    print this help and exit
        keys: WASD move, right mouse look, Space/C up/down, Shift fast,
              PageUp/PageDown — уровни в корне Sbz1\Worlds,
              L lightmaps, K sky, F fog, N characters, P pause animations, F12 screenshot, Esc quit
        """;

    public string GameDirectory { get; private set; } = @"C:\Program Files (x86)\Steam\steamapps\common\Enclave";

    public string World { get; private set; } = "Csd01";

    public float[]? Camera { get; private set; }

    public float Time { get; private set; }

    public float SplineDetail { get; private set; } = 0.5f;

    public string? Screenshot { get; private set; }

    public bool Sky { get; private set; } = true;

    public bool Fog { get; private set; } = true;

    public bool Lightmaps { get; private set; } = true;

    public bool Models { get; private set; } = true;

    public bool Characters { get; private set; } = true;

    public bool LightmapsOnly { get; private set; }

    public ViewerOptions WithWorld(string world)
    {
        World = world;
        return this;
    }

    // float.Parse takes "Infinity", "NaN" and 1e99, and none of them is a time or a place.
    private static float Number(string text) =>
        float.Parse(text, CultureInfo.InvariantCulture) is var value && float.IsFinite(value) ? value : throw new ArgumentException($"Not a finite number: {text}.");

    public static ViewerOptions Parse(string[] args)
    {
        var options = new ViewerOptions();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--no-sky":
                    options.Sky = false;
                    continue;
                case "--no-fog":
                    options.Fog = false;
                    continue;
                case "--no-lightmaps":
                    options.Lightmaps = false;
                    continue;
                case "--no-models":
                    options.Models = false;
                    continue;
                case "--no-characters":
                    options.Characters = false;
                    continue;
                case "--help":
                case "-h": throw new HelpRequestedException();
                case "--lightmaps-only":
                    options.LightmapsOnly = true;
                    continue;
                default:
                    break;
            }

            var value = i + 1 < args.Length ? args[i + 1] : throw new ArgumentException(Usage);
            switch (args[i])
            {
                case "--game":
                    options.GameDirectory = value;
                    break;
                case "--world":
                    options.World = value;
                    break;
                case "--screenshot":
                    options.Screenshot = value;
                    break;
                case "--time":
                    options.Time = Number(value);
                    break;
                case "--detail":
                    options.SplineDetail = Math.Clamp(Number(value), 0, 1);
                    break;
                case "--camera":
                    options.Camera = [.. value.Split(',').Select(Number)];
                    if (options.Camera.Length != 5)
                    {
                        throw new ArgumentException(Usage);
                    }

                    break;
                default:
                    throw new ArgumentException(Usage);
            }

            i++;
        }

        return options;
    }
}
