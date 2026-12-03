using UnityEngine;

public class BetArea : MonoBehaviour
{
    public BettingDividend Role => m_Role;
    [SerializeField] BettingDividend m_Role;

    public void SetRole(BettingDividend role)
    {
        m_Role = role;
    }
}
