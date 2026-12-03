using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    // 経路探索の別スレッドへ渡せる値だけのスナップショット。
    public readonly struct HomePlanetActivityBounds
    {
        public readonly Vector3 Origin;
        public readonly Vector3 CenterDirection;
        public readonly float Radius;
        public readonly float Distance;
        public bool IsUnlimited => Distance >= Mathf.PI * Radius;

        public HomePlanetActivityBounds(Vector3 origin, Vector3 direction, float radius, float distance)
        {
            Origin = origin;
            CenterDirection = direction.normalized;
            Radius = Mathf.Max(0.01f, radius);
            Distance = Mathf.Max(0f, distance);
        }

        public float SurfaceDistance(Vector3 position)
        {
            Vector3 direction = (position - Origin).normalized;
            return Mathf.Atan2(Vector3.Cross(CenterDirection, direction).magnitude,
                Vector3.Dot(CenterDirection, direction)) * Radius;
        }

        public float DistanceToBoundary(Vector3 position) => Distance - SurfaceDistance(position);
        public bool Contains(Vector3 position) => (position - Origin).sqrMagnitude > 0.000001f
            && (IsUnlimited || DistanceToBoundary(position) >= -0.0001f);

        // 端点だけでなく短い大円弧全体を調べる。半球より広い段階でも境界を横切らない。
        public bool ContainsSegment(Vector3 from, Vector3 to)
        {
            if (!Contains(from) || !Contains(to)) return false;
            if (IsUnlimited) return true;
            Vector3 a = (from - Origin).normalized;
            Vector3 b = (to - Origin).normalized;
            float angle = Mathf.Atan2(Vector3.Cross(a, b).magnitude, Vector3.Dot(a, b));
            if (angle < 0.00001f) return true;
            Vector3 tangent = (b - a * Vector3.Dot(a, b)).normalized;
            float x = Vector3.Dot(CenterDirection, a);
            float y = Vector3.Dot(CenterDirection, tangent);
            float minimumAt = Mathf.Atan2(y, x) + Mathf.PI;
            if (minimumAt < 0f) minimumAt += 2f * Mathf.PI;
            return minimumAt > angle || -Mathf.Sqrt(x * x + y * y) >= Mathf.Cos(Distance / Radius) - 0.000001f;
        }

        public Vector3 ClampDirection(Vector3 direction, float inset = 0f)
        {
            direction.Normalize();
            float limit = Mathf.Max(0f, Distance - inset) / Radius;
            if (IsUnlimited || Vector3.Angle(CenterDirection, direction) * Mathf.Deg2Rad <= limit) return direction;
            Vector3 tangent = Vector3.ProjectOnPlane(direction, CenterDirection).normalized;
            if (tangent.sqrMagnitude < 0.001f)
                tangent = Vector3.Cross(CenterDirection, Mathf.Abs(CenterDirection.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            return CenterDirection * Mathf.Cos(limit) + tangent * Mathf.Sin(limit);
        }
    }
}
