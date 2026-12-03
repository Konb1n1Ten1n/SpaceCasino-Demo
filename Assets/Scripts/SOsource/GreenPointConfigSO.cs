using UnityEngine;

/// <summary>
/// 緑化ポイントの算出設定。
/// 緑化ポイント = √価格 × カテゴリ係数（オーバーライドが有効ならその値）。
///
/// ⚠️ 価格をそのまま使うと、価格差（15〜3000＝約200倍）がカテゴリ係数の差を飲み込んでしまい、
///    安い植生が最低ポイント・高い家具が最高ポイントという、緑化の趣旨と逆の結果になる。
///    平方根で価格の効き方を圧縮することで、カテゴリ係数が意味を持つようにしている。
///
/// バランス調整はこのアセット1枚の Inspector で完結する。
/// </summary>
[CreateAssetMenu(fileName = "GreenPointConfig", menuName = "Inventory Data/GreenPointConfig")]
public class GreenPointConfigSO : ScriptableObject
{
    [Header("カテゴリ係数")]
    [Tooltip("一般家具・装飾の係数")]
    [SerializeField, Range(0f, 10f)] private float _furnitureCoefficient = 1.0f;
    [Tooltip("植生の係数")]
    [SerializeField, Range(0f, 10f)] private float _vegetationCoefficient = 4.0f;
    [Tooltip("自然物の係数")]
    [SerializeField, Range(0f, 10f)] private float _naturalCoefficient = 2.5f;
    [Tooltip("建材・地面の係数")]
    [SerializeField, Range(0f, 10f)] private float _structureCoefficient = 0.5f;

    private static GreenPointConfigSO _fallback;

    /// <summary>
    /// 参照が未設定のときに使う既定値インスタンス。
    /// フィールドの初期値がそのまま設計上の既定値なので、生成しただけで使える。
    /// </summary>
    public static GreenPointConfigSO Fallback
    {
        get
        {
            if (_fallback == null)
            {
                _fallback = CreateInstance<GreenPointConfigSO>();
                _fallback.hideFlags = HideFlags.HideAndDontSave;
            }
            return _fallback;
        }
    }

    /// <summary>カテゴリに対応する係数を返す。</summary>
    public float GetCoefficient(GreenCategory category)
    {
        switch (category)
        {
            case GreenCategory.Vegetation: return _vegetationCoefficient;
            case GreenCategory.Natural: return _naturalCoefficient;
            case GreenCategory.Structure: return _structureCoefficient;
            default: return _furnitureCoefficient;
        }
    }

    /// <summary>
    /// 建築オブジェクト1個あたりの緑化ポイントを求める。
    /// オーバーライドが 0 以上ならその値をそのまま採用する。
    /// </summary>
    public int CalculateGreenPoint(BuildObjectData data)
    {
        if (data == null)
        {
            return 0;
        }

        if (data.GreenPointOverride >= 0)
        {
            return data.GreenPointOverride;
        }

        float raw = Mathf.Sqrt(Mathf.Max(0f, data.Price)) * GetCoefficient(data.GreenPointCategory);
        return Mathf.Max(0, Mathf.RoundToInt(raw));
    }
}
