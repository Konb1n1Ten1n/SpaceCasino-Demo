using UnityEngine;

namespace SpaceCasino.RabbitHomeworld
{
    // 壁・屋根・家具を接地面へ混ぜないための住宅床専用マーカー。
    public sealed class RabbitHouseFloor : MonoBehaviour
    {
        public Collider Surface;
    }
}
