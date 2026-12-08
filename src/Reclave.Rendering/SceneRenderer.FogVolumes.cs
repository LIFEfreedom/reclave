using Reclave.Formats.Worlds;

namespace Reclave.Rendering;

/// <summary>The volumetric fog of the world model (<see cref="FogVolumes"/>), drawn after the opaque frame.</summary>
public sealed partial class SceneRenderer
{
    private const string FogTableTexture = "SPECIAL_FOGTABLE";
    private readonly FogVolumeGeometry _fogGeometry = new();
    private FogVolumeRenderer? _fogRenderer;
    private BspModel? _fogModel;
    private FogVolumes? _fogVolumes;
    private SplineFaceSource? _fogSplines;

    /// <summary>Fog leaves, fog portals and vertices of the last frame's volumetric fog.</summary>
    public (int Leaves, int Portals, int Vertices) FogVolumeStatistics =>
        (_fogGeometry.Leaves, _fogGeometry.Portals, _fogGeometry.Vertices.Count);

    // MXR.dll 1006AAC0 draws the fog of each visible fog leaf among the world's passes; here it goes over
    // the opaque frame, before the translucent batches. The fog key (F7, --no-fog) turns it off with the depth fog.
    private void DrawFogVolumes()
    {
        _fogGeometry.Clear();
        if (!_settings.Fog || _worldMesh is not { } mesh)
        {
            return;
        }

        if (!ReferenceEquals(_fogModel, mesh.Model))
        {
            _fogModel = mesh.Model;
            _fogVolumes = FogVolumes.Of(mesh.Model, _container.Find(FogTableTexture)?.Width ?? 8);
        }

        if (_fogVolumes is null || _textures.Get(FogTableTexture) is not { } table)
        {
            return;
        }

        var visible = _settings.PortalCulling && _portalView is { } view && ReferenceEquals(_portalModel, mesh.Model) ? view.VisibleLeaves : null;
        _fogSplines ??= (brush, face, grid) => _worldMesh is { } drawing && drawing.SplineFace(brush, face, grid, SplineDetail);
        _fogVolumes.Build(new System.Numerics.Vector3(_view.Eye.X, _view.Eye.Y, _view.Eye.Z), visible, _fogGeometry, _fogSplines);
        (_fogRenderer ??= new FogVolumeRenderer(_device)).Draw(_device, _fogGeometry, table, _view.View, _view.Projection);
    }
}
