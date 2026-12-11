using Reclave.Engine.Client;

namespace Reclave.Rendering;

public sealed partial class SceneRenderer
{
    /// <summary>Резидентные ресурсы текущей карты; после выгрузки все счётчики равны нулю.</summary>
    public (int BspFiles, int BspMeshes, int Models, int Textures) ResidentResources =>
        (_bspFiles.Count, _bspModels.Count, _models.Count + _skinnedModels.Count, _textures.Loaded);

    private void PrepareWorld(ClientWorld world)
    {
        if (ReferenceEquals(_world, world) && _localModelWorldNumber == world.WorldNumber
            && string.Equals(_lightWorld, world.WorldName, StringComparison.OrdinalIgnoreCase)) { return; }
        UnloadWorld();
        _world = world; _localModelWorldNumber = world.WorldNumber; _lightWorld = world.WorldName;
    }

    /// <summary>Освобождает CPU/GPU-данные карты до precache новой, включая повторную загрузку того же имени.</summary>
    public void UnloadWorld()
    {
        var previous = ResidentResources;
        _layers.Effect.SetLightmap(null);
        for (var slot = 0; slot < TextureBindings.SlotCount; slot++) { _device.Textures[slot] = null; }
        Overlay.UnloadWorld();
        foreach (var mesh in _bspModels.Values) { mesh?.Dispose(); }
        _bspModels.Clear();
        foreach (var levels in _models.Values) { foreach (var model in levels) { model?.Dispose(); } }
        _models.Clear();
        foreach (var drawing in _skinned.Values) { drawing.Mesh.Dispose(); }
        _skinned.Clear();
        foreach (var levels in _skinnedModels.Values) { foreach (var model in levels) { model?.Dispose(); } }
        _skinnedModels.Clear();
        foreach (var file in _bspFiles.Values) { file?.Pages.Dispose(); }
        _bspFiles.Clear(); _skies.Clear(); _unknown.Clear();
        _portalView = null; _portalModel = null; _portalBoxes.Clear();
        _fogModel = null; _fogVolumes = null; _fogGeometry.Clear();
        _localModels.Clear(); _surfaceOverrides.Clear();
        _worldMesh = null; _sky = null; _world = null; _localModelWorldNumber = -1; _lightWorld = "";
        _instances.Clear(); _procedurals.Clear(); _billboards.Clear(); _stale.Clear();
        _wavePaddings.Clear();
        _translucent.Clear(); _opaqueDynamic.Clear();
        _procedural.Flares.Clear(); _procedural.Lights.Clear();
        _wallmarks.Clear(); _dropShadow.Clear(); _characterShadows.Clear();
        _wallmarkWorld = null; _wallmarkWorldNumber = -1; _wallmarksSeen = 0;
        foreach (var shadow in _shadowSlots) { shadow?.Target.Dispose(); }
        Array.Clear(_shadowSlots);
        _geometry.ReleaseWorld(); _buffers.Dispose();
        _layers.ReleaseWaveGeometry();
        _library.Clear(); _textures.Clear();
        var disposed = TextureBindings.DisposedSlots(_device);
        if (disposed.Length > 0) { Log?.Invoke($"После выгрузки карты освобождённые текстуры остались в слотах: {string.Join(", ", disposed)}."); }
        if (previous != default) { Log?.Invoke($"Ресурсы карты выгружены: {previous} -> {ResidentResources}."); }
    }
}
