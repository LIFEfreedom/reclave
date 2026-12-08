namespace Reclave.Game.Client;

/// <summary>ReviewV3 №193: единая точечная (pinhole) проекция сцены — фокус и вертикальный
/// угол из горизонтального угла камеры. Ею пользуются и кадр Desktop (DesktopGame.View),
/// и числа урона HUD; сверка позиции/размера — тест
/// Stage56PresentationTests.DamageNumberMatchesTheSceneProjectionAtTheScreenEdge.</summary>
public static class SceneProjection
{
    /// <summary>The original spans its horizontal field of view across a 4:3 screen:
    /// height over width for the vertical angle, its reciprocal for the horizontal scale.</summary>
    public const float HeightOverWidth = 0.75f;

    /// <summary>Фокус в пикселях: halfWidth / tan(horizontal/2).</summary>
    public static float FocalLength(float horizontalFieldOfViewDegrees, float halfWidth = 320) =>
        halfWidth / MathF.Tan(horizontalFieldOfViewDegrees * MathF.PI / 360);

    /// <summary>Вертикальный угол из горизонтального: 2 * atan(tan(horizontal/2) * heightOverWidth).</summary>
    public static float VerticalFieldOfView(float horizontalFieldOfViewDegrees, float heightOverWidth) =>
        2 * MathF.Atan(MathF.Tan(horizontalFieldOfViewDegrees * MathF.PI / 360) * heightOverWidth);
}
