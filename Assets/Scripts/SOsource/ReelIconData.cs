using UnityEngine;

public enum ReelIconID
{
    Alien = 0,
    Cherry = 1,
    Crown = 2,
    IceCargot = 3,
    Lizard = 4,
    Rabbit = 5,
    Seven = 6,
    Star = 7,
    Ufo = 8
}

[CreateAssetMenu(fileName = "ReelIconData", menuName = "SO/ReelIconData")]
public class ReelIconData : ScriptableObject
{
    [SerializeField] ReelIconID m_IconID = ReelIconID.Cherry;
    [SerializeField] Texture2D m_IconTexture;
    [SerializeField, Min(0f)] float m_Multiplier = 1.0f;

    public ReelIconID IconID => m_IconID;
    public Texture2D IconTexture => m_IconTexture;
    public float Multiplier => m_Multiplier;
}
