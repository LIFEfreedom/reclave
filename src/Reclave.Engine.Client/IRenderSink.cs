using System.Numerics;

namespace Reclave.Engine.Client;

/// <summary>
/// Depth fog of a view (CXR_FogState): linear from <see cref="Near"/> to <see cref="Far"/>, colour
/// ARGB, the strongest fog <see cref="Density"/> in [0, 1]. The engine has no fog when the near
/// distance is 100 000 or more. <see cref="CullOffset"/> is the level's XR_FOGCULLOFFSET and
/// <see cref="InMedium"/> says the eye is in a liquid or a depthfog medium: with them the world is not
/// drawn past the fog's end (analysis/engine/client.md §Мир, небо, туман).
/// </summary>
public readonly record struct ViewFog(float Near, float Far, uint Color, float Density, float CullOffset = 0, bool InMedium = false)
{
    public bool Enabled => Near < 100_000 && Far > Near;
}

/// <summary>
/// Where client classes put what they draw (docs/architecture.md §Клиент; the original's
/// Render_AddModel with modes 0, 1 and 2). Models are world resource numbers of the client's
/// table; the rendering backend of the host resolves and draws them.
/// </summary>
public interface IRenderSink
{
    /// <summary>The world model at its own place (mode 1): lightmaps, sky mask, visibility.</summary>
    void AddWorld(int model);

    /// <summary>
    /// The world model with the animation state <c>worldspawn</c> gives it (GameClasses.dll 1002BCF0):
    /// its surfaces run by it. A sink that ignores the state draws it as <see cref="AddWorld(int)"/>.
    /// </summary>
    void AddWorld(int model, in ModelAnimation animation) => AddWorld(model);

    /// <summary>Состояние пользовательского портала текущего вида; серверный PVS не меняется.</summary>
    void SetUserPortal(int portal, bool open) { }

    /// <summary>Обход мира после прохода 1 и до обычных объектов.</summary>
    void PrepareView() { }

    /// <summary>Отсечение обычного объекта по клиентскому графу текущего вида.</summary>
    bool IsVisible(ClientObject obj) => true;

    /// <summary>A sky model around the camera (mode 2) with the sky object's word.</summary>
    void AddSky(int model, int flags);

    /// <summary>
    /// The sky with the state <c>worldsky</c> gives it (GameClasses.dll 1002C1B0): its layers, their
    /// keys and surfaces run by the state's time0 (MXR.dll 100768B0, 10073DF0).
    /// </summary>
    void AddSky(int model, int flags, in ModelAnimation animation) => AddSky(model, flags);

    /// <summary>The depth fog of the view.</summary>
    void SetFog(in ViewFog fog);

    /// <summary>
    /// A model at a matrix (mode 0) with the animation state its carrier made (<see cref="ModelAnimation"/>),
    /// culled by its box; <paramref name="alpha"/> below 1 fades it.
    /// </summary>
    void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1);

    /// <summary>Свет модели без её геометрии: скрытие тела камерой не выключает переносной факел.</summary>
    void AddModelLights(int model, in Matrix4x4 matrix, in ModelAnimation animation) { }

    /// <summary>Локальная модель по имени: номер ресурса сервера ей не назначается.</summary>
    void AddModel(string model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) { }

    /// <summary>
    /// A model skinned by a pose: <paramref name="nodes"/> take its bind-pose vertices to the world
    /// (a character's MODEL0…2). <paramref name="instance"/> names the drawing from frame to frame, so
    /// the backend can keep its vertices; <paramref name="origin"/> is where it stands and is lit;
    /// <paramref name="alpha"/> below 1 fades it (a body about to go).
    /// </summary>
    void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1);

    /// <summary>
    /// <see cref="AddSkinnedModel(int, int, ReadOnlySpan{Matrix4x4}, Vector3, float)"/> with the
    /// state its carrier gives the model (GameClasses.dll 1015BB40): its surfaces run by it.
    /// </summary>
    void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, in ModelAnimation animation, float alpha = 1) =>
        AddSkinnedModel(instance, model, nodes, origin, alpha);

    /// <summary>Поверхность в точке мира, обращённая к камере; radius — половина стороны.</summary>
    void AddBillboard(string surface, Vector3 position, float radius, float time) { }

    /// <summary>Точечный источник вида; force обходит выключенный xr_dlight.</summary>
    void AddLight(Vector3 position, Vector3 color, float radius, bool force = false) { }

    /// <summary>
    /// Свет магии посохов, свой у ремейка (decisions.md 58): точечный источник, который backend
    /// отбрасывает, когда на странице «Remake» выключено свечение магии (REMAKE_MAGICGLOW).
    /// </summary>
    void AddMagicGlow(Vector3 position, Vector3 color, float radius) => AddLight(position, color, radius);

    /// <summary>GC1015BB40: простая S_DROPSHADOW живёт один кадр, без постоянного следа.</summary>
    void AddDropShadow(Vector3 position, float alpha) { }

    /// <summary>Тень тела после вычисления позы MODEL0…2; backend выбирает силуэт либо простую тень.</summary>
    void AddCharacterShadow(in CharacterShadow shadow) => AddDropShadow(shadow.Placement.Translation, shadow.Alpha);

    /// <summary>
    /// Ремейк: рисует ли backend подсветку заслонённых моделей (<see cref="SetOccludedHighlight"/>);
    /// без неё подсвечивать и обходить ради неё отсечение незачем.
    /// </summary>
    bool HighlightsOccluded => false;

    /// <summary>
    /// Ремейк: цвет (RGB и непрозрачность), которым следующие модели видны там, где их заслоняет
    /// мир (союзник за стеной); <see cref="Vector4.Zero"/> снимает подсветку.
    /// </summary>
    void SetOccludedHighlight(Vector4 color) { }
}

/// <summary>GC1015BB40: тело и центр его мирового bbox, номер игрока и камера текущей сцены.</summary>
public readonly record struct CharacterShadow(int Instance, int Model0, int Model1, int Model2, Matrix4x4 Placement, Vector3 Center, bool Skinned, bool Player, bool Cutscene, float Alpha);

/// <summary>
/// Where the client's sounds go (the original's sound context, analysis/engine/sound.md §Клиент):
/// the host's audio plays them by the world's SND: resources.
/// </summary>
public interface ISoundOutput
{
    /// <summary>A sound the server started (channel 0).</summary>
    void Play(in SoundEvent sound);

    /// <summary>An object's looping sound slot as the update leaves it (channel 2); 0 stops it.</summary>
    void Loop(int index, int slot, int sound, Vector3 position);

    /// <summary>Скорость исходной петли: разность матриц соседних тиков ×20, в единицах/с.</summary>
    void Loop(int index, int slot, int sound, Vector3 position, Vector3 velocity) => Loop(index, slot, sound, position);

    /// <summary>
    /// A sound the client plays itself (channel 1): an animation's event — a step, a swing —, a
    /// splash. By its SFX name, since the client picks it from a character's dialogue or items.
    /// </summary>
    void PlayOwn(string sound, Vector3 position);

    /// <summary>
    /// A voice line of an object (channel 3, the character's net message 0x23): it cuts the line the
    /// object still speaks and stays where it started.
    /// </summary>
    void Speak(int index, int sound, Vector3 position);

    /// <summary>Поколение отделяет новую сущность от голоса удалённого объекта с тем же индексом.</summary>
    void Speak(int index, ushort generation, int sound, Vector3 position) => Speak(index, sound, position);

    /// <summary>Активный голос и его амплитуда; backend отсутствует — челюсть не поправляется.</summary>
    bool TryGetAmplitude(int index, out float amplitude) { amplitude = 0; return false; }

    bool TryGetAmplitude(int index, ushort generation, out float amplitude) => TryGetAmplitude(index, out amplitude);

    /// <summary>Новое поколение мира: очистить привязки, сохранив продолжающуюся реплику.</summary>
    void BeginWorld() { }

    /// <summary>
    /// The world's resources are known (the client's precache, after the renderer's): the waves its
    /// sounds can play are prepared now, so a first play costs a frame nothing (rs_preload_sound).
    /// </summary>
    void Precache(ClientWorld world) { }

    void SetWorldVolume(float volume) { }
}

/// <summary>Runs when the server says the world is sent: the host loads what the frame will need.</summary>
public interface IClientPrecache
{
    /// <summary>Освободить предыдущую карту до получения ресурсов новой; GUI перехода остаётся доступен.</summary>
    void UnloadWorld() { }
    void Precache(ClientWorld world);
}

/// <summary>
/// When updates are applied (docs/architecture.md, Р10): the local client applies each as it comes,
/// the network client keeps up to four and applies them by its own clock (<see cref="NetworkClock"/>).
/// </summary>
public interface IClientClock
{
    /// <summary>
    /// How many of the waiting updates to apply now, oldest first; <paramref name="queued"/> holds
    /// the ticks each of them covers.
    /// </summary>
    int UpdatesToApply(IReadOnlyList<int> queued);

    /// <summary>The session began a new world: the clock starts again with its first update.</summary>
    void Restart()
    {
    }
}

/// <summary>
/// The clock of the client in the server's process: every update at once; the fraction of a tick
/// the frame shows is the rest of the host's time accumulator (the original's message 0x1E).
/// </summary>
public sealed class LocalClock : IClientClock
{
    public int UpdatesToApply(IReadOnlyList<int> queued) => queued.Count;
}
