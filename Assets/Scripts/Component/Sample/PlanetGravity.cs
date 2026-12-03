using UnityEngine;

public class PlanetGravity : MonoBehaviour
{
    [SerializeField] Transform planet;
    [SerializeField] Rigidbody rb;

    [SerializeField] float gravityStrength = 9.8f;

    private void FixedUpdate()
    {
        if (planet != null && rb != null)
        {
            ApplyPlanetGravity();
        }
    }

    void ApplyPlanetGravity()
    {
        Vector3 gravityDirection = (planet.position - transform.position).normalized;
        Vector3 gravityForce = gravityDirection * gravityStrength;
        rb.AddForce(gravityForce, ForceMode.Acceleration);

        Quaternion targetRotation = Quaternion.FromToRotation(transform.up, -gravityDirection) * transform.rotation;
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, Time.fixedDeltaTime * 5f);
    }
}
