using System.Numerics;
using Reclave.Engine.Client;

namespace Reclave.Rendering;

/// <summary>ExpandSphere (GC:100FC0E0): линейный рост за DU секунд, собственные фазы шума и затухание.</summary>
public sealed class ExpandSphereModel : ProceduralModel
{
    private readonly SphereModel _sphere = new(expand: true);
    public string Surface => _sphere.Surface;
    public int Segments => _sphere.Segments;
    public int Sides => _sphere.Sides;

    protected override void OnCreate(string parameters)
    {
        _sphere.Create("ExpandSphere", parameters);
        foreach (var surface in _sphere.PrecacheSurfaces) AddSurface(surface);
    }

    public override float BoundRadius(in ModelAnimation animation) => _sphere.GrowingRadius(animation.Time0);
    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix) => _sphere.Render(frame, animation, matrix);
}
