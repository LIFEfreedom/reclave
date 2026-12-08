namespace Reclave.Engine.Client;

/// <summary>Музыка клиента: две петли и отдельная громкость, без зависимости игрового слоя от Audio.</summary>
public interface IMusicOutput
{
    float MusicVolume { get; set; }
    void PlayMusic(string atmosphere, string battle, bool fade = true);
    void StopMusic(bool fade = true);
    void UpdateMusic(string? pair, float intensity);
}
