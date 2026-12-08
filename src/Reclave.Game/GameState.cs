using Reclave.Engine;
using Reclave.Protocol;

namespace Reclave.Game;

public sealed record CutsceneRequest(string Target, float Seconds = 63, float FadeSeconds = 2, int Client = -1, string StartObject = "", bool Scripted = false);

/// <summary>Общее затемнение игры: часы сервера сохраняют паузу и вход позднего клиента.</summary>
[Replicated]
public partial record struct GameState
{
    public uint FadeFrom;
    public uint FadeTo;
    public int FadeStart;
    public int FadeMilliseconds;
    public int CoinLimit;
    public byte GameMode;
    public bool TimeLeap;

    public readonly uint Color(double tick)
    {
        var amount = FadeMilliseconds <= 0 ? 1 : Math.Clamp((tick - FadeStart) * 50 / FadeMilliseconds, 0, 1);
        uint result = 0;
        for (var shift = 0; shift < 32; shift += 8)
        {
            var from = (FadeFrom >> shift) & 255;
            var to = (FadeTo >> shift) & 255;
            result |= (uint)(from + ((double)to - from) * amount) << shift;
        }
        return result;
    }
}
