namespace Reclave.Engine;

/// <summary>
/// An error the player is told about on the screen: a key of <see cref="RemakeStrings"/> with its
/// parameters, shown by <see cref="TextLocalization.Reason(Exception)"/>. The message, for the log, is the Russian text.
/// </summary>
public sealed class RemakeException(string key, Exception? inner, params string[] parameters) : ArgumentException(Text(key, parameters), inner)
{
    public RemakeException(string key, params string[] parameters) : this(key, null, parameters) { }

    public string Key { get; } = key;

    public string[] Parameters { get; } = parameters;

    private static string Text(string key, string[] parameters) =>
        new TextLocalization([], language: RemakeStrings.Russian).Format("§L" + key, parameters);
}
