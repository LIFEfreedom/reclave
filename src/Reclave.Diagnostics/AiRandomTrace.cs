using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Reclave.Diagnostics;

/// <summary>Локальный общий поток по месту: дополнительные выборки другого правила не сдвигают пару.</summary>
internal sealed class AiRandomTrace(uint seed, string world)
{
    internal static readonly IReadOnlyDictionary<string, string> Sites = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["1007FD0B"] = "AiCore.Survive.2", ["1007FD2E"] = "AiCore.Survive.3",
        ["1007FE60"] = "AiCore.Survive.4", ["1007FF3E"] = "AiCore.Survive.5",
        ["1007FF85"] = "AiCore.Survive.6", ["1007FFCB"] = "AiCore.Survive.7",
        ["10080060"] = "AiCore.Survive.8", ["100800B0"] = "AiCore.Survive.9",
        ["1008010D"] = "AiCore.Survive.10", ["1007F37C"] = "AiCore.Wander.1",
        ["1007F3BD"] = "AiCore.Wander.2", ["1007F595"] = "AiCore.Wander.3",
        ["1009CA6B"] = "AiCombatRules.Choose",
        ["1007B0D0"] = "AiCore.Engage.7", ["1007B14D"] = "AiCore.Engage.9",
        ["1007B231"] = "AiCore.Engage.8",
        ["1007B186"] = "AiCore.Engage.10", ["1007B03E"] = "AiCore.Engage.10",
        ["1007AF6D"] = "AiCore.Engage.Expired",
        ["1007AF1B"] = "AiCore.Engage.Injured",
        ["1007B3DC"] = "AiCore.Engage.5", ["1007B563"] = "AiCore.Engage.5",
        ["1007B40B"] = "AiCore.Engage.6", ["1007B592"] = "AiCore.Engage.6",
        ["100A5038"] = "AiCore.Pursue.1", ["100A52CC"] = "AiCore.Pursue.2",
        ["100A525E"] = "AiCore.Pursue.3",
        ["100AB88E"] = "AiCore.Charge.1", ["100ABABD"] = "AiCore.Charge.2",
        ["100ABDB6"] = "AiCore.Charge.3", ["100ABE61"] = "AiCore.Charge.4",
        ["100A468E"] = "AiCore.FreeCombatPoint.1",
        ["100931B6"] = "AiWeapon.Rating.1",
        ["10075884"] = "AiCore.WraithIdle.1",
        ["100755F7"] = "AiCore.WraithAreaPoint", ["10075835"] = "AiCore.WraithAreaPoint",
        ["100A5FC0"] = "AiCore.Dodge.Attack", ["100A6064"] = "AiCore.Dodge.1",
        ["100A60DC"] = "AiCore.Dodge.2", ["100A6149"] = "AiCore.Dodge.3",
        ["100AA405"] = "AiCore.Bypass.2", ["100AA441"] = "AiCore.Bypass.1", ["100AA6AD"] = "AiCore.Bypass.4",
        ["1007AC9C"] = "AiCore.Engage.4", ["1007AD46"] = "AiCore.Engage.1",
        ["1007AD9B"] = "AiCore.Engage.2",
        ["100AA9EC"] = "AiCore.Evade.1", ["100AB593"] = "AiCore.Evade.2",
        ["1009D9CD"] = "AiCore.WantsCautiousApproach.1",
        ["10150416"] = "Character.DeathAnimation",
        ["100C49A8"] = "Rpg.MeleeAttack",
        ["100A627D"] = "AiCore.Wait.Taunt",
        ["100A9D2F"] = "AiCore.Spawn.1",
        ["100A8F4B"] = "AiKnowledge.Sight.1", ["100A2AF3"] = "AiKnowledge.Hearing.1",
        ["1007FD8C"] = "AiCore.SmoothLook.1",
        ["1007FDB3"] = "AiCore.SmoothLook.3",
        ["1007FDDA"] = "AiCore.SmoothLook.2",
        ["10085EBF"] = "AiCore.WraithRandomPoint.1",
        ["10085EE6"] = "AiCore.WraithRandomPoint.2",
        ["10085F0D"] = "AiCore.WraithRandomPoint.3",
        ["1008C9D3"] = "AiCore.IdleVoice.1",
        ["1008CA2E"] = "AiCore.IdleVoice.1",
        ["10095A51"] = "AiWeapon.Aim.1",
        ["10095A7A"] = "AiWeapon.Aim.1",
        ["10095BC0"] = "AiWeapon.Aim.1",
        ["10095D08"] = "AiWeapon.Aim.1",
        ["10095D28"] = "AiWeapon.Aim.1",
        ["10095D58"] = "AiWeapon.Aim.1",
        ["10095D75"] = "AiWeapon.Aim.1",
        ["10095D8C"] = "AiWeapon.Aim.1",
        ["1009CBFB"] = "AiCore.CanAttack.4",
        ["1009CCD6"] = "AiCore.CanAttack.1",
        ["1009CD06"] = "AiCore.CanAttack.2",
        ["1009CDE6"] = "AiPersonality.Patience",
        ["1009D06F"] = "AiCore.Engage.3",
        ["1009D0ED"] = "AiCore.Engage.3",
        ["1009D126"] = "AiCore.CanAttack.1",
        ["1009D156"] = "AiCore.CanAttack.2",
        ["1009D1B6"] = "AiPersonality.Patience",
        ["1009D2F6"] = "AiCore.CanAttack.1",
        ["1009D326"] = "AiCore.CanAttack.2",
        ["1009D396"] = "AiPersonality.Patience",
        ["1009D556"] = "AiCore.CanAttack.1",
        ["1009D586"] = "AiCore.CanAttack.2",
        ["1009D5E6"] = "AiPersonality.Patience",
        ["1009D83F"] = "AiCore.Engage.3",
        ["1009D8BD"] = "AiCore.Engage.3",
        ["100A0F81"] = "AiCore.SmoothLook.1",
        ["100A0FA3"] = "AiCore.SmoothLook.3",
        ["100A0FCA"] = "AiCore.SmoothLook.2",
        ["100A6A4E"] = "AiCore.Noise.1",
        ["100A306D"] = "AiCore.TakeAction.1",
        ["100A696A"] = "AiCore.NoiseTurn.1",
        ["100A69A8"] = "AiCore.NoiseTurn.2",
    };
    internal readonly record struct Draw(string Side, int Tick, int Npc, int Number, string Rule, string Site, int Occurrence, int Raw);
    private readonly List<Draw> _draws = [];
    private readonly Dictionary<(string Side, int Npc), int> _numbers = [];
    private readonly Dictionary<(string Side, int Npc, string Rule), int> _occurrences = [];
    private int _tick;
    internal IReadOnlyList<Draw> Draws => _draws;
    public void BeginTick(int tick) { _tick = tick; _draws.Clear(); _numbers.Clear(); _occurrences.Clear(); }
    internal static double Fraction(int raw) => raw * (double)(float)(1d / 32767);
    public double Remake(int npc, string rule, double _) => Fraction(Next("remake", npc, rule, rule));
    public int Original(int npc, string site)
    {
        if (site.Length != 8 || !uint.TryParse(site, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        { throw new InvalidDataException("Неверный адрес rand"); }
        site = site.ToUpperInvariant();
        return Next("original", npc, Sites.GetValueOrDefault(site) ?? "original:" + site, site);
    }
    private int Next(string side, int npc, string rule, string site)
    {
        var key = (side, npc, rule); var occurrence = _occurrences.GetValueOrDefault(key) + 1;
        _occurrences[key] = occurrence;
        var number = _numbers.GetValueOrDefault((side, npc)) + 1; _numbers[(side, npc)] = number;
        var input = FormattableString.Invariant($"{seed}|{world}|{_tick}|{npc}|{rule}|{occurrence}");
        var raw = (int)(BinaryPrimitives.ReadUInt32LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(input))) & 32767);
        _draws.Add(new(side, _tick, npc, number, rule, site, occurrence, raw));
        return raw;
    }
    public void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject(); writer.WriteNumber("seed", seed); writer.WritePropertyName("draws"); writer.WriteStartArray();
        foreach (var draw in _draws)
        {
            writer.WriteStartObject(); writer.WriteString("side", draw.Side); writer.WriteNumber("tick", draw.Tick); writer.WriteNumber("npc", draw.Npc);
            writer.WriteNumber("number", draw.Number); writer.WriteString("rule", draw.Rule); writer.WriteString("site", draw.Site);
            writer.WriteNumber("occurrence", draw.Occurrence); writer.WriteNumber("raw", draw.Raw); writer.WriteNumber("fraction", Fraction(draw.Raw)); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WritePropertyName("counts"); writer.WriteStartArray();
        foreach (var group in _draws.GroupBy(d => (d.Npc, d.Rule)).OrderBy(g => g.Key.Npc).ThenBy(g => g.Key.Rule, StringComparer.Ordinal))
        {
            var original = group.Count(d => d.Side == "original"); var remake = group.Count(d => d.Side == "remake");
            writer.WriteStartObject(); writer.WriteNumber("npc", group.Key.Npc); writer.WriteString("rule", group.Key.Rule);
            writer.WriteBoolean("mapped", Sites.Values.Contains(group.Key.Rule, StringComparer.Ordinal));
            writer.WriteNumber("original", original); writer.WriteNumber("remake", remake);
            writer.WriteNumber("paired", Math.Min(original, remake)); writer.WriteBoolean("countMismatch", original != remake); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteEndObject();
    }
}
