using Reclave.Engine;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;
using Reclave.Game.Characters;
using Reclave.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Numerics = System.Numerics;

namespace Reclave.LevelViewer;

/// <summary>
/// The characters of a level — objects of class <c>character</c>, player and NPC alike
/// (analysis/gameplay/character.md) — standing where they were placed, animated and posed by the
/// game's own code as the server's ticks and the client's frames run it: the walk at rest of the
/// weapon's group and the channels (<see cref="CharacterAnimator"/>, GameClasses.dll 10139C80), a
/// FORCEANIM on the whole body, started again whenever it ends (10139C00), the skeleton between two
/// ticks (<see cref="CharacterPose"/>, 1013B170). MODEL — MODEL1 and MODEL2 with the same pose
/// unless RENDER_FIRST_ONLY — is skinned on the CPU (<see cref="SkinnedInstance"/>, as MXR.dll
/// 10044200), with the weapon and shield of RPGOBJECT in hand. Characters that wait for a trigger to
/// spawn are shown as if they had; spawndead ones lie in their FORCEANIM. Not modelled: physics (no
/// fall, no search for a free place), the AI, SPAWN_ANIM, blinking, the jaw, level of detail (level
/// 0 only), lighting from the light octree (the lightmap below stands in).
/// </summary>
internal sealed class CharacterScene : IDisposable
{
    // The viewer's time 0 is this tick of the level, whose first tick is 1 (ServerWorld.Simulate
    // counts before it refreshes): by then the channels have faded in at 0.35 a tick, and a
    // character at rest stands as it will stay. One that has missed more ticks than this starts
    // again as many ticks back and comes out the same.
    private const int SettleTicks = 4;

    // Items reach this far out of a character's model bounds when culling.
    private const float Reach = 64;

    private readonly List<Character> _characters = [];
    private readonly ModelCache _models;

    private CharacterScene(ModelCache models)
    {
        _models = models;
    }

    /// <summary>The batches of all characters, each with the box of its last pose.</summary>
    public IEnumerable<MeshBatch> Batches => _characters.SelectMany(character => character.Batches);

    public int Count => _characters.Count;

    public int Items { get; private set; }

    public static CharacterScene Build(
        GraphicsDevice device, World world, string worldName, TemplateLibrary templates, TemplateLibrary items, string sbz1Directory, TextureCache textures, Texture2D white, MaterialStateCache states, LightProbe probe)
    {
        var files = new ResourceManager(sbz1Directory, templates, items);
        var scene = new CharacterScene(new ModelCache(device, files, textures, white, states));
        var resources = new MapResources(worldName);
        var sources = new Dictionary<string, CharacterAnimationSource>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var spawned in world.Objects.SelectMany(templates.Spawn))
        {
            var keys = spawned.Keys;
            if (!string.Equals(spawned.ClassName, "character", StringComparison.OrdinalIgnoreCase) || scene._models.Find(keys.GetValue("MODEL")) is not { } body)
            {
                continue;
            }

            var list = keys.GetValue("ANIMLIST")?.Trim() ?? "";
            if (!sources.TryGetValue(list, out var source))
            {
                source = new CharacterAnimationSource(files, resources, list);
                sources[list] = source;
            }

            // As the character appears (101462A0, CharacterObject.Spawn and Equip): dead at once with
            // spawndead — the lying bodies of FORCEANIM —, the group of the weapon's animations and
            // its ANIMTIMESCALE; the walk's own phase (cd+2600, up to 255 ticks) is rand() in the
            // original's OnCreate (10147440) and spread by the character's number here.
            var (weapon, shield) = Equipment(keys, items);
            var group = weapon is null ? 0 : Math.Max(0, AnimationReferences.Parse(resources, weapon.GetValue("ANIM_STANCE")));
            var spawnDead = ((CharacterKeyFlags)KeyFlags.Parse(keys.GetValue("FLAGS"), CharacterKeyFlagNames.Names) & CharacterKeyFlags.SpawnDead) != 0;
            var core = new ObjectCore
            {
                Flags = spawnDead ? CharacterFlags.Dead : ObjectFlags.None,
                Anim0 = unchecked((short)((group & 0xFFF) << 4)),
            };
            var state = CharacterState.Default with
            {
                AnimationTimeScale = weapon?.GetValue("ANIMTIMESCALE") is { } scale ? ObjectPlacement.ParseFloat(scale) : 1,
                WalkPhase = (byte)(unchecked((uint)index++ * 2654435761u) >> 24),
            };

            var placement = spawned.Transform;
            var level = body.Model.Levels[0];
            var center = Numerics.Vector3.Transform((level.BoundsMin + level.BoundsMax) / 2, Upright(placement));
            var pose = body.Model.Skeleton is { } skeleton ? new CharacterPose(skeleton) : null;
            var character = new Character(
                placement,
                source,
                pose,
                core,
                state,
                ForcedAnimation(keys, resources),
                new Color(probe.Sample(Xna(placement.Translation) + new Vector3(0, 0, 16))),
                new BoundingSphere(Xna(center), body.Radius + Reach));
            scene._characters.Add(character);
            if (pose is null)
            {
                // Without a skeleton the client draws MODEL alone, rigid at the object's matrix.
                character.Body.Add(body.CreateInstance(device));
                continue;
            }

            var nodes = pose.Pose.Matrices.Length;
            var firstOnly = KeyFlags.Number(keys.GetValue("RENDER_FIRST_ONLY") ?? "") != 0;
            foreach (var part in (ReadOnlySpan<SkinnedModel?>)[body, firstOnly ? null : scene._models.Find(keys.GetValue("MODEL1")), firstOnly ? null : scene._models.Find(keys.GetValue("MODEL2"))])
            {
                if (part is not null && part.Fits(nodes))
                {
                    character.Body.Add(part.CreateInstance(device));
                }
            }

            foreach (var item in (ReadOnlySpan<RegistryNode?>)[weapon, shield])
            {
                if (item is null || scene._models.Find(item.GetValue("MODEL")) is not { } model)
                {
                    continue;
                }

                // 10132540 draws nothing on a node the skeleton lacks.
                var held = Held.Of(item, model);
                if (held.Node < nodes)
                {
                    character.Items.Add((held, model.CreateInstance(device)));
                    scene.Items++;
                }
            }
        }

        // Every buffer gets a pose once; later frames repose only what the camera sees.
        scene.Update(0, null);
        return scene;
    }

    /// <summary>
    /// Poses and skins the characters inside <paramref name="frustum"/> (all of them without one)
    /// at <paramref name="time"/> seconds, unless they already stand at that time. A FORCEANIM may
    /// carry a character far from its place (cutscene poses), so those are never culled.
    /// </summary>
    public void Update(float time, BoundingFrustum? frustum)
    {
        var position = SettleTicks + (MathF.Max(time, 0) * TickTime.PerSecond);
        var tick = (int)position;
        var fraction = position - tick;
        var stale = _characters
            .Where(character => character.PosedAt != position && (frustum is null || character.IsForced || frustum.Intersects(character.Bounds)))
            .ToList();

        // The animation finds its files through caches that are not thread-safe, so it runs here;
        // the skinning, the bulk of the work, runs in parallel; the vertices go to the GPU here.
        foreach (var character in stale)
        {
            character.Animate(tick, fraction, position);
        }

        Parallel.ForEach(stale, character => character.Skin());
        foreach (var character in stale)
        {
            character.Upload();
        }
    }

    public void Dispose()
    {
        foreach (var character in _characters)
        {
            character.Dispose();
        }

        _characters.Clear();
        _models.Dispose();
    }

    // The weapon in inventory 0 and the shield in inventory 1 that the character is given first
    // (CRPG_Object_Char::OnEvalKey, GameClasses.dll 100CF510: a key WEAPON_x, SPELL_x, ITEM_x or
    // ARMOUR_x gives the item x, ITEMn gives its value), each with a model, as CharacterObject.Equip
    // takes them. Which item the AI draws at spawn is not decoded; the first one given stands in for
    // it.
    private static (RegistryNode? Weapon, RegistryNode? Shield) Equipment(RegistryNode keys, TemplateLibrary items)
    {
        RegistryNode? weapon = null, shield = null;
        foreach (var key in keys.Find("RPGOBJECT")?.Children ?? [])
        {
            var name = key.Key.StartsWith("WEAPON_", StringComparison.OrdinalIgnoreCase) || key.Key.StartsWith("SPELL_", StringComparison.OrdinalIgnoreCase) ||
                key.Key.StartsWith("ITEM_", StringComparison.OrdinalIgnoreCase) || key.Key.StartsWith("ARMOUR_", StringComparison.OrdinalIgnoreCase)
                ? key.Key
                : key.Key.StartsWith("ITEM", StringComparison.OrdinalIgnoreCase) ? key.Value.Trim() : "";
            if (name.Length == 0 || items.Find(name) is null)
            {
                continue;
            }

            var request = new RegistryNode(name, "");
            request.SetValue("CLASSNAME", name);
            var item = items.Evaluate(request);
            if (string.IsNullOrWhiteSpace(item.GetValue("MODEL")) || item.GetValue("MODEL")!.Contains(':', StringComparison.Ordinal))
            {
                continue;
            }

            if (KeyFlags.Number(item.GetValue("ITEMTYPE") ?? "") >> 8 == 0)
            {
                weapon ??= item;
            }
            else if (string.Equals(item.GetValue("RPGCLASS")?.Trim(), "shield", StringComparison.OrdinalIgnoreCase))
            {
                shield ??= item;
            }
        }

        return (weapon, shield);
    }

    // FORCEANIM or DUMMYSEQUENCE, whichever comes last as the server reads the keys in order, and
    // FORCEANIMSTARTTIME in ticks (CharacterObject.OnEvalKey); −1 for none.
    private static (int Animation, int Start) ForcedAnimation(RegistryNode keys, MapResources resources)
    {
        var (animation, start) = (-1, 0);
        foreach (var key in keys.Children)
        {
            if (key.Key.Equals("FORCEANIM", StringComparison.OrdinalIgnoreCase))
            {
                animation = AnimationReferences.Parse(resources, key.Value);
            }
            else if (key.Key.Equals("DUMMYSEQUENCE", StringComparison.OrdinalIgnoreCase))
            {
                animation = KeyFlags.Number(key.Value.Trim());
            }
            else if (key.Key.Equals("FORCEANIMSTARTTIME", StringComparison.OrdinalIgnoreCase))
            {
                start = KeyFlags.Ticks(key.Value.Trim());
            }
        }

        return (animation, start);
    }

    // The body stands upright, turned only by the heading, whatever pitch and roll ANGLES give (the
    // body matrix, 1013AA30): the model's box for culling is there.
    private static Numerics.Matrix4x4 Upright(in Numerics.Matrix4x4 placement)
    {
        var body = Numerics.Matrix4x4.CreateRotationZ(MathF.Atan2(placement.M12, placement.M11));
        body.Translation = placement.Translation;
        return body;
    }

    private static Vector3 Xna(Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>
    /// An item in hand as clients draw it (GameClasses.dll 100D4510, 10132540): ATTACHROTTRACK the
    /// node, ATTACHPOINT the character's attach point, ATTACHANGLES the turns about Y and Z — bytes
    /// and turns, as the server sends them (CharacterObject.Held) — and the grip, point 0 of the
    /// item's own skeleton.
    /// </summary>
    private sealed record Held(int Node, int Point, Numerics.Vector3 Grip, float TurnsY, float TurnsZ)
    {
        public static Held Of(RegistryNode item, SkinnedModel model)
        {
            var angles = item.GetValue("ATTACHANGLES") is { } text ? ObjectPlacement.ParseVector(text) : Numerics.Vector3.Zero;
            var grip = model.Model.Skeleton is { AttachPoints.Count: > 0 } own ? own.AttachPoints[0] : Numerics.Vector3.Zero;
            return new Held(
                (byte)KeyFlags.Number(item.GetValue("ATTACHROTTRACK") ?? "0"),
                (byte)KeyFlags.Number(item.GetValue("ATTACHPOINT") ?? "0"),
                grip,
                angles.Y,
                angles.Z);
        }
    }

    /// <summary>
    /// A character as the server animates it — the animation words of its core, its state, its
    /// animator —, ticked by the viewer's clock, and its drawing: MODEL, MODEL1 and MODEL2 skinned by
    /// one pose (or MODEL rigid, without a skeleton) and the items in hand.
    /// </summary>
    private sealed class Character : IDisposable
    {
        private readonly Numerics.Matrix4x4 _placement;
        private readonly Numerics.Vector3 _look;
        private readonly IAnimationSource _source;
        private readonly CharacterPose? _pose;
        private readonly ObjectCore _spawnCore;
        private readonly CharacterState _spawnState;
        private readonly int _forced;
        private readonly int _forcedStart;
        private readonly Color _light;
        private CharacterAnimator _animator = new();
        private ObjectCore _core;
        private CharacterState _state;
        private int _clock;

        public Character(
            Numerics.Matrix4x4 placement, IAnimationSource source, CharacterPose? pose, ObjectCore core, CharacterState state, (int Animation, int Start) forced, Color light, BoundingSphere bounds)
        {
            _placement = placement;
            _look = EngineAngles.FromMatrix(placement);
            _source = source;
            _pose = pose;
            _spawnCore = core;
            _spawnState = state;
            (_forced, _forcedStart) = forced;
            _light = light;
            Bounds = bounds;
            IsForced = _forced != -1 && source.Find(_forced) is not null;
            Restart(0);
        }

        public List<SkinnedInstance> Body { get; } = [];

        public List<(Held Item, SkinnedInstance Mesh)> Items { get; } = [];

        public BoundingSphere Bounds { get; }

        /// <summary>A FORCEANIM with a sequence plays on the whole body.</summary>
        public bool IsForced { get; }

        /// <summary>The position in ticks of the pose the vertices hold; NaN before the first.</summary>
        public float PosedAt { get; private set; } = float.NaN;

        public IEnumerable<MeshBatch> Batches => Body.SelectMany(mesh => mesh.Batches).Concat(Items.SelectMany(item => item.Mesh.Batches));

        /// <summary>
        /// Runs the ticks up to <paramref name="tick"/> and poses the skeleton at
        /// <paramref name="fraction"/> of it. A character at rest that has missed more than
        /// <see cref="SettleTicks"/> ticks starts again that many ticks back; a FORCEANIM runs every
        /// tick from the level's first, which keeps its loop where the game has it.
        /// </summary>
        public void Animate(int tick, float fraction, float position)
        {
            if (tick < _clock || (!IsForced && tick - _clock > SettleTicks))
            {
                Restart(IsForced ? 0 : tick - SettleTicks);
            }

            while (_clock < tick)
            {
                Tick(++_clock);
            }

            _pose?.Evaluate(_source, _animator, _core, _state, _placement, fraction);
            PosedAt = position;
        }

        /// <summary>The vertices of the last pose, on the CPU: any thread, one character each.</summary>
        public void Skin()
        {
            if (_pose is null)
            {
                foreach (var mesh in Body)
                {
                    mesh.Place(_placement, _light);
                }

                return;
            }

            foreach (var mesh in Body)
            {
                mesh.Skin(_pose.Pose.Matrices, _light);
            }

            foreach (var (item, mesh) in Items)
            {
                if (_pose.ItemMatrix(item.Node, item.Point, item.Grip, item.TurnsY, item.TurnsZ) is { } matrix)
                {
                    mesh.Place(matrix, _light);
                }
            }
        }

        public void Upload()
        {
            foreach (var mesh in Body)
            {
                mesh.Upload();
            }

            foreach (var (_, mesh) in Items)
            {
                mesh.Upload();
            }
        }

        public void Dispose()
        {
            foreach (var mesh in Body)
            {
                mesh.Dispose();
            }

            foreach (var (_, mesh) in Items)
            {
                mesh.Dispose();
            }

            Body.Clear();
            Items.Clear();
        }

        // The character as it appears, before the level's first tick (101462A0): the body faces the
        // way it was placed; a dead one takes its FORCEANIM at once, which nothing ends then.
        private void Restart(int clock)
        {
            _clock = clock;
            _core = _spawnCore;
            _state = _spawnState;
            _animator = new CharacterAnimator { BodyYaw = CharacterAnimator.WrapHalf(_look.Z) };
            if ((_core.Flags & CharacterFlags.Dead) != 0)
            {
                Force(clock);
            }
        }

        // One tick of the character (slot 58, 101344B0): the FORCEANIM, then the animation of the
        // tick with the look along the placement — no AI turns it, nothing moves it. A dead NPC's
        // tick skips both (10133EE0), but its client animates it all the same from the full-body
        // animation that nothing ends for the dead, so running them here shows the same.
        private void Tick(int clock)
        {
            Force(clock);
            _animator.Tick(_source, ref _core, ref _state, new AnimationInput(clock, Numerics.Vector3.Zero, _look, Player: false), server: true);
        }

        // A FORCEANIM starts again whenever it is not the full-body animation (10139C00, with
        // SetFullBody 10137B70), FORCEANIMSTARTTIME into it, in the dying-or-forced state.
        private void Force(int clock)
        {
            if (_forced == -1 || (ushort)_core.Anim2 == _forced)
            {
                return;
            }

            if (_forced >= 0 && (_forced == 0 || _source.Find(_forced) is not null))
            {
                _core.Anim2 = unchecked((short)_forced);
            }

            _core.AnimationTick = clock - _forcedStart;
            CharacterStep.SetAnimationState(ref _core, 6);
        }
    }

    /// <summary>The models of characters and items, each built once; what fails to load is left out.</summary>
    private sealed class ModelCache(GraphicsDevice device, ResourceManager files, TextureCache textures, Texture2D white, MaterialStateCache states) : IDisposable
    {
        private readonly Dictionary<string, SkinnedModel?> _models = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>A MODEL value as the game names it (<see cref="ResourceNames.Model"/>): an .xmd under Sbz1\Models, else null.</summary>
        public SkinnedModel? Find(string? value)
        {
            var name = value?.Trim() ?? "";
            if (name.Length == 0)
            {
                return null;
            }

            var resource = ResourceNames.Model(name);
            if (!_models.TryGetValue(resource, out var model))
            {
                model = ResourceNames.ClassOf(resource) == ResourceClass.Xmd && files.GetXmd(resource) is { } xmd ? SkinnedModel.Build(device, xmd, textures, white, states) : null;
                _models[resource] = model;
            }

            return model;
        }

        public void Dispose()
        {
            foreach (var model in _models.Values)
            {
                model?.Dispose();
            }

            _models.Clear();
        }
    }
}
