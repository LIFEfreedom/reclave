namespace Reclave.Protocol;

/// <summary>
/// Steps of a session, the same on both sides (docs/architecture.md §Протокол; the original's
/// client states 0–3 and the server's loading steps, analysis/engine/network.md §Загрузка мира). A
/// world change sends every session back to <see cref="Loading"/>.
/// </summary>
public enum SessionState
{
    /// <summary>Hello sent (client) or awaited (server).</summary>
    Connecting,

    /// <summary>World, resources and the full object snapshot are on their way.</summary>
    Loading,

    /// <summary>Precache sent; the client loads resources and answers Loaded.</summary>
    Precaching,

    /// <summary>EnterGame sent: updates every tick.</summary>
    InGame,

    Closed,
}
