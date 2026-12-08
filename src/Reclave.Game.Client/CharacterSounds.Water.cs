using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;
using Reclave.Game.Characters;

namespace Reclave.Game.Client;

public sealed partial class CharacterSounds
{
    private float _waterTime;
    private readonly MediumDescription[] _waterMediums = new MediumDescription[8];

    /// <summary>
    /// GC10160DE0 → 10160780: живой персонаж пересекает поверхность вниз быстрее 0,5 ед/такт.
    /// Нулевой таймер при появлении не разрешает всплеск; такт вне полосы делает его отрицательным.
    /// null подавляет только звук при повторном предсказании, сохраняя развитие таймера копии.
    /// </summary>
    public void TickWater(ISoundOutput? output, PhysicsWorld physics, in ObjectCore core, in CharacterState state, Vector3 feet)
    {
        if ((core.Flags & CharacterFlags.Dead) != 0) { return; }
        if (!Surface(physics, feet + Vector3.UnitZ * (2 * state.Height), feet + Vector3.UnitZ * (0.1f * state.Height), out var surface))
        {
            _waterTime = _waterTime > 0 ? 0 : _waterTime - TickSeconds;
            return;
        }

        if (_waterTime >= TickSeconds) { _waterTime = 0; } // Беззвучная рябь каждые два такта.
        else if (_waterTime < 0)
        {
            if (core.Velocity.Z < -0.5f) { output?.PlayOwn("imp_water02b", surface); }
            _waterTime = 0;
        }
        else { _waterTime += TickSeconds; }
    }

    // GC10160830: восемь проб сверху вниз; интервал вокруг первой жидкости уточняется,
    // пока длина/8 ≤ 1. Полностью сухая или погружённая полоса не содержит поверхности.
    private bool Surface(PhysicsWorld physics, Vector3 top, Vector3 bottom, out Vector3 surface)
    {
        Span<Vector3> points = stackalloc Vector3[8];
        while (true)
        {
            var delta = bottom - top;
            for (var i = 0; i < points.Length; i++) { points[i] = top + delta * (i / 7f); }
            physics.GetMediums(-1, points, _waterMediums);
            var first = 0;
            while (first < points.Length && (_waterMediums[first].MediumFlags & MediumFlags.Liquid) == 0) { first++; }
            if (first is 0 or 8) { surface = default; return false; }
            if (delta.Length() * 0.125f <= 1) { surface = points[first]; return true; }
            top = points[first - 1];
            bottom = points[first];
        }
    }
}
