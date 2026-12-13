using System.Globalization;

namespace Reclave.Engine;

public sealed partial class PlayerPreferences
{
    // GW1003EDA0: исходные значения при отсутствии переменных в конфигурации.
    private readonly Dictionary<string, float> _optionVars = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VIDEO_BRIGHTNESS"] = .5f, ["GAME_BLOOD"] = 1, ["GAME_DAMAGEINDICATION"] = 1,
        ["XR_WALLMARKS"] = 1, ["XR_SHADOWDECALS"] = 1, ["XR_LODSCALEBIAS"] = 0, ["XR_LODOFFSET"] = 0,
        ["XR_SPLINETESSLEVEL"] = .5f, ["R_ANISOTROPY"] = 0, ["SND_USE3D"] = 0,
        ["R_PICMIP0"] = 1, ["R_PICMIP1"] = 1, ["R_PICMIP2"] = 1, ["R_PICMIP3"] = 1,
        ["R_PICMIP4"] = 1, ["R_PICMIP6"] = 1, ["R_PICMIP7"] = 1,
    };
    private int _surfaceOptions = 16;
    public bool Blood => _optionVars["GAME_BLOOD"] != 0;
    public bool DamageIndication => _optionVars["GAME_DAMAGEINDICATION"] != 0;
    public bool Wallmarks => _optionVars["XR_WALLMARKS"] != 0;
    public int CharacterShadows => (int)_optionVars["XR_SHADOWDECALS"];
    /// <summary>Сохраняемое исходное поле engine+144; в PC MXR оно не участвует в выборе XMD LOD (#90).</summary>
    public float CharacterLodBias => _optionVars["XR_LODSCALEBIAS"];
    public float ModelLodOffset => _optionVars["XR_LODOFFSET"];
    public float SplineDetail => _optionVars["XR_SPLINETESSLEVEL"];
    public bool ComplexSurfaces => (_surfaceOptions & 16) != 0;
    /// <summary>Enclave004067B0: кровь включена — снять бит8; выключена — установить, сохранив другие биты.</summary>
    public int SurfaceOptions => Blood ? _surfaceOptions & ~8 : _surfaceOptions | 8;
    public float Anisotropy => _optionVars["R_ANISOTROPY"];
    public bool Sound3D => _optionVars["SND_USE3D"] != 0;
    public float Brightness => _optionVars["VIDEO_BRIGHTNESS"];
    /// <summary>Enclave.exe004067B0: преобразование шкалы яркости для устройства.</summary>
    public float DeviceBrightness => 1 + (.5f - Brightness) * .75f;
    public int TexturePicmip(int textureClass)
    {
        if (textureClass is < 0 or > 7) { throw new ArgumentOutOfRangeException(nameof(textureClass)); }
        // Getter оригинала не читает класс5: до чтения cfg или setter15 его значение неизвестно.
        return _optionVars.TryGetValue("R_PICMIP" + textureClass.ToString(CultureInfo.InvariantCulture), out var value)
            ? (int)value : throw new InvalidOperationException("Picmip класса текстур не указан в конфигурации.");
    }

    /// <summary>Неуказанный класс остаётся на исходном значении рендера, без записи в cfg.</summary>
    public bool TryTexturePicmip(int textureClass, out int picmip)
    {
        if (textureClass is < 0 or > 7) { throw new ArgumentOutOfRangeException(nameof(textureClass)); }
        var found = _optionVars.TryGetValue("R_PICMIP" + textureClass.ToString(CultureInfo.InvariantCulture), out var value);
        picmip = (int)value;
        return found;
    }

    /// <summary>
    /// GW1003EDA0:18 скалярных PC-опций. ID1/2 — команды,13/14 — каталог видеоустройства.
    /// ID30 — свой у ремейка: вспышки уровней на странице «Remake» (#37); ID31 — там же подсветка
    /// союзников за стенами; ID32 — там же свечение магии посохов; ID33–35 — там же скорость обзора,
    /// инверсия и мёртвая зона геймпада (decisions.md 70).
    /// </summary>
    public int OptionValue(int id, int maxAnisotropy = 16) => id switch
    {
        4 => (int)(SoundVolume * 10), 5 => (int)(MusicVolume * 10),
        6 => InvertMouseY ? 1 : 0, 7 => (int)(Brightness * 10), 8 => Blood ? 1 : 0,
        9 => DamageIndication ? 1 : 0, 10 => SubtitlesOff ? 0 : 1,
        // Getter исключает класс5 и использует худший mip оставшихся классов мира.
        15 => 3 - Math.Max(Math.Max(TexturePicmip(0), TexturePicmip(2)),
            Math.Max(Math.Max(TexturePicmip(3), TexturePicmip(4)), Math.Max(TexturePicmip(6), TexturePicmip(7)))),
        16 => 3 - TexturePicmip(1), 18 => Wallmarks ? 1 : 0, 19 => CharacterShadows,
        20 => (int)(10 - CharacterLodBias * 10), 21 => (int)(SplineDetail * 10),
        22 => ComplexSurfaces ? 1 : 0, 23 => (int)MouseSensitivity, 25 => VSync ? 1 : 0,
        26 => (int)(Anisotropy * AnisotropyLimit(maxAnisotropy)), 27 => Sound3D ? 1 : 0,
        30 => Flares ? 1 : 0, 31 => AllyHighlight ? 1 : 0, 32 => MagicGlow ? 1 : 0,
        33 or 34 or 35 => PadOptionValue(id),
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    /// <summary>GW1003F4C0: преобразования шкал, независимые от текущего видеокаталога.</summary>
    public void SetOption(int id, int value, int maxAnisotropy = 16)
    {
        switch (id)
        {
            case 4: SoundVolume = Math.Clamp(value, 0, 10) * .1f; break;
            case 5: MusicVolume = Math.Clamp(value, 0, 10) * .1f; break;
            case 6: InvertMouseY = value > 0; break;
            case 7: _optionVars["VIDEO_BRIGHTNESS"] = Math.Clamp(value, 0, 10) * .1f; break;
            case 8: _optionVars["GAME_BLOOD"] = value > 0 ? 1 : 0; break;
            case 9: _optionVars["GAME_DAMAGEINDICATION"] = value > 0 ? 1 : 0; break;
            case 10: SubtitlesOff = value <= 0; break;
            case 15:
                value = Math.Clamp(value, 0, 3);
                foreach (var textureClass in new[] { 0, 2, 3, 4, 5, 6, 7 })
                { _optionVars["R_PICMIP" + textureClass.ToString(CultureInfo.InvariantCulture)] = Math.Max(0, 3 - value - (textureClass == 5 ? 1 : 0)); }
                break;
            case 16: _optionVars["R_PICMIP1"] = 3 - Math.Clamp(value, 0, 3); break;
            case 18: _optionVars["XR_WALLMARKS"] = value > 0 ? 1 : 0; break;
            case 19: _optionVars["XR_SHADOWDECALS"] = Math.Clamp(value, 0, 2); break;
            // GW1003FAA2: float-константа 0.1, но произведение/вычитание x87 до единственного сохранения float.
            case 20: _optionVars["XR_LODSCALEBIAS"] = (float)(1.0 - Math.Clamp(value, 0, 10) * (double).1f); break;
            case 21: _optionVars["XR_SPLINETESSLEVEL"] = Math.Clamp(value, 0, 10) * .1f; break;
            case 22: _surfaceOptions = (_surfaceOptions & ~17) | (value > 0 ? 16 : 1); break;
            case 23: MouseSensitivity = Math.Clamp(value, 0, 20); break;
            case 25: VSync = value > 0; break;
            case 26:
                var maximum = AnisotropyLimit(maxAnisotropy);
                // Нулевой предел устройства не должен приводить к исходному делению на ноль.
                _optionVars["R_ANISOTROPY"] = maximum == 0 ? 0 : (float)Math.Clamp(value, 0, maximum) / maximum;
                break;
            case 27: _optionVars["SND_USE3D"] = value > 0 ? 1 : 0; break;
            case 30: Flares = value > 0; break;
            case 31: AllyHighlight = value > 0; break;
            case 32: MagicGlow = value > 0; break;
            case 33 or 34 or 35: SetPadOption(id, value); break;
            default: throw new ArgumentOutOfRangeException(nameof(id));
        }
    }

    private static int AnisotropyLimit(int maximum) => maximum >= 0 ? maximum : throw new ArgumentOutOfRangeException(nameof(maximum));
    private void ReadOption(string name, float value)
    {
        _optionVars[name] = name switch
        {
            "XR_LODOFFSET" or "XR_LODSCALEBIAS" => value,
            "GAME_BLOOD" or "GAME_DAMAGEINDICATION" or "XR_WALLMARKS" or "SND_USE3D" => value != 0 ? 1 : 0,
            "XR_SHADOWDECALS" => Math.Clamp(MathF.Truncate(value), 0, 2),
            _ when name.StartsWith("R_PICMIP", StringComparison.Ordinal) => Math.Clamp(MathF.Truncate(value), 0, 3),
            _ => Math.Clamp(value, 0, 1),
        };
    }
    private IEnumerable<string> OptionLines() => _optionVars.OrderBy(pair => pair.Key, StringComparer.Ordinal)
        .Select(pair => pair.Key + "=" + pair.Value.ToString("R", CultureInfo.InvariantCulture))
        .Append("XR_SURFOPTIONS=" + SurfaceOptions.ToString(CultureInfo.InvariantCulture));
}
