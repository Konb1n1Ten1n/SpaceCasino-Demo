using MessagePack;

/// <summary>
/// ゲーム設定データ（暗号化なし）
/// </summary>
[MessagePackObject]
public class GameConfig
{
    [Key(0)]
    public int CurrentSlot { get; set; }

    [Key(1)]
    public int LastPlayedSlot { get; set; }

    [Key(2)]
    public SettingsData Settings { get; set; }

    /// <summary>
    /// 前回起動時の Application.version（CBT初回起動検出に使用）
    /// </summary>
    [Key(3)]
    public string LastLaunchedVersion { get; set; }

    /// <summary>
    /// 前回起動時の SaveSystemConfig.SAVE_VERSION（スキーマ変更検出に使用）
    /// </summary>
    [Key(4)]
    public int LastLaunchedSaveVersion { get; set; }

    /// <summary>
    /// 既読にしたゲーム内ニュースのID。改行区切りで、古いものが先頭。
    ///
    /// ⚠️ List&lt;string&gt; ではなく1本の文字列で持つこと。config.dat は MessagePack の
    ///    既定リゾルバで読み書きしているため、新しいジェネリック型を持ち込むと
    ///    IL2CPP ビルドでフォーマッタが要る。KeyBindingOverridesJson と同じ理由。
    /// </summary>
    [Key(5)]
    public string ReadNewsIds { get; set; }

    public GameConfig()
    {
        CurrentSlot = 1;
        LastPlayedSlot = 1;
        Settings = new SettingsData();
        LastLaunchedVersion = string.Empty;
        LastLaunchedSaveVersion = 0;
        ReadNewsIds = string.Empty;
    }
}
