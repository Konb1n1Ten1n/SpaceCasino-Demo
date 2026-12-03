using UnityEngine;

/// <summary>
/// カジノの各ゲームモード（Chinchiro, PlayCard 等）が卓に固定表示するために生成したNPCへ、
/// 場内を徘徊するNPCとの物理接触で動いてしまわないための共通設定を適用します。
/// </summary>
public static class CasinoNpcPhysicsLock
{
    /// <summary>
    /// 対象NPCのRigidbodyをキネマティック化し、徘徊・会話等の挙動コンポーネント、
    /// および不要なCamera/AudioListenerを無効化します。
    /// </summary>
    public static void Apply(GameObject npcObject)
    {
        if (npcObject == null) return;

        if (npcObject.TryGetComponent(out Rigidbody rigidbody))
        {
            if (!rigidbody.isKinematic)
            {
                rigidbody.linearVelocity = Vector3.zero;
                rigidbody.angularVelocity = Vector3.zero;
            }
            rigidbody.useGravity = false;
            rigidbody.isKinematic = true;
        }

        MonoBehaviour[] behaviours = npcObject.GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = 0; i < behaviours.Length; i++)
        {
            MonoBehaviour behaviour = behaviours[i];
            if (behaviour is NPCCtrl || behaviour.GetType().Namespace == "SpaceCasino.NPC")
                behaviour.enabled = false;
        }

        Camera[] cameras = npcObject.GetComponentsInChildren<Camera>(true);
        for (int i = 0; i < cameras.Length; i++)
            cameras[i].enabled = false;

        AudioListener[] audioListeners = npcObject.GetComponentsInChildren<AudioListener>(true);
        for (int i = 0; i < audioListeners.Length; i++)
            audioListeners[i].enabled = false;
    }
}
