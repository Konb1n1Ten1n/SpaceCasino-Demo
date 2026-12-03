using UnityEngine;

[CreateAssetMenu(fileName = "NPCCharaSO", menuName = "SO/NPCCharaSO")]
public class NPCCharaSO : ScriptableObject
{
    [SerializeField] string _name = "New NPC";
    [SerializeField] GameObject _prefab;
    [SerializeField] NpcStrength _strength = NpcStrength.Normal;
    [SerializeField] int _initialChips = 1000;

    public string Name
    {
        get => _name;
        set => _name = value;
    }

    public GameObject Prefab
    {
        get => _prefab;
        set => _prefab = value;
    }

    public NpcStrength Strength
    {
        get => _strength;
        set => _strength = value;
    }

    public int InitialChips
    {
        get => _initialChips;
        set => _initialChips = Mathf.Max(0, value);
    }
}
