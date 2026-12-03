using UnityEngine;
using Cysharp.Threading.Tasks;

public class MannequinCtrl : MonoBehaviour
{
    [SerializeField] private Transform m_Target;
    [Header("周回設定")]
    [SerializeField] float m_OrbitDuration = 10f;
    [SerializeField] float m_OrbitRadius = 50f;
    [SerializeField] float m_OrbitStartAngle = 0f;
    [SerializeField] bool m_OrbitClockwise = true;
    [SerializeField] Vector3 m_OrbitCameraRotationOffset = Vector3.zero;
    
    private System.Threading.CancellationTokenSource m_OrbitCancellationTokenSource;
    
    async UniTaskVoid Start()
    {
        await StartOrbitAsync();
    }

    async UniTask StartOrbitAsync()
    {
        if (m_Target == null)
        {
            Debug.LogWarning("ターゲットが設定されていないため、周回を開始できません");
            return;
        }

        m_OrbitCancellationTokenSource?.Cancel();
        m_OrbitCancellationTokenSource?.Dispose();
        m_OrbitCancellationTokenSource = new System.Threading.CancellationTokenSource();

        var token = m_OrbitCancellationTokenSource.Token;

        Vector3 toCamera = transform.position - m_Target.position;
        float currentHeight = toCamera.y;
        float currentRadiusXZ = new Vector2(toCamera.x, toCamera.z).magnitude;

        if (m_OrbitRadius <= 0f)
            m_OrbitRadius = currentRadiusXZ;

        // 現在のカメラ位置から開始角度を逆算してジャンプを防ぐ
        float currentAngle = Mathf.Atan2(toCamera.z, toCamera.x) * Mathf.Rad2Deg;
        float angularSpeed = 360f / m_OrbitDuration;

        if (!m_OrbitClockwise)
            angularSpeed = -angularSpeed;

        try
        {
            while (!StartSceneManager.Instance.LandingOnMyPlanet)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, token);

                currentAngle += angularSpeed * Time.deltaTime;

                float radians = currentAngle * Mathf.Deg2Rad;
                float x = Mathf.Cos(radians) * m_OrbitRadius;
                float z = Mathf.Sin(radians) * m_OrbitRadius;

                transform.position = m_Target.position + new Vector3(x, currentHeight, z);

                float nextAngle = currentAngle + (m_OrbitClockwise ? 1f : -1f);
                float nextRadians = nextAngle * Mathf.Deg2Rad;
                float nextX = Mathf.Cos(nextRadians) * m_OrbitRadius;
                float nextZ = Mathf.Sin(nextRadians) * m_OrbitRadius;
                Vector3 nextPosition = m_Target.position + new Vector3(nextX, currentHeight, nextZ);

                Vector3 travelDirection = (nextPosition - transform.position).normalized;

                Quaternion baseRotation = Quaternion.LookRotation(travelDirection, Vector3.up);
                Quaternion offsetRotation = Quaternion.Euler(m_OrbitCameraRotationOffset);
                transform.rotation = baseRotation * offsetRotation;
            }

            CameraManager.Instance.UICanvasCtrl.SwitchToCamera();
        }
        catch (System.OperationCanceledException)
        {
        }
    }
}
