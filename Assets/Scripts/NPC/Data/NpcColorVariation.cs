using MessagePack;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// スポーン個体に適用した色バリエーション（色相・彩度・明度シフト）。
    /// セーブ復元時に同じ見た目を再現するため <see cref="NpcRuntimeData"/> に永続化する。
    /// </summary>
    [MessagePackObject]
    public class NpcColorVariation
    {
        /// <summary>色相シフト量（-0.5〜0.5、1.0で一周）</summary>
        [Key(0)]
        public float HueShift { get; set; }

        /// <summary>彩度スケール（1.0で変化なし）</summary>
        [Key(1)]
        public float SaturationScale { get; set; } = 1f;

        /// <summary>明度スケール（1.0で変化なし）</summary>
        [Key(2)]
        public float ValueScale { get; set; } = 1f;

        // MessagePack デシリアライズ用デフォルトコンストラクタ
        public NpcColorVariation() { }

        public NpcColorVariation(float hueShift, float saturationScale, float valueScale)
        {
            HueShift = hueShift;
            SaturationScale = saturationScale;
            ValueScale = valueScale;
        }

        /// <summary>見た目に影響しない恒等値（色バリエーション無効時に使用）。</summary>
        public static NpcColorVariation Identity => new NpcColorVariation(0f, 1f, 1f);
    }
}
