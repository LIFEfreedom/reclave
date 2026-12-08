using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;

namespace Reclave.XdfDump;

internal static partial class Program
{
    /// <summary>Одни сообщения HUD/реплик/камер проходят через обычные digest-проверки loopback и UDP.</summary>
    private sealed class PresentationCheck
    {
        private readonly ServerWorld _world;
        private readonly int _begin;
        private readonly int _speaker;
        private readonly int _narrator;
        private readonly int _camera;
        private readonly int _owner;
        private readonly int _coins;
        public const int RequiredTicks = 32;

        public PresentationCheck(ServerWorld world)
        {
            _world = world; _begin = world.Tick;
            _owner = world.Players.FirstOrDefault(static p => p is { Object: > 0 })?.Object ?? 0;
            _coins = (world[_owner] as CharacterObject)?.Coins ?? 0;
            var position = world.WorldMatrix(_owner).Translation;
            var keys = new RegistryNode("stage56_speaker", "");
            keys.SetValue("CLASSNAME", "Character"); keys.SetValue("DIALOGUE", "Dlg_Mordessa");
            keys.SetValue("PHYS_GHOST", "1"); keys.SetValue("PHYS_NOGRAVITY", "1"); keys.SetValue("PHYS_IMMUNE", "1");
            _speaker = world.Create(keys, Matrix4x4.CreateTranslation(position + new Vector3(256, 0, 50)));
            if (world[_speaker] is { } speaker) { speaker.Core.Flags |= ObjectFlags.LinkInfinite; }
            var narrator = new RegistryNode("stage59_narrator", "");
            narrator.SetValue("CLASSNAME", "RPG"); narrator.SetValue("DIALOGUE", "Dlg_Mordessa");
            _narrator = world.Create(narrator, Matrix4x4.CreateTranslation(position + new Vector3(128, 0, 50)));
            if (world[_narrator] is { } anchor) { anchor.Core.Flags |= ObjectFlags.LinkInfinite; }
            var camera = new RegistryNode("stage56_camera", ""); camera.SetValue("CLASSNAME", "Ext_Model"); camera.SetValue("TARGETNAME", "stage56_camera");
            _camera = world.Create(camera, Matrix4x4.CreateTranslation(position + new Vector3(6000, 0, 100)));
        }

        public void Step()
        {
            switch (_world.Tick - _begin)
            {
                case 0:
                    _world.Send(_owner, new ObjectMessage(GameMessages.AddCoins, 7));
                    _world.Send(_owner, new ObjectMessage(310, 42, Data: "dm04:3"));
                    _world.Send(_speaker, new ObjectMessage(GameMessages.CharacterSound, 100));
                    break;
                case 3: _world.Send(_speaker, new ObjectMessage(GameMessages.CharacterSound, 101)); break;
                case 1: _world.Send(_narrator, new ObjectMessage(GameMessages.CharacterSound, 100)); break;
                case 4: _world.Send(_narrator, new ObjectMessage(GameMessages.CharacterSound, 101)); break;
                case 5: _world.Send(_owner, new ObjectMessage(GameMessages.CutsceneCamera, _camera)); break;
                case 7:
                    if (_world[ServerWorld.GameObjectIndex] is GameObject game) { game.StartCutscene("stage56_camera", 0.8f, 0); }
                    break;
                case 9: _world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.Fade, 500)); break;
                case 18: _world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.Fade, -500)); break;
            }
        }

        public string? Failure => _world[_owner] is not CharacterObject owner ? "Нет владельца HUD."
            : owner.State.HudCoins != _coins + 7 ? "HUD не отразил начисление монет."
            : owner.State.PickupParameter != 42 || owner.State.PickupLine != 3 ? "HUD потерял параметры текста подбора."
            : owner.State.CutsceneTarget != 0 ? "Камера HUD-сценария не освободилась."
            : _world[_narrator] is not DialogueObject narrator || narrator.State.SubtitleLine != 101
                || narrator.State.SubtitleTick != _begin + 4 ? "RPG потерял продолжение сценарной реплики."
            : _world[ServerWorld.GameObjectIndex] is GameObject game && game.State.Color(_world.Tick) != 0 ? "Fade-in HUD-сценария не завершился." : null;
    }

    /// <summary>Настоящий CSD_01 с исходным Master, камерами и продолжениями реплик, без кампании этапа 6.</summary>
    private sealed class CutsceneCheck
    {
        private readonly ServerWorld _world;
        private readonly int _begin;
        private readonly int _actor;
        private readonly HashSet<int> _lines = [];
        private Vector3 _firstCamera;
        private bool _cameraSeen;
        private bool _moved;
        public const int RequiredTicks = 1280;

        public CutsceneCheck(ServerWorld world, string name)
        {
            _world = world; _begin = world.Tick;
            if (world[ServerWorld.GameObjectIndex] is not GameObject || world.FindRandom(name) is null)
            { throw new InvalidOperationException("Не найдена камера ролика " + name); }
            world.Post(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.DiagnosticCutscene, Data: new CutsceneRequest(name, StartObject: "Master")));
            _actor = world.FindRandom("MordAnim")?.Index ?? 0;
            _firstCamera = CameraPosition();
        }

        private Vector3 CameraPosition()
        {
            var player = _world.Players.FirstOrDefault(static p => p is { Object: > 0 });
            var matrix = new System.Runtime.CompilerServices.StrongBox<Matrix4x4>();
            _world.Send(player?.Object ?? 0, new ObjectMessage(ObjectMessages.GetWorldMatrix, Data: matrix));
            return matrix.Value.Translation;
        }

        public void Step()
        {
            if (!_cameraSeen) { _firstCamera = CameraPosition(); _cameraSeen = true; }
            if (_world[_actor] is CharacterObject actor && actor.State.SubtitleLine >= 0) { _lines.Add(actor.State.SubtitleLine); }
            if (_world.Tick - _begin < 1200 && Vector3.DistanceSquared(_firstCamera, CameraPosition()) > 1) { _moved = true; }
        }

        public string? Failure => !_moved ? "Камера CSD_01 не двигалась."
            : !_lines.IsSupersetOf([100, 101, 102, 105, 112]) ? "Не прошли продолжения CSD_01: " + string.Join(",", _lines.Order())
            : _world.Players.Any(p => p is not null && p.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraTarget) != 0) ? "Камера не освободилась в конце ролика."
            : _world[ServerWorld.GameObjectIndex] is GameObject game && game.State.Color(_world.Tick) != 0xFF000000 ? "Ролик не завершился затемнением." : null;
    }
}
