using System.Numerics;

namespace Reclave.Engine.Client;

/// <summary>Проход интерфейса в виртуальных координатах 640 × 480.</summary>
public interface IOverlaySink
{
    float HudScale { get; }
    float AspectRatio => 4f / 3;
    Vector2 SurfaceSize(string name) => new(64, 64);
    /// <summary>Клип GUI в координатах 640 × 480; null возвращает весь экран.</summary>
    void Clip(Vector4? rectangle) { }
    void Rectangle(Vector4 rectangle, uint color);
    /// <summary>Сплошной прямоугольник в rastermode5 (SRCALPHA,ONE) с точной альфой — подсветка строки списка GW10015BF0.</summary>
    void AdditiveRectangle(Vector4 rectangle, uint color) => Rectangle(rectangle, color);
    void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1);
    /// <summary>Подсветка GUI: сложение RGB, чёрный фон не перекрывает нижний слой.</summary>
    void AdditiveSurface(string name, Vector4 rectangle, uint color, float time) => Surface(name, rectangle, color, time);
    /// <summary>Однокадровая подсветка с исходной областью UV; rastermode5 (SRCALPHA,ONE).</summary>
    void AdditiveImage(string name, Vector4 rectangle, uint color, Vector4? source = null) => Image(name, rectangle, color, source);
    /// <summary>Статичная текстура XTC; source — область в пикселях исходного изображения.</summary>
    void Image(string name, Vector4 rectangle, uint color, Vector4? source = null) => Surface(name, rectangle, color, 0);
    /// <summary>Модель XMD в области HUD; имя относительно Models, без префикса и расширения.</summary>
    void Model(string name, Vector4 rectangle, float time);
    /// <summary>Скелетная модель GUI: ресурс XSA относительно Anim и номер последовательности.</summary>
    void Model(string name, Vector4 rectangle, float time, string animation, int sequence, float animationTime, string itemType = "") => Model(name, rectangle, time);
    /// <summary>Высота текста с разметкой и переносами в виртуальных координатах.</summary>
    float TextHeight(string font, string text, float size, float width = 600) => size;
    /// <summary>Число строк по тем же глифам и переносам, включая форматирование.</summary>
    int TextLines(string font, string text, float size, float width = 600) => 1;
    /// <summary>Ширина самой длинной строки текста в виртуальных координатах (для выравнивания вправо).</summary>
    float TextWidth(string font, string text, float size, float width = 600) => size * 0.6f * text.Length;
    void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true);
}
