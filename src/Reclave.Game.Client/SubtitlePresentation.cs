using System.Numerics;
using System.Globalization;
using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Sounds;
using Reclave.Game.Characters;

namespace Reclave.Game.Client;

public readonly record struct SelectedSubtitle(DialogueItem Item, float Alpha, int Speaker, int? Parameter = null);

/// <summary>GC:10056F10/10162F50: самый свежий действующий текст в сфере 512 от камеры.</summary>
public static class SubtitlePresentation
{
    public static SelectedSubtitle? Select(ClientWorld world, Vector3 eye, bool subtitlesOff = false)
    {
        SelectedSubtitle? selected = null;
        var newest = double.PositiveInfinity;
        foreach (var obj in world.Objects)
        {
            if (obj.WaitsForParent) { continue; }
            DialogueState state;
            int? parameter = null;
            if (obj.Class is CharacterClient)
            {
                var character = MemoryMarshal.Read<CharacterState>(obj.State);
                state = new() { Dialogue = character.Dialogue, SubtitleLine = character.SubtitleLine, SubtitleTick = character.SubtitleTick };
                // GC10154B20, сообщение310: уведомление не зависит от скрытого в сцене HUD131.
                var pickup = obj.Index == world.PlayerObject ? FindDialogue(world, character.PickupDialogue)?.Find(character.PickupLine) : null;
                var pickupAge = world.Time - character.PickupTick * (double)TickTime.Seconds;
                if (pickup is not null && pickupAge >= 0 && (pickup.SubtitleDuration == -1 || pickupAge < pickup.SubtitleDuration))
                {
                    state = new() { Dialogue = character.PickupDialogue, SubtitleLine = character.PickupLine, SubtitleTick = character.PickupTick };
                    parameter = character.PickupParameter;
                }
            }
            else if (obj.Class is DialogueClient) { state = MemoryMarshal.Read<DialogueState>(obj.State); }
            else { continue; }
            if (state.SubtitleLine < 0 || state.Dialogue == 0) { continue; }
            var dialogue = FindDialogue(world, state.Dialogue);
            if (dialogue?.Find(state.SubtitleLine) is not { Text.Length: > 0 } item) { continue; }
            var age = world.Time - state.SubtitleTick * (double)TickTime.Seconds;
            var distance = Vector3.Distance(eye, obj.WorldMatrix.Translation);
            if (age < 0 || age >= newest || distance >= 512 || (item.SubtitleDuration != -1 && age >= item.SubtitleDuration)
                || (subtitlesOff && (item.Flags & 2) == 0)) { continue; }
            newest = age;
            selected = new SelectedSubtitle(item, Math.Clamp((512 - distance) / 128, 0, 1), obj.Index, parameter);
        }
        return selected;
    }

    public static void Render(ClientWorld world, IOverlaySink sink, Vector3 eye, bool cinematic = false, bool subtitlesOff = false)
    {
        if (Select(world, eye, subtitlesOff) is not { } selected) { return; }
        var localization = world.Service(static w => w.Files is { } files ? TextLocalization.Load(files) : new TextLocalization([]));
        var item = selected.Item;
        var y = item.Placement switch { 1 => 221, 2 => 10, _ => cinematic ? 416 : 386 };
        var color = ((uint)(selected.Alpha * 255) << 24) | (item.Color & 0xFFFFFF);
        var shown = world.Service(static _ => new ShownText());
        if (!ReferenceEquals(shown.Item, item) || shown.Parameter != selected.Parameter)
        {
            shown.Text = selected.Parameter is { } value ? localization.Format(item.Text, value.ToString(CultureInfo.InvariantCulture)) : localization.Format(item.Text);
            (shown.Item, shown.Parameter) = (item, selected.Parameter);
        }
        sink.Text("Clairvaux", shown.Text, new Vector2(320, y), item.Size, color);
    }

    // ReviewV4 #242: a subtitle stays on screen for seconds - its text is translated once, not every frame.
    private sealed class ShownText
    {
        public DialogueItem? Item;
        public int? Parameter;
        public string Text = "";
    }

    // The dialogue of a DIALOGUE resource, remembered by its resource name: the resource manager's
    // lookup closed over the name, and cutting the name was another string, for every speaker
    // every frame (ReviewV4 #242). Only what was found is remembered, as the manager may learn
    // a dialogue later; another manager starts the table over.
    internal static Dialogue? FindDialogue(ClientWorld world, int resource)
    {
        if (world.Files is not { } files) { return null; }
        var known = world.Service(static _ => new KnownDialogues());
        if (!ReferenceEquals(known.Files, files)) { known.Files = files; known.Dialogues.Clear(); }
        var name = world.Resources.NameOf(resource);
        if (name.Length <= 4) { return null; }
        if (known.Dialogues.TryGetValue(name, out var dialogue)) { return dialogue; }
        dialogue = files.GetDialogue(ResourceNames.Rest(name));
        if (dialogue is not null) { known.Dialogues[name] = dialogue; }
        return dialogue;
    }

    private sealed class KnownDialogues
    {
        public ResourceManager? Files;
        public Dictionary<string, Dialogue> Dialogues { get; } = new(StringComparer.Ordinal);
    }
}
