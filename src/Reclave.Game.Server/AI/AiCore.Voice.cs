using System.Numerics;
using Reclave.Engine;
using Reclave.Game;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    private int _idleVoice = -1;
    private bool _seenVoice, _seenFarVoice, _battleVoice, _noiseVoice;
    private int _tauntAnimation = -1;
    private bool Speak(int line, int ticks)
    {
        if (ScriptBusy && (Config.UseFlags & AiUseFlags.ScriptMute) != 0 || !Devices.PlaySound(line, ticks + 1)) { return false; }
        if (World.IsSimulating)
        {
            World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterSound, line, Sender: Owner.Index));
            Devices.ConsumeSound();
        }
        return true;
    }
    private void IdleVoice()
    {
        var minimum = Config.Number("AI_MIN_IDLE_SOUND_INTERVAL", 5) * 20;
        var maximum = Config.Number("AI_MAX_IDLE_SOUND_INTERVAL", 50) * 20;
        if (_idleVoice < 0 || _idleVoice > maximum)
        {
            _idleVoice = (int)(minimum + World.RandomFraction("AiCore.IdleVoice.1", Owner.Index) * (maximum - minimum));
            return;
        }
        if (!Devices.SoundFree) { return; }
        if (_idleVoice > 0) { _idleVoice--; return; }
        Speak(60, 100);
        _idleVoice = (int)(minimum + World.RandomFraction("AiCore.IdleVoice.1", Owner.Index) * (maximum - minimum));
    }
    private void SeenVoice(CharacterObject enemy)
    {
        var own = World.Physics.Bounds(Owner.Index); var other = World.Physics.Bounds(enemy.Index);
        var near = AiPerception.DistanceSquared(Position, Knowledge.Position(enemy))
            < Math.Pow(4 * (own.Max.X - own.Min.X + other.Max.X - other.Min.X), 2);
        if (!_seenVoice && near) { Speak(66, 20); _seenFarVoice = true; }
        _seenVoice = true;
        if (!_seenFarVoice) { _seenFarVoice = Speak(62, 50); }
    }
    private void BattleVoice(CharacterObject enemy)
    {
        // GC:1007B647–1007B6B7: реплика при преследовании дальней видимой цели.
        if (!_battleVoice && Tick % 20 == 0 && AiPerception.DistanceSquared(Position, Knowledge.Position(enemy)) > 90000
            && Knowledge.Los(enemy) && Devices.SoundFree)
        { Speak(63, 50); _battleVoice = true; }
    }
    private void Taunt(CharacterObject enemy)
    {
        // GC:100A56D0: жест удерживается независимо от устройства звука; ранение прерывает его.
        if (_tauntAnimation < 0)
        {
            if (!Devices.AnimationFree || _injured) { ShieldBlock(enemy); }
            else
            {
                var fear = World.RandomFraction("AiCore.Taunt.1", Owner.Index) < .5 && Vector3.DistanceSquared(Position, Knowledge.Position(enemy)) > 16384;
                var melee = Weapon?.Class == 1;
                var choice = World.RandomFraction("AiCore.Taunt.2", Owner.Index);
                _tauntAnimation = fear ? (melee ? 254 : 252) + (choice < .5 ? 0 : 1)
                    : (melee ? 249 : 246) + (choice < 1f / 3 ? 0 : choice < 2f / 3 ? 1 : 2);
                Devices.PlayAnimation(_tauntAnimation, fear ? 60 : 20);
                Speak(fear ? 65 : 64, fear ? 60 : 20);
            }
        }
        LookAt(Knowledge.Eye(enemy)); Devices.Move(Vector3.Zero);
        if (Devices.AnimationFree || _injured)
        {
            var animation = Devices.Animation ?? _tauntAnimation;
            Devices.ResetAnimation();
            if (animation >= 0 && Owner.Core.Anim2 == animation) { Owner.AiStopAnimation(); }
            _tauntAnimation = -1;
        }
    }
}
