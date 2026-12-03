using UnityEngine;

[CreateAssetMenu(fileName = "CharaSO", menuName = "SO/CharaSO")]
public class CharaSO : ScriptableObject
{
    [SerializeField]
    string _name = "New Chara";

    [SerializeField]
    int _starChip = 0;

    [SerializeField]
    GameObject _charaPrefab;

    public string Name
    {
        get => _name;
        set
        {
            if (_name != value)
            {
                _name = value;
                MarkDirty();
            }
        }
    }

    public int StarChip
    {
        get => _starChip;
        set
        {
            // 体験版：所持上限でクランプする（製品版ビルドでは素通し）
            int clamped = DemoBuild.ClampStarChip(value);
            if (clamped < value)
                DemoBuild.NotifyStarChipCapped();

            if (_starChip != clamped)
            {
                _starChip = clamped;
                MarkDirty();
            }
        }
    }

    public GameObject CharaPrefab
    {
        get => _charaPrefab;
        set
        {
            if (_charaPrefab != value)
            {
                _charaPrefab = value;
            }
        }
    }

    private void MarkDirty()
    {
        if (Application.isPlaying && SaveManager.Instance != null)
        {
            SaveManager.Instance.MarkDirty();
        }
    }
}
