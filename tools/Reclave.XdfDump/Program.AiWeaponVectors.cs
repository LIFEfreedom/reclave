using System.Numerics;
using System.Text.Json;
using Reclave.Game.Server.AI;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int CheckAiWeaponVector(string name, JsonElement input, JsonElement output, string label, Func<double> random)
    {
        float F(string key) => AiFloat(input.GetProperty(key));
        double D(string key) => input.GetProperty(key).GetProperty("v").GetDouble();
        int I(string key) => AiInt(input.GetProperty(key));
        bool B(string key) => AiBool(input, key);
        switch (name)
        {
            case "acc_delta":
                AiNear(AiWeaponRules.AccuracyDelta(I("tick"), F("acc"), I("skill"), D("slot32_m1"), D("slot32_m2"), B("own_timer")), output.GetProperty("st0"), label);
                break;
            case "acc_tick":
                if (!B("core_valid"))
                {
                    AiNear(F("acc_before"), output.GetProperty("acc_after"), label);
                    AiNear(F("aimbonus_acc"), output.GetProperty("aimbonus_after"), label);
                    Require(I("handler20_before") == AiInt(output.GetProperty("handler20_after")), label);
                    Require(I("handler36") == AiInt(output.GetProperty("handler36_after")), label);
                    break;
                }
                var state = AiWeaponRules.AccuracyTick(F("acc_before"), F("aimbonus_acc"), I("handler20_before"), B("handler36"), true,
                    D("delta"), !B("target_moved"), F("aimbonus_key"), B("target_timer"));
                AiNear(state.Accuracy, output.GetProperty("acc_after"), label + "/accuracy");
                AiNear(state.Bonus, output.GetProperty("aimbonus_after"), label + "/bonus");
                Require(state.Counter == AiInt(output.GetProperty("handler20_after")), label + "/counter");
                AiEqual(state.Armed, output.GetProperty("handler36_after"), label + "/armed");
                break;
            case "acc_fire":
                var fire = AiWeaponRules.AccuracyFire(F("acc_before"), 0, B("same_target"), B("has_ammo"));
                AiNear(fire.Accuracy, output.GetProperty("acc_after"), label + "/accuracy");
                Require(fire.Counter == AiInt(output.GetProperty("handler20_after")), label + "/counter");
                Require(AiInt(output.GetProperty("tgt_after")) == 7, label + "/target");
                AiEqual(true, output.GetProperty("flag36"), label + "/armed");
                var aimState = I("cd1824_before"); var flags = I("cd12_before");
                if (B("has_ammo"))
                {
                    var next = (aimState | 0xFF0000) & ~0xFFFF | 7;
                    if (next != aimState) { flags |= 0x40; }
                    aimState = next;
                }
                Require(aimState == AiInt(output.GetProperty("cd1824_after")) && flags == AiInt(output.GetProperty("cd12_after")), label + "/replicated aim");
                break;
            case "blockable":
                Require(AiWeaponRules.BlockRating(B("can_use"), B("own_attack_timer"), B("null_target"), B("is_weapon"), I("damagetype"))
                    == AiInt(output.GetProperty("al")), label); break;
            case "melee":
                Require((F("dist") < F("range_min")) == B("preA") && (F("dist") < F("range_max")) == B("preB"), label + "/bounds");
                Require(AiWeaponRules.MeleeRating(F("dist"), F("range_min"), F("range_max"), I("skill"), B("own_timer"), random)
                    == AiInt(output.GetProperty("rating")), label); break;
            case "bow":
                var eye = AiVector(input.GetProperty("eye")); var aim = AiVector(input.GetProperty("aim"));
                var table = input.GetProperty("elev_table").EnumerateArray().Select(AiFloat).ToArray();
                AiNear(AiWeaponRules.BowPitch(eye, aim, table, I("ammo_kind")), output.GetProperty("pitch_st0"), label + "/pitch");
                var bow = AiWeaponRules.BowAim(eye, aim, table, F("gravity"), F("maxpow"), I("handler_148"), I("ammo_kind"));
                AiNear(bow.Pitch, output.GetProperty("handler_7c"), label + "/aim pitch");
                AiNear(bow.Velocity, output.GetProperty("handler_78"), label + "/velocity");
                AiEqual(bow.Valid, output.GetProperty("aim_ok"), label + "/valid"); break;
            case "aim_spread":
                var box = input.GetProperty("target_box");
                var matrix = AiWeaponRules.AimSpread(AiVector(input.GetProperty("eye")), AiVector(input.GetProperty("aim_pt")),
                    Vector3.UnitY, Vector3.UnitZ, Vector3.Zero,
                    new(AiFloat(input.GetProperty("aim_xy")[0]), AiFloat(input.GetProperty("aim_xy")[1]), 0),
                    new(AiFloat(box[0]), AiFloat(box[1]), AiFloat(box[2])), new(AiFloat(box[3]), AiFloat(box[4]), AiFloat(box[5])),
                    I("skill"), F("acc"), I("hitratio"), D("slot32_m0"), random);
                var rows = output.GetProperty("matrix");
                AiPoint(new(matrix.M11, matrix.M12, matrix.M13), rows[0], label + "/forward");
                AiPoint(new(matrix.M21, matrix.M22, matrix.M23), rows[1], label + "/right");
                AiPoint(new(matrix.M31, matrix.M32, matrix.M33), rows[2], label + "/up");
                AiPoint(matrix.Translation, rows[3], label + "/translation"); break;
            default: throw new InvalidDataException(label + ": неизвестный набор оружия");
        }
        return 0;
    }
}
