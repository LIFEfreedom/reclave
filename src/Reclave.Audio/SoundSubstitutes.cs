using System.Collections.Frozen;
using System.Collections.Immutable;
using Reclave.Formats.Sounds;

namespace Reclave.Audio;

/// <summary>Why a sound name without an SFX has a stand-in (analysis/gameplay/sounds.md §Замены имён без SFX).</summary>
public enum SoundSubstituteReason
{
    /// <summary>A data error (rule Р15): the name is misspelt or old and the intended SFX is evident.</summary>
    DataError,

    /// <summary>trigger_teleport's hard-coded TELEPORT1/2/3 (variant В of archive issue #28).</summary>
    Teleport,

    /// <summary>Casts, spawns and loops of spells and projectiles (variant В).</summary>
    Spell,

    /// <summary>AI barks and character voices (variant В).</summary>
    Voice,

    /// <summary>Audible level sounds: TIMEDSOUND, SOUND0 (variant В).</summary>
    Level,
}

/// <summary>
/// A stand-in for a sound name that has no SFX: <paramref name="Target"/> plays, or
/// <paramref name="LoopTarget"/> when the name starts an object's loop and the two kinds differ.
/// </summary>
public readonly record struct SoundSubstitute(string Name, string Target, string? LoopTarget, SoundSubstituteReason Reason);

/// <summary>
/// Stand-ins for sound names that find no SFX in Waves_*.xwc (archive issue #28, owner's decision of
/// 2026-11-12, variant В): the original plays nothing for them. A name with its own SFX always plays
/// that SFX; a name in this table plays an SFX the game itself uses for the same action; any other name
/// stays silent, as in the original. Every target was picked from the data, not by ear — the reasons
/// and the names left silent are in analysis/gameplay/sounds.md §Замены имён без SFX.
/// </summary>
public static class SoundSubstitutes
{
    /// <summary>The whole table, in the order of the document.</summary>
    public static ImmutableArray<SoundSubstitute> All { get; } =
    [
        // Р15: misspelt or old names whose intended SFX the data shows.
        new("0, door_ri03op", "door_ri03op", null, SoundSubstituteReason.DataError),
        new("W", "door_ri03cl", null, SoundSubstituteReason.DataError),
        new("door_rwd3cl", "door_wd03cl", null, SoundSubstituteReason.DataError),
        new("door_deep0", "door_deep02a", null, SoundSubstituteReason.DataError),
        new("door_switch19", "door_switch19a", null, SoundSubstituteReason.DataError),
        new("forc_mord11", "Forc_mord11a", null, SoundSubstituteReason.DataError),
        new("EQ_MISC", "eq_misc2", null, SoundSubstituteReason.DataError),
        new("IMP_GRND01", "imp_grnd01a", null, SoundSubstituteReason.DataError),
        new("WRA_ATKSML", "wra_atksml01", null, SoundSubstituteReason.DataError),
        new("wol_atkmed02", "wol_atkmed01", null, SoundSubstituteReason.DataError),
        new("rockbrkbig07c", "rock_brkbig07c", null, SoundSubstituteReason.DataError),
        new("rockslide07", "rock_slide07a", null, SoundSubstituteReason.DataError),
        new("woodbrk04c", "wd_brk04c", null, SoundSubstituteReason.DataError),
        new("woodcreak02a", "wd_creak02a", null, SoundSubstituteReason.DataError),
        new("bw_tighten02", "cbw_tighten01", null, SoundSubstituteReason.DataError),

        // Teleport: what the levels' own teleport scripts play.
        new("TELEPORT1", "Forc_Ether02", null, SoundSubstituteReason.Teleport),
        new("TELEPORT2", "Forc_Ether03", null, SoundSubstituteReason.Teleport),
        new("TELEPORT3", "Forc_Ether01b", null, SoundSubstituteReason.Teleport),

        // Spells: the staves' sounds of the same element and role.
        new("firebolt1", "Stave_Fire01", "Stave_Fire02", SoundSubstituteReason.Spell),
        new("firebolt3", "dem_expl19c", null, SoundSubstituteReason.Spell),
        new("Rocket2", "Stave_Fire02c", null, SoundSubstituteReason.Spell),
        new("Rocket3", "dem_expl19c", null, SoundSubstituteReason.Spell),
        new("Zapp1", "Stave_Light01", null, SoundSubstituteReason.Spell),
        new("Zapp2", "Stave_Light03", null, SoundSubstituteReason.Spell),
        new("firewall0", "Stave_Fire04", null, SoundSubstituteReason.Spell),
        new("firewall1", "Stave_Fire07", null, SoundSubstituteReason.Spell),
        new("icerain0", "Stave_Cold04", null, SoundSubstituteReason.Spell),
        new("IceRain1", "Stave_Cold07", null, SoundSubstituteReason.Spell),

        // Voices: the same speaker's (or the same voice actor's) lines.
        new("ale_aidete", "kni_aidete", null, SoundSubstituteReason.Voice),
        new("ale_aispot", "kni_aispot", null, SoundSubstituteReason.Voice),
        new("ale_aichar", "kni_aichar", null, SoundSubstituteReason.Voice),
        new("ale_aisurp", "kni_aisurp", null, SoundSubstituteReason.Voice),
        new("anc_aichar", "anc_aispot", null, SoundSubstituteReason.Voice),
        new("mar_aichar", "m2_atkmed01", null, SoundSubstituteReason.Voice),
        new("mor_aichar", "f7_atkmed01", null, SoundSubstituteReason.Voice),
        new("zal_atkmed01", "zal_atksml01", null, SoundSubstituteReason.Voice),
        new("assa_atkmed01", "f3_atkmed01", null, SoundSubstituteReason.Voice),
        new("sorc_death", "f5_death", null, SoundSubstituteReason.Voice),
        new("femalepain0", "f6_painsml", null, SoundSubstituteReason.Voice),
        new("femalepain1", "f6_painmed", null, SoundSubstituteReason.Voice),
        new("femalepain2", "f6_painmed", null, SoundSubstituteReason.Voice),

        // Level sounds: what the same object or its twin level plays.
        new("gateclonk", "door_mt03opcl", null, SoundSubstituteReason.Level),
        new("gateloop", "door_mt03mv2", null, SoundSubstituteReason.Level),
        new("war_wosh01a", "Forc_Wind02", null, SoundSubstituteReason.Level),
        new("war_wosh01b", "Forc_Wind03", null, SoundSubstituteReason.Level),
        new("war_wosh01c", "Forc_Wind04", null, SoundSubstituteReason.Level),
        new("amb_under01d", "lop_wind01d", null, SoundSubstituteReason.Level),
        new("dembig1", "dem_expl01a", null, SoundSubstituteReason.Level),
        new("woodbreak02", "wd_brk02a", null, SoundSubstituteReason.Level),
    ];

    private static readonly FrozenDictionary<string, SoundSubstitute> ByName =
        All.ToFrozenDictionary(substitute => substitute.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The stand-in's name for a sound name (what follows <c>SND:</c>), or null; allocates nothing.</summary>
    public static string? TargetOf(ReadOnlySpan<char> name, bool loop = false) =>
        ByName.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name.Trim(), out var substitute)
            ? (loop ? substitute.LoopTarget ?? substitute.Target : substitute.Target)
            : null;

    /// <summary>
    /// The SFX a sound name plays: its own, else its stand-in's (the loop one for an object's loop),
    /// else null — silence.
    /// </summary>
    public static (WaveContainer Container, SoundDescription Sound)? Find(SoundCatalog catalog, ReadOnlySpan<char> name, bool loop = false) =>
        catalog.Find(name) ?? (TargetOf(name, loop) is { } target ? catalog.Find(target) : null);
}
