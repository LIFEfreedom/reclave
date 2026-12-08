using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV2 I10: тесты на реальных сокетах делят loopback-интерфейс и настенные часы,
/// поэтому выполняются строго последовательно и не параллельно с остальными.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class UdpCollection
{
    public const string Name = "Udp";
}
