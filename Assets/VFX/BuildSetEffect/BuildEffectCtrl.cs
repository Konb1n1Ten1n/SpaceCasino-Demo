using UnityEngine;
using UnityEngine.VFX;
using System.Collections;
#if UNITY_EDITOR
using UnityEditor;
#endif

[ExecuteAlways]
public class BuildEffectCtrl : MonoBehaviour
{
    [Header("エフェクト設定")]
    public VisualEffect m_SmokeVfxPrefab;

    [Header("範囲調整（GizmoとVFXがリアルタイム連動）")]
    [SerializeField] float m_EffectRadius = 1.5f;
    [SerializeField] Vector2 m_SpawnRadiusScale = new Vector2(1f, 1f);

    void OnValidate()
    {
        UpdateVfxParameters(m_SmokeVfxPrefab);
    }

    /// <summary>
    /// ⚠️ OnValidate はエディタでしか走らない。ビルドでは VisualEffect にシリアライズ済みの
    ///    プロパティシートがそのまま効くため、こちらの m_EffectRadius / m_SpawnRadiusScale と
    ///    食い違っていても誰も気づけない（エディタでは OnValidate が揃えてしまうので尚更）。
    ///    実行時に一度書き戻し、権威をこのコンポーネントのフィールド側に一本化する。
    /// </summary>
    void OnEnable()
    {
        // ⚠️ Edit Mode では書き戻さないこと。[ExecuteAlways] なのでシーンやプレハブを
        //    開いただけで OnEnable が走り、値が変わっていなくてもダーティ扱いになる。
        if (!Application.isPlaying) return;

        UpdateVfxParameters(m_SmokeVfxPrefab);
    }

    void UpdateVfxParameters(VisualEffect vfx)
    {
        if (vfx == null) return;
        vfx.SetFloat("SpawnRadius", m_EffectRadius);
        vfx.SetVector2("SpawnRadiusScale", m_SpawnRadiusScale);
    }

    public bool VFXNullCheck() => m_SmokeVfxPrefab != null;

    public int ParticleCount() => m_SmokeVfxPrefab.aliveParticleCount;

#if UNITY_EDITOR
    void OnDrawGizmos()
    {
        if (this.transform == null) return;

        Matrix4x4 oldMatrix = Handles.matrix;

        // ★ プレビュー用オブジェクト自身の座標と回転をそのままGizmoの基準にする
        Vector3 pos = this.transform.position;
        Quaternion rot = this.transform.rotation;
        Matrix4x4 worldMatrix = Matrix4x4.TRS(pos, rot, Vector3.one);

        // VFX内部のスケール（楕円変形など）の適用
        Vector3 vfxInternalScale = new Vector3(m_SpawnRadiusScale.x, 1f, m_SpawnRadiusScale.y);
        Matrix4x4 vfxInternalMatrix = Matrix4x4.Scale(vfxInternalScale);

        // 行列の合成
        Matrix4x4 finalGizmoMatrix = worldMatrix * vfxInternalMatrix;
        Handles.matrix = finalGizmoMatrix;

        Handles.color = new Color(0f, 1f, 1f, 0.6f);
        Handles.DrawWireDisc(Vector3.zero, Vector3.up, m_EffectRadius);
        // 四角形(Box)の場合はこちらを使用：
        // Handles.DrawWireCube(Vector3.zero, new Vector3(effectRadius * 2, 0f, effectRadius * 2));

        Handles.matrix = oldMatrix;
    }
#endif
}