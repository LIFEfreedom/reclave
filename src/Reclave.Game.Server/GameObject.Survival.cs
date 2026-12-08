using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Surfaces;

namespace Reclave.Game.Server;

public sealed partial class GameObject
{
    public int CampaignEnemyKills { get; private set; }
    public int SurvivalWave { get; private set; }
    public int SurvivalSpawned { get; private set; }
    public int SurvivalDefeated => SurvivalSpawned - _survivalEnemies.Count;
    private readonly List<ObjectReference> _survivalEnemies = [];
    private readonly Queue<string> _survivalPending = [];
    private bool IsSurvival => _mission?.GetValue("TYPE")?.Equals("survival", StringComparison.OrdinalIgnoreCase) == true;
    private bool MissionFlag(string key) => KeyFlags.Number(_mission?.GetValue(key) ?? "0") != 0;

    private void SetSurvivalWaves(string? value) => SurvivalWaves = (value ?? "").Split([';', ','],
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private void ResetChallengeCounters()
    {
        CampaignEnemyKills = SurvivalWave = SurvivalSpawned = 0;
        _survivalEnemies.Clear(); _survivalPending.Clear();
    }

    // GC10044025/100437E5: следующая волна только после гибели всех объектов предыдущей.
    private void RefreshSurvival()
    {
        if (CampaignPhase != 2 || !IsSurvival) { return; }
        var changed = _survivalEnemies.RemoveAll(reference => World.Resolve(reference) is var index
            && (index < 0 || World.Send(index, new ObjectMessage(GameMessages.IsDead)) != 0)) > 0;
        if (_survivalEnemies.Count == 0 && _survivalPending.Count == 0)
        {
            if (SurvivalWave >= SurvivalWaves.Count)
            { World.Send(Index, new ObjectMessage(0x128, 1)); return; }
            foreach (var enemy in SurvivalWaves[SurvivalWave++].Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!World.Classes.Contains(enemy) && World.Templates.Find(enemy) is null)
                {
                    // Р15: постоянная ошибка данных должна завершить миссию, а не бесконечно повторять выпуск.
                    World.Log?.Invoke($"(GameCampaign::Survival) Нет класса/шаблона '{enemy}', мир={World.WorldName}, волна={SurvivalWave}.");
                    World.Send(Index, new ObjectMessage(0x128, -1,
                        Data: $"§LREMAKE_SURVIVALNOENEMY§p0{enemy}§p1{SurvivalWave}§pq")); return;
                }
                _survivalPending.Enqueue(enemy);
            }
            changed = true;
        }
        if (_survivalPending.Count > 0)
        {
            // Coop (ReviewV2 G8): waves key off the living party's centroid, never the first slot.
            // A lone player behaves exactly as before.
            var anchors = _records.Values.Select(record => World[record.Object]).OfType<CharacterObject>()
                .Where(person => !person.IsDead).Select(person => World.WorldMatrix(person.Index).Translation).ToList();
            var position = anchors.Count == 0 ? Vector3.Zero
                : anchors.Aggregate(Vector3.Zero, static (sum, at) => sum + at) / anchors.Count;
            // GC100AA850 выбирает точный класс: Info_Intermission в этот список не входит.
            var starts = World.Objects.Where(o => !o.IsDestroyed && o.ClassName.Equals("Info_Player_Start", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(o => o.Core.Data0 == 1 ? 2 : o.Core.Data0 == 0 ? 1 : 0)
                .ThenByDescending(o => DistanceSquared(World.WorldMatrix(o.Index).Translation, position)).Take(30).ToList();
            foreach (var start in starts)
            {
                var at = World.WorldMatrix(start.Index);
                at.Translation += Vector3.UnitZ;
                if (!StartFree(at)) { continue; }
                var index = World.Create(_survivalPending.Peek(), at);
                if (index <= 0) { continue; }
                _survivalPending.Dequeue();
                World.Send(index, new ObjectMessage(GameMessages.AiImpulse, 98));
                World.Send(index, new ObjectMessage(GameMessages.AiImpulse, 42, 16000, Data: "16000"));
                _survivalEnemies.Add(World.Reference(index)); SurvivalSpawned++; changed = true;
                if (_survivalPending.Count == 0) { break; }
            }
            // Р15: оригинал зацикливается при занятых точках/ошибке шаблона. Остаток ждёт следующего такта.
        }
        if (changed) { PublishCampaign(); }
    }

    /// <summary>No character stands in a box 13 × 13 × 32 above the place (the starts of survival waves and of TeamDM, 10055C70).</summary>
    internal bool StartFree(in Matrix4x4 at, int exclude = -1)
    {
        var state = PhysicsState.Default;
        state.SetPrimitive(PrimitiveType.Box, new Vector3(13, 13, 32), new Vector3(0, 0, 32));
        state.Flags = PhysicsFlags.Offset | PhysicsFlags.Rotation;
        state.MediumMask |= MediumFlags.PlayerSolid;
        state.Collision = state.Intersection = CollisionFlags.Character;
        if (exclude > 0) { state.ExcludeObject = (short)exclude; }
        var selection = World.Physics.PushEmptySelection();
        try
        {
            World.Physics.SelectIntersecting(selection, at, state);
            return World.Physics.GetSelection(selection).Count == 0;
        }
        finally { World.Physics.PopSelection(); }
    }

    private static float DistanceSquared(Vector3 a, Vector3 b)
    {
        var x = (double)a.X - b.X; var y = (double)a.Y - b.Y; var z = (double)a.Z - b.Z;
        return (float)(x * x + y * y + z * z);
    }
}
