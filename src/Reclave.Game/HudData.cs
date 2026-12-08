using Reclave.Engine;
using Reclave.Protocol;

namespace Reclave.Game;

[WireFormat]
public static class HudData
{
    public const ushort Backdrop = 0x4000;
    public const ushort Highlight = 0x8000;
    public static uint Item(int surface, int quantity, bool backdrop = false, bool highlight = false) =>
        (uint)(surface & 0x3FFF) | (backdrop ? Backdrop : 0u) | (highlight ? Highlight : 0u)
        | ((uint)(quantity < 0 ? ushort.MaxValue : Math.Clamp(quantity, 0, ushort.MaxValue - 1)) << 16);
    public static int Surface(uint item) => (int)(item & 0x3FFF);
    public static int Quantity(uint item) => (item >> 16) == ushort.MaxValue ? -1 : (int)(item >> 16);
    public static string SurfaceName(MapResources resources, int surface) => ResourceNames.Rest(resources.NameOf(surface));

    public static byte[] DamageEvent(int tick, int amount, System.Numerics.Vector3 point, bool player)
    {
        var writer = new NetWriter(22);
        writer.WriteByte(0x56); writer.WriteInt32(tick); writer.WriteInt32(amount); writer.WriteVector3(point);
        writer.WriteByte(player ? (byte)1 : (byte)0);
        return writer.Buffer;
    }
}
