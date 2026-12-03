using UnityEngine;

/// <summary>
/// 縮小した卓で、元（等倍の卓）と同一の物理挙動を再現するための相似則スケーラー。
///
/// 長さを s 倍・重力を s 倍にすると、運動の軌跡と所要時間は元と完全に一致する。
/// そのとき速度と長さの次元を持つ物理設定も s 倍しなければならない。
/// `Collider.contactOffset` と `Rigidbody.maxDepenetrationVelocity` はシリアライズされないため、
/// Inspector で設定しても保存されない。そのため Awake で毎回適用する。
///
/// ルーレットの着地検知（`RouletteBallPocketDetector`）のしきい値も長さ・速度の次元を持つため、
/// ここで同じ相似則を適用する。
///
/// 重力は球とダイスへ個別に与え、低速反発は接触ごとに補う。
/// グローバルの重力と反発閾値は変更しない。
/// カジノ惑星用の実寸バリアント（PlanetVariants/）にのみ付ける。
/// </summary>
[DisallowMultipleComponent]
public sealed class CasinoTablePhysicsTuner : MonoBehaviour
{
    /// <summary>Unity の既定接触オフセット(m)。相似則の基準値</summary>
    const float DefaultContactOffset = 0.01f;

    /// <summary>Unity の既定最大貫通解消速度(m/s)。相似則の基準値</summary>
    const float DefaultMaxDepenetrationVelocity = 10f;

    [SerializeField, Min(0.001f), Tooltip(
        "元プレハブに対する縮尺 s。長さ・速度系の物理設定をこの倍率で縮める。" +
        "lossyScale から求めてはいけない（PlayCard は元プレハブ側に 0.5 が入っており一致しない）")]
    float m_PhysicsScale = 1f;

    [SerializeField, Tooltip(
        "接触設定を個別に適用する剛体（ルーレット球・サイコロ）。空でもよい")]
    Rigidbody[] m_SmallBodies;

    /// <summary>
    /// 検知器へ相似則を適用したかのラッチ。
    /// ⚠️ 検知器のしきい値だけは「掛け算で縮める」ので冪等ではない。2回走らせると s² 倍になる
    ///    （検知半径そのものは検知器側の下限で救われるが、相対速度のしきい値は s⁴ まで絞られる）。
    ///    contactOffset と maxDepenetrationVelocity は既定値から作り直すので何度呼んでも同じ。
    /// ⚠️ これはインスタンス寿命内のラッチにすぎない。Edit モードで Apply() を走らせて
    ///    アセットへ焼くと、次の実行でもう一度縮む。今は呼び出し元が Awake だけなので届かない。
    /// </summary>
    bool m_ScaleApplied;
    CasinoContactBounce[] m_BounceContacts;

    void OnDestroy()
    {
        if (m_BounceContacts == null) return;
        foreach (var contact in m_BounceContacts) contact.Dispose();
    }

    /// <summary>元プレハブに対する縮尺。球とダイスの重力、接触設定に使う。</summary>
    public float PhysicsScale => m_PhysicsScale;

    void Awake()
    {
        Apply();
    }

    /// <summary>相似則で縮めた接触設定を適用する。エディタから手動確認する用に public にしている</summary>
    public void Apply()
    {
        float scale = Mathf.Max(0.001f, m_PhysicsScale);
        if (m_BounceContacts != null)
            foreach (var contact in m_BounceContacts) contact.Dispose();
        var bounceContacts = new System.Collections.Generic.List<CasinoContactBounce>();

        // 接触オフセットは長さの次元なので s 倍する
        float contactOffset = DefaultContactOffset * scale;
        Collider[] colliders = GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i] == null) continue;
            colliders[i].contactOffset = contactOffset;
        }

        // 貫通解消速度は速度の次元なので s 倍する
        if (m_SmallBodies != null)
        {
            float depenetration = DefaultMaxDepenetrationVelocity * scale;
            for (int i = 0; i < m_SmallBodies.Length; i++)
            {
                Rigidbody body = m_SmallBodies[i];
                if (body == null) continue;
                body.maxDepenetrationVelocity = depenetration;
                foreach (var collider in body.GetComponentsInChildren<Collider>(true))
                    if (collider.attachedRigidbody == body)
                        bounceContacts.Add(new CasinoContactBounce(collider, scale));
            }
        }

        // ルーレットの着地検知も長さ・速度の次元を持つしきい値を持っているので、同じ相似則で縮める。
        // ⚠️ ここだけは掛け算で縮めるため冪等でない。必ず1回だけ適用すること。
        m_BounceContacts = bounceContacts.ToArray();
        if (m_ScaleApplied) return;
        m_ScaleApplied = true;

        RouletteBallPocketDetector[] detectors = GetComponentsInChildren<RouletteBallPocketDetector>(true);
        for (int i = 0; i < detectors.Length; i++)
        {
            if (detectors[i] == null) continue;
            detectors[i].ApplySimilarityScale(scale);
        }
    }
}
