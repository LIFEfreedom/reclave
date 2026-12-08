using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

/// <summary>GC10028EC0: четыре контроллера открывают пользовательский портал по OR.</summary>
public sealed class UserPortalObject : ServerObject
{
    private readonly ushort[] _controllers = new ushort[4];
    private readonly byte[] _states = new byte[4];
    private int _count;

    public UserPortalObject()
    {
        Core.Flags |= ObjectFlags.FirstPass;
        Core.Anim0 = -1;
        Core.Anim1 = short.MaxValue;
        Core.Anim2 = 1;
    }

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            case "USERPORTAL": Core.Anim0 = (short)KeyFlags.Number(node.Value); return true;
            case "PORTALSTATE": Core.Anim2 = (short)KeyFlags.Number(node.Value); return true;
            case "PORTALCLOSEDISTANCE": Core.Anim1 = (short)ObjectPlacement.ParseFloat(node.Value); return true;
            default: return base.OnEvalKey(key, node);
        }
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code is not (ObjectMessages.Impulse or GameMessages.PortalState or GameMessages.PortalController))
            return base.OnMessage(message);

        if (message.Code == GameMessages.PortalController && _count < _controllers.Length)
        {
            _controllers[_count] = (ushort)message.Sender;
            _states[_count++] = (byte)message.Param0;
        }

        var state = 0;
        for (var i = 0; i < _count; i++)
        {
            if (_controllers[i] == (ushort)message.Sender) _states[i] = (byte)(message.Param0 & 1);
            state |= _states[i];
        }
        Core.Anim2 = (short)(_count == 0 ? message.Param0 & 1 : state);
        return 1;
    }
}
