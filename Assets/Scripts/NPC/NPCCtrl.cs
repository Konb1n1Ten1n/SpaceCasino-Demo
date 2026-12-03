using Cysharp.Threading.Tasks;
using UnityEngine;

public class NPCCtrl : MonoBehaviour
{
    [SerializeField] Rigidbody m_Rb;
    [SerializeField] Animator m_Anim;

    [Header("Gravity Settings")]
    [SerializeField] float m_GravityStrength = 9.8f;

    [Header("Move Setting")]
    [SerializeField] bool m_IsWalk;
    [SerializeField] float m_WalkSpeed = 5f;
    [SerializeField] string m_WalkAnimParamName = "isWalk";

    private void Awake()
    {
        if (m_Rb != null)
        {
            m_Rb.useGravity = false;
        }
    }

    private void FixedUpdate()
    {
        if (SaveManager.Instance.GetPlanetCtrl() != null && m_Rb != null)
        {
            ApplyPlanetGravity();
        }

        if (m_IsWalk)
        {
            if (SaveManager.Instance.GetPlanetCtrl() != null)
            {
                Vector3 forwardMovement = transform.forward * m_WalkSpeed; // Move forward at a speed of 5 units per second
                m_Rb.MovePosition(m_Rb.position + forwardMovement * Time.fixedDeltaTime);
            }
            else
            {
                m_Rb.MovePosition(m_Rb.position + transform.forward * Time.fixedDeltaTime);
            }
        }
    }

    public bool IsWalk
    {
        get => m_IsWalk;
        set
        {
            if (m_IsWalk == value)
                return;

            m_IsWalk = value;
            if (m_Anim != null && !string.IsNullOrEmpty(m_WalkAnimParamName))
                m_Anim.SetBool(m_WalkAnimParamName, m_IsWalk);
        }
    }

    private void ApplyPlanetGravity()
    {
        Vector3 gravityDirection = (SaveManager.Instance.GetPlanetCtrl().transform.position - transform.position).normalized;
        Vector3 gravityForce = gravityDirection * m_GravityStrength;
        m_Rb.AddForce(gravityForce, ForceMode.Acceleration);

        Quaternion targetRotation = Quaternion.FromToRotation(transform.up, -gravityDirection) * transform.rotation;
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, Time.fixedDeltaTime * 5f);
    }
}
