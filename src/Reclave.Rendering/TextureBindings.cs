using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Rendering;

/// <summary>Согласует кэш MonoGame с каналами Layer.fx после создания текстуры.</summary>
public static class TextureBindings
{
    /// <summary>Число каналов текстур, которые использует Layer.fx (0–6, включая cube/normalization).</summary>
    public const int SlotCount = 7;

    public static void Invalidate(GraphicsDevice device)
    {
        // DesktopGL 3.8.6.1 создаёт текстуру на активном канале, не сбрасывая TextureCollection.
        // Иначе sampler прежней текстуры может включить mip-фильтр у новой текстуры без mipmaps.
        // Освобождённая текстура не переназначается: после выгрузки мира слот остаётся пустым.
        for (var index = 0; index < SlotCount; index++)
        {
            var texture = device.Textures[index];
            if (texture is null) { continue; }
            device.Textures[index] = null;
            if (!texture.IsDisposed) { device.Textures[index] = texture; }
        }
    }

    /// <summary>Слоты Layer.fx, которые ссылаются на освобождённые текстуры (после выгрузки их нет).</summary>
    public static int[] DisposedSlots(GraphicsDevice device)
    {
        List<int>? slots = null;
        for (var index = 0; index < SlotCount; index++)
        {
            if (device.Textures[index] is { IsDisposed: true })
            {
                slots ??= [];
                slots.Add(index);
            }
        }

        return slots?.ToArray() ?? [];
    }
}
