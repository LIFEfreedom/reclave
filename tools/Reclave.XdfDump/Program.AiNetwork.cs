using System.Diagnostics;
using System.Net;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Game.Client;
using Reclave.Protocol;
using Reclave.Transport;
using Reclave.Transport.LiteNetLib;

namespace Reclave.XdfDump;

internal static partial class Program
{
    /// <summary>Зеркала исходного сценария: очередь и два отдельных UDP-процесса, сверка каждого такта.</summary>
    private sealed class BossMirrors : IDisposable
    {
        private readonly ServerWorld _world;
        private readonly ServerNetwork _network;
        private readonly ServerSession _host;
        private readonly LiteNetLibListener _udp;
        private readonly IConnection[] _reserved;
        private readonly List<Joined> _children = [];
        private readonly Dictionary<(int Client, int World, int Update), UpdateDigestRecord> _written = [];
        private readonly Dictionary<int, int> _matched = [];
        private readonly HostReports _reported = new();
        private readonly string _sbz1;
        private int _loaded = -1;
        private string? _failure;

        public BossMirrors(ServerWorld world, string sbz1)
        {
            _world = world; _sbz1 = sbz1;
            _network = new ServerNetwork(world, new ServerNetworkOptions
            { Schema = Schema, Interest = InterestMode.All, LoadingWait = NetPatience, HelloWait = TimeSpan.FromHours(1) });
            _network.UpdateWritten = record => _written[(record.Client, record.World, record.Update)] = record;
            var loopback = new LoopbackListener(); _network.AddListener(loopback, trusted: true);
            _udp = new LiteNetLibListener(0, IPAddress.Loopback); _network.AddListener(_udp);
            // Сценарии используют клиентов 0/1. Резервируем номера соединениями без Hello,
            // чтобы подключение наблюдателя не заменило запись сценарного игрока.
            _reserved = [loopback.Connect(), loopback.Connect()]; _network.ReceiveAll();
            var classes = new ClientClassRegistry(); GameClientClasses.Register(classes);
            var client = new ClientWorld(classes, world.Files);
            _host = new ServerSession(loopback.Connect(), client, new ClientSessionOptions { Build = "xdfdump", Schema = Schema });
            client.UpdateApplied = record => _failure ??= Match(_written, _matched, record with { Client = _host.ClientId }, _reported);
            _host.Start();
        }

        public void BeforeTick()
        {
            if (_loaded == _world.WorldNumber) { return; }
            Pump(() => _host.State == SessionState.InGame && _host.World.WorldNumber == _world.WorldNumber);
            if (_children.Count == 0)
            {
                // Последовательный вход сохраняет порядок создания и случайность сценария при повторе.
                for (var index = 0; index < 2; index++)
                {
                    var child = Joined.Start(["net-join", _sbz1, $"127.0.0.1:{_udp.Port}", "--name", "boss" + index]);
                    _children.Add(child); Pump(() => child.InGame(_world.WorldNumber));
                }
            }
            Pump(() => _children.All(child => child.InGame(_world.WorldNumber)));
            _loaded = _world.WorldNumber;
        }

        public void AfterTick() => Pump(() => _host.World.ServerTick == _world.Tick
            && _children.All(child => child.LastTick >= _world.Tick));

        private void Pump(Func<bool> done)
        {
            var watch = Stopwatch.StartNew();
            do
            {
                _network.ReceiveAll();
                // Убираем запись наблюдателя после Hello, до ClientEntered: лишнее тело
                // расходовало случайность выбора старта и меняло сценарий Zurana.
                foreach (var session in _network.Sessions.Where(session => session.Id >= 2))
                {
                    if (session.Player is { } player && _world.PlayerOf(session.Id) == player)
                    {
                        _world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientLeft, session.Id));
                        _world.RemovePlayer(player);
                    }
                }
                _network.SendUpdates(); _host.ReceiveAll(new LocalClock());
                foreach (var child in _children)
                {
                    while (child.Lines.TryDequeue(out var line)) { _failure ??= child.Take(line, _written, _matched); }
                    Require(!child.Exited, $"boss network: {child.Name} quit: {child.Reason}");
                }
                Require(_failure is null, "boss network: " + _failure);
                Require(_host.State != SessionState.Closed, "boss network: " + _host.CloseReason);
                Require(watch.Elapsed < NetPatience, $"boss network: timed out {_world.WorldName}/{_world.Tick}");
                if (!done()) { Thread.Yield(); }
            } while (!done());
        }

        public void Complete()
        {
            AfterTick();
            Require(_written.Count == _matched.Values.Sum(), $"boss network: {_written.Count} sent, {_matched.Values.Sum()} applied");
            Console.WriteLine($"boss network: {_world.WorldName}, {_written.Count} сводок совпало; очередь + 2 UDP-процесса");
        }

        public void Dispose()
        {
            _network.Shutdown("The check is over.");
            foreach (var child in _children) { child.Finish(); }
            _host.Dispose(); foreach (var connection in _reserved) { connection.Dispose(); }
            _network.Dispose();
        }
    }

    private static void CheckBossParity(List<byte[]> online, List<byte[]> offline, string name)
    {
        Require(online.Count == offline.Count, name + ": сеть изменила длину сценария");
        for (var tick = 0; tick < online.Count; tick++)
        { Require(online[tick].AsSpan().SequenceEqual(offline[tick]), $"{name}/{tick}: сеть изменила снимок сервера"); }
        Console.WriteLine($"{name}: сеть/без сети, {online.Count} снимков совпало");
    }
}
