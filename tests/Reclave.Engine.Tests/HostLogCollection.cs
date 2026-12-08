using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV3 №187: тесты, меняющие глобальную консоль и состояние HostLog,
/// выполняются строго последовательно и не параллельно с остальными.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class HostLogCollection
{
    public const string Name = "HostLog";
}
