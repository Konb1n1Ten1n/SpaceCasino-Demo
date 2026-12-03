using MessagePack;

/// <summary>
/// ゲーム設定データ（音量・カメラ・表示設定・言語）
/// </summary>
[MessagePackObject]
public class SettingsData
{
    [Key(0)]
    public float MasterVolume { get; set; } = 0.4f;

    [Key(1)]
    public float BgmVolume { get; set; } = 0.3f;

    [Key(2)]
    public float SeVolume { get; set; } = 0.7f;

    [Key(3)]
    public float MouseSensitivity { get; set; } = 1f;

    [Key(4)]
    public int FieldOfView { get; set; } = 90;

    [Key(5)]
    public bool VSync { get; set; } = true;

    [Key(6)]
    public int Language { get; set; } = 1;

    [Key(7)]
    public int TargetFrameRate { get; set; } = 300;

    [Key(8)]
    public bool BackgroundFpsReduction { get; set; } = false;

    [Key(9)]
    public string KeyBindingOverridesJson { get; set; } = string.Empty;

    [Key(10)]
    public float GamepadLookSensitivity { get; set; } = 1f;

    /// <summary>レンダースケール（50〜100%）</summary>
    [Key(11)]
    public int RenderScalePercent { get; set; } = 100;

    /// <summary>影品質（0=高 / 1=中 / 2=低 / 3=オフ）</summary>
    [Key(12)]
    public int ShadowQuality { get; set; } = 0;

    /// <summary>エフェクト品質（0=高 / 1=低 / 2=オフ）</summary>
    [Key(13)]
    public int EffectQuality { get; set; } = 0;

    /// <summary>
    /// 画面モード（-1=未保存 / 0=フルスクリーン / 1=フルスクリーンウィンドウ / 2=ウィンドウ）。
    /// 値は設定画面ドロップダウンのインデックス（GetFullScreenModeFromDropdown）と一致させる
    /// </summary>
    [Key(14)]
    public int ScreenMode { get; set; } = -1;

    /// <summary>画面解像度の幅（0=未保存）</summary>
    [Key(15)]
    public int ScreenWidth { get; set; } = 0;

    /// <summary>画面解像度の高さ（0=未保存）</summary>
    [Key(16)]
    public int ScreenHeight { get; set; } = 0;

    /// <summary>ミニマップHUDを表示するか</summary>
    [Key(17)]
    public bool MinimapVisible { get; set; } = true;
}
