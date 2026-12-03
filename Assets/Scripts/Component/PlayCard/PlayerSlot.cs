using System;

public enum NpcStrength
{
    VeryEasy,
    Easy,
    Normal,
    Hard,
    VeryHard,
}

[Serializable]
public class PlayerSlot
{
    public bool isLocalPlayer;
    public bool isNPC;
    public bool isRemotePlayer;
    public string remoteName;
    public NpcStrength npcStrength;
    public int npcInitialChips = 1000;
    // Mirror導入時: public Mirror.NetworkConnection connection; を追加予定

    // ランタイム管理用（非シリアライズ）
    [NonSerialized] public int chips;
}

