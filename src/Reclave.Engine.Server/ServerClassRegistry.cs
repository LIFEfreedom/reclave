namespace Reclave.Engine.Server;

/// <summary>
/// Object classes by name, as the original found CWObject_&lt;name&gt; through MRTC (CLS: resources):
/// registered explicitly, never by reflection (docs/architecture.md §Классы геймплея). A name
/// registered without a factory is a class of the original the remake does not implement yet; its
/// objects are created with the base behaviour, so the object table keeps the original's indices.
/// A name that is neither a class nor a template creates nothing, as in the original (func_door).
/// </summary>
public sealed class ServerClassRegistry
{
    private readonly Dictionary<string, Func<ServerObject>?> _classes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _playable = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<string> Names => _classes.Keys;

    /// <summary>A class the remake implements; replaces an earlier registration of the name.</summary>
    public void Register(string name, Func<ServerObject> factory) => _classes[name] = factory;

    /// <summary>A class of the original without an implementation yet; keeps a factory already registered.</summary>
    public void RegisterKnown(string name) => _classes.TryAdd(name, null);

    public bool Contains(string name) => _classes.ContainsKey(name);

    public bool IsImplemented(string name) => _classes.TryGetValue(name, out var factory) && factory is not null;

    /// <summary>Lets players play objects of a class: the character a client asks for in MODEL must be of one.</summary>
    public void MarkPlayable(string name) => _playable.Add(name);

    public bool IsPlayable(string name) => _playable.Contains(name);

    /// <summary>A new object of the class: its own type, or <see cref="BasicObject"/> for a class without one.</summary>
    public ServerObject Create(string name) =>
        _classes.TryGetValue(name, out var factory) && factory is not null ? factory() : new BasicObject();
}
