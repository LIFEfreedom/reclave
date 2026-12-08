namespace Reclave.Audio;

/// <summary>What the host's options give the sound: effects and music volumes, 3D sound on or off.</summary>
/// <param name="Effects">SND_VOLUMESFX: the effects' volume.</param>
/// <param name="Music">SND_VOLUMEMUSIC: the music volume.</param>
/// <param name="Sound3D">SND_USE3D: whether positioned voices bend with the listener.</param>
public sealed record SoundLevels(float Effects, float Music, bool Sound3D);
