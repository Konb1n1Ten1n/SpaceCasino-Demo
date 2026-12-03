using System;
using UnityEngine;

namespace SpaceCasino.Casino
{
    public sealed partial class OrbitRouletteWheel : MonoBehaviour
    {
        [SerializeField] Rigidbody m_Rotor;
        [SerializeField] Rigidbody m_Ball;
        [SerializeField] HingeJoint m_Axle;
        [SerializeField] RouletteBallPocketDetector m_Detector;
        [SerializeField] BetArea[] m_Pockets;
        [SerializeField] Collider[] m_FixedColliders;
        [SerializeField] Collider[] m_RotorColliders;
        [SerializeField] Transform m_PocketMarker;

        [SerializeField, Min(0f)] float m_RotorLaunchSpeed = 3.2f;
        [SerializeField, Min(0f)] float m_BallLaunchSpeed = 1.30f;
        [SerializeField, Min(0f)] float m_BallSpeedVariation = .03f;
        [SerializeField, Min(0f)] float m_LaunchRadius = .159f;
        [SerializeField, Min(0f)] float m_LaunchHeight = .031f;
        [SerializeField, Min(0f)] float m_Gravity = 9.81f;
        [SerializeField, Min(.0001f)] float m_WheelContactOffset = .0008f;
        [SerializeField] Collider m_OuterTrack;
        [SerializeField] PhysicsMaterial m_TrackMaterial;
        [SerializeField] PhysicsMaterial m_DividerMaterial;

        Quaternion m_RestRotation;
        Vector3 m_Axis;
        float m_TableScale;
        float m_BallRadius;
        float m_BallAngularLimit;
        float m_RotorSleepThreshold;
        float m_RestSeconds;
        bool m_Simulating;
        bool m_Settled;
        bool m_RollAudio;
        bool m_PlayRollAudio;
        LineRenderer[] m_PocketStrips;
        Material m_StripMaterial;

        static readonly Color s_BetLight = new(.32f, 1.12f, 1.38f);
        static readonly Color s_WinLight = new(1f, .67f, .26f);

        public event Action<int> Settled;

        public Transform[] GetNetworkStreamTargets() => new[] { m_Rotor.transform, m_Ball.transform };

        void Awake()
        {
            // 卓に合わせて長さ・速度・加速度を同じ比率で変え、スピンの時間を保つ。
            m_TableScale = Mathf.Abs(transform.lossyScale.x);
            m_BallAngularLimit = m_Ball.maxAngularVelocity;
            m_RotorSleepThreshold = m_Rotor.sleepThreshold;
            m_RestRotation = m_Rotor.transform.localRotation;
            m_Axle.connectedAnchor = m_Rotor.position;
            float wheelContactOffset = m_WheelContactOffset * m_TableScale;
            foreach (Collider stationary in m_FixedColliders)
            {
                stationary.contactOffset = stationary.name is "COL_Ball_Guard" or "COL_Wheel_Bowl"
                    ? wheelContactOffset : stationary.contactOffset * m_TableScale;
                foreach (Collider rotating in m_RotorColliders)
                    Physics.IgnoreCollision(stationary, rotating);
            }
            foreach (Collider rotating in m_RotorColliders)
            {
                rotating.contactOffset = wheelContactOffset;
                if (m_DividerMaterial != null && rotating.name.Contains("_Divider_", StringComparison.Ordinal))
                    rotating.sharedMaterial = m_DividerMaterial;
            }
            if (m_Ball.TryGetComponent(out SphereCollider ballCollider))
            {
                ballCollider.contactOffset = wheelContactOffset;
                Vector3 scale = ballCollider.transform.lossyScale;
                m_BallRadius = ballCollider.radius *
                    Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            }

            m_Detector.ApplySimilarityScale(m_TableScale, scaleImpactAudio: true);
            m_Detector.Initialize(m_Ball, m_Rotor, 1 << m_Pockets[0].gameObject.layer);
            m_Detector.ImpactSePredicate = () => m_PlayRollAudio;
            m_Detector.OnPocketSettled += OnPocketSettled;
            if (m_PocketMarker.TryGetComponent(out LineRenderer pocketFrame))
                pocketFrame.widthMultiplier = .0026f;
            BuildTrackColliders();
            ResetWheel();
        }

        void OnDisable()
        {
            Freeze();
            ClearPocketStrips();
        }

        void OnDestroy()
        {
            if (m_Detector != null) m_Detector.OnPocketSettled -= OnPocketSettled;
            if (m_StripMaterial != null) Destroy(m_StripMaterial);
            if (m_RimMesh != null) Destroy(m_RimMesh);
            if (m_NumberRampMesh != null) Destroy(m_NumberRampMesh);
        }

        public void MarkPocket(int pocket)
        {
            bool visible = pocket is >= 0 and < OrbitRouletteRules.PocketCount;
            m_PocketMarker.gameObject.SetActive(visible);
            if (visible)
                m_PocketMarker.SetLocalPositionAndRotation(
                    m_Pockets[pocket].transform.localPosition, m_Pockets[pocket].transform.localRotation);
        }

        public void ShowBetPockets(BettingDividend bet)
        {
            if (!PreparePocketStrips()) return;
            m_StripMaterial.color = s_BetLight;
            for (int i = 0; i < m_PocketStrips.Length; i++)
                m_PocketStrips[i].enabled = OrbitRouletteRules.Covers(bet, i);
        }

        public void ShowWinningPocket(int pocket)
        {
            if (!PreparePocketStrips()) return;
            SetWinLight(1f);
            for (int i = 0; i < m_PocketStrips.Length; i++)
                m_PocketStrips[i].enabled = i == pocket;
        }

        public void SetWinLight(float intensity)
        {
            if (m_StripMaterial == null) return;
            var color = s_WinLight * intensity;
            color.a = 1f;
            m_StripMaterial.color = color;
        }

        public void ClearPocketStrips()
        {
            if (m_PocketStrips == null) return;
            foreach (var strip in m_PocketStrips)
                strip.enabled = false;
        }

        bool PreparePocketStrips()
        {
            if (m_PocketStrips != null) return true;
            if (!m_PocketMarker.TryGetComponent(out LineRenderer marker)) return false;
            m_StripMaterial = new Material(marker.sharedMaterial);
            m_PocketStrips = new LineRenderer[m_Pockets.Length];
            for (int i = 0; i < m_Pockets.Length; i++)
            {
                var strip = Instantiate(marker, m_Pockets[i].transform, false);
                strip.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                strip.sharedMaterial = m_StripMaterial;
                strip.widthMultiplier = .0031f;
                strip.SetPositions(s_PocketStripPositions);
                strip.enabled = false;
                strip.gameObject.SetActive(true);
                m_PocketStrips[i] = strip;
            }
            return true;
        }

        static readonly Vector3[] s_PocketStripPositions =
        {
            new(-.007f, .0092f, .018f),
            new(-.0024f, .0092f, .0174f),
            new(.0024f, .0092f, .0174f),
            new(.007f, .0092f, .018f)
        };

        public void ResetWheel()
        {
            Freeze();
            m_Rotor.rotation = m_Rotor.transform.parent.rotation * m_RestRotation;
            Vector3 up = m_Rotor.transform.up;
            Vector3 radial = Vector3.ProjectOnPlane(transform.right, up).normalized;
            m_Ball.position = LaunchPosition(radial, up);
            m_Ball.rotation = transform.rotation;
        }

        public void Launch(float angle) => Launch(angle, true);

        internal void Launch(float angle, bool playRollAudio)
        {
            ResetWheel();
            m_Axis = m_Rotor.transform.up;
            Vector3 radial = Quaternion.AngleAxis(angle, m_Axis) *
                Vector3.ProjectOnPlane(transform.right, m_Axis).normalized;
            m_Ball.position = LaunchPosition(radial, m_Axis);

            m_Rotor.isKinematic = false;
            // 球がポケットに収まるまで、回転盤の自動スリープを止める。
            m_Rotor.sleepThreshold = 0f;
            m_Rotor.angularVelocity = -m_Axis * m_RotorLaunchSpeed;
            m_Ball.isKinematic = false;
            m_Ball.detectCollisions = true;
            float spread = Mathf.Min(m_BallSpeedVariation, m_BallLaunchSpeed);
            float speed = m_BallLaunchSpeed + UnityEngine.Random.Range(-spread, spread);
            Vector3 velocity = Vector3.Cross(m_Axis, radial) * (speed * m_TableScale);
            Vector3 angularVelocity = m_BallRadius > 0f
                ? Vector3.Cross(m_Axis, velocity) / m_BallRadius : Vector3.zero;
            m_Ball.linearVelocity = velocity;
            m_Ball.maxAngularVelocity = Mathf.Max(m_BallAngularLimit, angularVelocity.magnitude);
            m_Ball.angularVelocity = angularVelocity;
            m_Settled = false;
            m_RestSeconds = 0f;
            m_PlayRollAudio = playRollAudio;
            m_Simulating = true;
            m_Detector.ResetDetector();
        }

        void FixedUpdate()
        {
            if (!m_Simulating) return;
            if (m_Settled && FinishAtRest()) return;
            m_Ball.AddForce(-m_Axis * (m_Gravity * m_TableScale), ForceMode.Acceleration);

            if (!m_Settled && m_PlayRollAudio && AudioManager.Instance != null)
            {
                float speed = m_Ball.linearVelocity.magnitude / m_TableScale;
                AudioManager.Instance.UpdateRouletteBallRollSE(Mathf.Clamp01(speed / 1.2f));
                m_RollAudio = true;
            }
        }

        bool FinishAtRest()
        {
            const float rotorSpeed = .03f;
            const float ballSpin = .5f;
            const float restDelay = .25f;
            float ballSpeed = .01f * m_TableScale;
            bool resting = m_Rotor.angularVelocity.sqrMagnitude < rotorSpeed * rotorSpeed &&
                m_Ball.linearVelocity.sqrMagnitude < ballSpeed * ballSpeed &&
                m_Ball.angularVelocity.sqrMagnitude < ballSpin * ballSpin;
            m_RestSeconds = resting ? m_RestSeconds + Time.fixedDeltaTime : 0f;
            if (m_RestSeconds < restDelay) return false;
            Freeze();
            return true;
        }

        Vector3 LaunchPosition(Vector3 radial, Vector3 up)
            => m_Rotor.position + (radial * m_LaunchRadius + up * m_LaunchHeight) * m_TableScale;

        public void Freeze()
        {
            m_Simulating = false;
            if (m_Detector != null) m_Detector.StopDetector();
            if (m_Ball != null)
            {
                m_Ball.detectCollisions = false;
                m_Ball.isKinematic = true;
            }
            if (m_Rotor != null)
            {
                m_Rotor.sleepThreshold = m_RotorSleepThreshold;
                m_Rotor.isKinematic = true;
            }
            StopRollAudio();
        }

        void StopRollAudio()
        {
            if (!m_RollAudio) return;
            m_RollAudio = false;
            AudioManager.Instance?.StopRouletteBallRollSE();
        }

        void OnPocketSettled(BetArea pocket)
        {
            if (!m_Simulating || m_Settled || pocket == null) return;
            int number = (int)pocket.Role;
            if (number is < 0 or >= OrbitRouletteRules.PocketCount || m_Pockets[number] != pocket) return;
            m_Settled = true;
            m_Rotor.sleepThreshold = m_RotorSleepThreshold;
            StopRollAudio();
            Settled?.Invoke(number);
        }
    }
}
