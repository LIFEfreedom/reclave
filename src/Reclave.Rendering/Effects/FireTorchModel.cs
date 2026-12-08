using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;

namespace Reclave.Rendering;

/// <summary>
/// The original's CXR_Model_FireTorch (GameClasses.dll 10127480, drawing 101277B0): <see cref="FireModel"/>
/// at an attach point of the carrier's skeleton — a held item's own (+44), without one nothing is
/// drawn. The string is "R,point,I" (10127480: the light's radius as an integer, the attach point, the
/// light's intensity, ≤ 0 → 1); without one the point is 1 and R 256. The frame copies the carrier's
/// state with anim1 0x0305 (height 5, half width 3), COLORS0 0xFFFF5300 and COLORS1 0xFFFFB871 and
/// draws the fire unturned at the point; the number of tongues, the seed, COLORS2 and COLORS3 stay the
/// carrier's. On an item in hand those are its ATTACHANGLES about Y and Z (a torch's 0.25 and 0: 15
/// tongues from seed 0) and the slot's state, 0 unless the item's animation set one — so the
/// original's tongues are 0 high and only waver sideways; a torch's visible flame is its Particles.
/// The flickering light (101275E0, R and I) is step 8 of part 5.7.
/// </summary>
public sealed class FireTorchModel : FireModel
{
    private const short TorchAnim1 = 0x0305;
    private const uint TorchBottom = 0xFFFF5300;
    private const uint TorchMiddle = 0xFFFFB871;

    /// <summary>+152: the attach point of the carrier's skeleton the fire burns at.</summary>
    public int Point { get; private set; } = 1;

    /// <summary>+156: the light's radius (step 8).</summary>
    public float LightRadius { get; private set; } = 256;

    /// <summary>+160: the light's intensity (step 8); 0 without a parameter string, as the constructor leaves it.</summary>
    public float LightIntensity { get; private set; }

    public override void RenderLights(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var tick = animation.Time0 * 15;
        var cell = X87.Truncate(tick);
        var fraction = tick - cell;
        var growth = Math.Min(32 * tick, LightRadius);
        var previous = (float)(growth + MFloatRandom.GetRand(4 * cell - 1) * (double)LightRadius * 0.25);
        var current = (float)(growth + MFloatRandom.GetRand(4 * cell + 3) * (double)LightRadius * 0.25);
        var radius = (float)(2 * ((current - (double)previous) * fraction + previous));
        var point = matrix.Translation + new Vector3(matrix.M31, matrix.M32, matrix.M33) * 32;
        if (animation.Skeleton is { } skeleton && AttachPoint(skeleton, Point, matrix, out var attach)) point = attach;
        if (animation.LightOrigin is { } origin && frame.Physics is { } physics)
        {
            var hit = CollisionInfo.Create();
            if (physics.IntersectLine(origin, point, CollisionFlags.None, CollisionFlags.World | CollisionFlags.PhysModel,
                MediumFlags.Solid | MediumFlags.PhysSolid, -1, true, ref hit) && hit.IsHit)
            {
                // Отступаем вдоль луча: точка остаётся со стороны носителя даже в углу двух стен.
                var distance = Vector3.Distance(origin, point);
                point = Vector3.Lerp(origin, point, Math.Max(0, hit.Time - 2 / Math.Max(distance, 0.001f)));
            }
        }
        frame.Lights.Add(new FlickerLight(point, LightIntensity * new Vector3(0.9f, 0.7f, 0.4f), radius), force: true);
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (animation.Skeleton is null || !AttachPoint(animation.Skeleton, Point, matrix, out var point))
        {
            return;
        }

        var torch = animation with { Anim1 = TorchAnim1, Colors0 = TorchBottom, Colors1 = TorchMiddle };
        base.Render(frame, torch, Matrix4x4.CreateTranslation(point));
    }

    protected override void OnCreate(string parameters)
    {
        base.OnCreate(parameters);
        if (parameters.Length == 0)
        {
            return;
        }

        // sub_1000F01A splits off the text before each ',' (all of it when there is none).
        var rest = parameters;
        LightRadius = KeyFlags.Number(Next(ref rest));
        Point = KeyFlags.Number(Next(ref rest));
        LightIntensity = ObjectPlacement.ParseFloat(Next(ref rest));
        if (LightIntensity <= 0)
        {
            LightIntensity = 1;
        }
    }

    private static string Next(ref string rest)
    {
        var comma = rest.IndexOf(',', StringComparison.Ordinal);
        string part;
        (part, rest) = comma < 0 ? (rest, "") : (rest[..comma], rest[(comma + 1)..]);
        return part;
    }
}
