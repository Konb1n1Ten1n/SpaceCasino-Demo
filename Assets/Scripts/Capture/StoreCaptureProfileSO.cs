using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.Capture
{
    /// <summary>
    /// ストア用アセット撮影のカメラプリセット1件。
    ///
    /// 惑星は球体なので、位置を「注視点の緯度経度」＋「そこを中心とした軌道カメラ」で表す。
    /// ワールド座標を直接持たせないのは、惑星半径が Edit Mode 30 / 実行時 50〜55.6 と
    /// 変わるため。角度と「地表からの高度」で持てば半径が変わっても破綻しない。
    /// </summary>
    [System.Serializable]
    public class StoreCameraPreset
    {
        [Tooltip("出力ファイル名に使う識別子。半角英数で。")]
        public string Id = "overview";

        [Tooltip("日本語の説明。ウィンドウ上の表示にだけ使う。")]
        public string DisplayName = "俯瞰";

        [Header("注視点（惑星上の位置）")]
        [Tooltip("緯度。-90（南極）〜 +90（北極）")]
        [Range(-90f, 90f)] public float TargetLatitude = 15f;

        [Tooltip("経度。-180 〜 +180")]
        [Range(-180f, 180f)] public float TargetLongitude = 0f;

        [Tooltip("注視点を地表からどれだけ持ち上げるか（m）。建物の高さの中心を見たいときに使う。")]
        public float TargetHeightOffset = 2f;

        [Header("構図")]
        [Tooltip("true で惑星全体を画面中央に収める。俯瞰・真上のプリセットではこれを使う。\n" +
                 "false だと注視点（地表の一点）を見るので、遠い距離では惑星が画面外へずれる。")]
        public bool FrameWholePlanet = false;

        [Header("カメラ位置（注視点まわりの軌道）")]
        [Tooltip("仰角。0 で注視点と同じ高さ（地平線越し）、90 で真上から。")]
        [Range(-10f, 90f)] public float Elevation = 35f;

        [Tooltip("方位角。注視点まわりにカメラを回す角度。")]
        [Range(-180f, 180f)] public float Azimuth = 0f;

        [Tooltip("注視点からカメラまでの距離（m）。惑星全体を入れるなら 120 以上が目安。")]
        public float Distance = 40f;

        [Header("レンズ")]
        [Tooltip("視野角。小さいほど望遠になり圧縮感が出る。")]
        [Range(10f, 90f)] public float FieldOfView = 50f;

        [Tooltip("近クリップ。寄りのプリセットで手前が欠けるときだけ下げる。")]
        public float NearClip = 0.3f;

        [Tooltip("遠クリップ。惑星全体を入れる俯瞰では大きめが必要。")]
        public float FarClip = 5000f;
    }

    /// <summary>
    /// 出力する解像度1件。カプセルはアスペクト比がばらばらなので、
    /// 同じ構図を複数のアスペクトで出しておくと切り出しの自由度が上がる。
    ///
    /// ⚠️ Unity のカメラは「垂直FOV固定」なので、横長にするほど左右が広く写る。
    ///    Hero(3840x1240) は 16:9 より左右が広い絵になる。狭めたいなら FOV を下げること。
    /// </summary>
    [System.Serializable]
    public class StoreOutputSize
    {
        [Tooltip("出力ファイル名に付く識別子。半角英数で。")]
        public string Id = "16x9";

        [Tooltip("横幅(px)。")]
        [Min(16)] public int Width = 3840;

        [Tooltip("縦幅(px)。")]
        [Min(16)] public int Height = 2160;
    }

    /// <summary>
    /// ストア用アセット（スクリーンショット・カプセル背景・ショート動画素材）の撮影設定。
    ///
    /// 「全プリセット × 全緑化段階 × 全出力サイズ」を総当たりで撮ることを前提にしている。
    /// 同じプリセットの段階違いを並べれば、そのままビフォーアフターの素材になる。
    /// </summary>
    [CreateAssetMenu(fileName = "StoreCaptureProfile", menuName = "SpaceCasino/StoreCaptureProfile")]
    public class StoreCaptureProfileSO : ScriptableObject
    {
        [Header("撮影する緑化段階")]
        [Tooltip("撮影する段階のインデックス。空なら地形プロファイルのしきい値の数だけ全段階を撮る。")]
        [SerializeField] private List<int> _stageIndices = new List<int>();

        [Header("カメラプリセット")]
        [SerializeField] private List<StoreCameraPreset> _presets = new List<StoreCameraPreset>();

        [Header("出力")]
        [Tooltip("出力する画像の横幅（px）。_outputSizes が空のときだけ使う。")]
        [SerializeField] private int _width = 3840;

        [Tooltip("出力する画像の縦幅（px）。_outputSizes が空のときだけ使う。")]
        [SerializeField] private int _height = 2160;

        [Tooltip("出力するアスペクト比の一覧。空なら _width x _height の1枚だけ撮る。\n" +
                 "カプセルの寸法を並べておくと、1回の撮影で全アスペクトが揃う。")]
        [SerializeField] private List<StoreOutputSize> _outputSizes = new List<StoreOutputSize>();

        [Tooltip("プロジェクト直下からの相対パス。Assets の外に出すと Unity が取り込まないので扱いやすい。")]
        [SerializeField] private string _outputFolder = "StoreAssets/Captures";

        [Header("撮影時の見た目")]
        [Tooltip("撮影中は遠景モードの間引きを止める。俯瞰で設置物が抜けた絵になるのを防ぐ。")]
        [SerializeField] private bool _disableHorizonThinning = true;

        [Tooltip("1枚撮るごとに待つフレーム数。BRG の行列更新と地形の適用を待つために使う。")]
        [SerializeField, Min(1)] private int _settleFrames = 8;

        [Tooltip("緑化の見た目の遷移が終わるのを待つ上限秒数。\n" +
                 "段階番号は遷移の開始時に確定するので、ここを待たないとフェード途中の絵が写る。")]
        [SerializeField, Min(0f)] private float _growthSettleTimeoutSeconds = 12f;

        [Header("手動撮影（任意の画面／HUDあり・なしのペア）")]
        [Tooltip("ゲームビューの何倍の解像度で撮るか。ゲームビューが 1920x1080 なら 2 で 3840x2160。")]
        [SerializeField, Range(1, 4)] private int _manualSuperSize = 2;

        [Tooltip("HUD ありに加えて HUD なしの1枚も出力する。カプセル元絵に使うなら有効にしておく。")]
        [SerializeField] private bool _manualCaptureCleanVariant = true;

        [Tooltip("手動撮影の出力先。_outputFolder からの相対パス。")]
        [SerializeField] private string _manualSubFolder = "Manual";

        /// <summary>撮影対象の段階インデックス。空リストなら「全段階」を意味する。</summary>
        public IReadOnlyList<int> StageIndices => _stageIndices;

        /// <summary>カメラプリセット一覧。</summary>
        public IReadOnlyList<StoreCameraPreset> Presets => _presets;

        public int Width => Mathf.Max(16, _width);
        public int Height => Mathf.Max(16, _height);
        public string OutputFolder => string.IsNullOrWhiteSpace(_outputFolder)
            ? "StoreAssets/Captures"
            : _outputFolder;
        public bool DisableHorizonThinning => _disableHorizonThinning;
        public int SettleFrames => Mathf.Max(1, _settleFrames);
        public float GrowthSettleTimeoutSeconds => Mathf.Max(0f, _growthSettleTimeoutSeconds);
        public int ManualSuperSize => Mathf.Clamp(_manualSuperSize, 1, 4);
        public bool ManualCaptureCleanVariant => _manualCaptureCleanVariant;
        public string ManualSubFolder => string.IsNullOrWhiteSpace(_manualSubFolder)
            ? "Manual"
            : _manualSubFolder;

        /// <summary>
        /// 実際に出力する解像度の一覧。未設定なら _width x _height の1件だけを返す。
        /// 幅か高さが不正な要素は捨てる（0 で RenderTexture を作ると Unity が例外を投げるため）。
        /// </summary>
        public List<StoreOutputSize> ResolveOutputSizes()
        {
            var sizes = new List<StoreOutputSize>();
            var usedIds = new HashSet<string>();
            if (_outputSizes != null)
            {
                foreach (StoreOutputSize size in _outputSizes)
                {
                    if (size == null || size.Width < 16 || size.Height < 16) continue;

                    // Id は出力ファイル名に入る。空や重複を通すと、別サイズの絵が
                    // 同じ名前で黙って上書きされ、撮れたつもりの枚数だけが残る。
                    if (string.IsNullOrWhiteSpace(size.Id) || !usedIds.Add(size.Id))
                    {
                        Debug.LogWarning(
                            $"[StoreCapture] 出力サイズの Id が空か重複しているため除外します: '{size.Id}' ({size.Width}x{size.Height})");
                        continue;
                    }

                    sizes.Add(size);
                }
            }

            if (sizes.Count == 0)
            {
                sizes.Add(new StoreOutputSize { Id = "16x9", Width = Width, Height = Height });
            }

            return sizes;
        }

        /// <summary>
        /// 何も設定されていないアセットを作ったときに、すぐ試せる既定のプリセットを入れる。
        /// 値は「惑星半径50・地形50.085〜55.609」を前提にした当たりを付けた数字で、
        /// 実際の絵を見ながら Inspector で詰める前提。
        /// </summary>
        private void Reset()
        {
            // Steam のカプセル寸法。値は Steamworks のアップロード欄が要求するサイズに合わせている。
            _outputSizes = new List<StoreOutputSize>
            {
                new StoreOutputSize { Id = "16x9", Width = 3840, Height = 2160 },
                new StoreOutputSize { Id = "hero", Width = 3840, Height = 1240 },
                new StoreOutputSize { Id = "main", Width = 1232, Height = 706 },
                new StoreOutputSize { Id = "header", Width = 920, Height = 430 },
                new StoreOutputSize { Id = "vertical", Width = 748, Height = 896 },
                new StoreOutputSize { Id = "library", Width = 600, Height = 900 },
                new StoreOutputSize { Id = "small", Width = 462, Height = 174 },
            };

            _presets = new List<StoreCameraPreset>
            {
                new StoreCameraPreset
                {
                    Id = "overview",
                    DisplayName = "俯瞰（惑星全体）",
                    TargetLatitude = 10f, TargetLongitude = 0f, TargetHeightOffset = 0f,
                    Elevation = 25f, Azimuth = 0f, Distance = 190f,
                    FieldOfView = 40f, NearClip = 1f, FarClip = 5000f
                },
                new StoreCameraPreset
                {
                    Id = "skyline",
                    DisplayName = "中距離（街並み）",
                    TargetLatitude = 10f, TargetLongitude = 0f, TargetHeightOffset = 3f,
                    Elevation = 18f, Azimuth = 35f, Distance = 55f,
                    FieldOfView = 45f, NearClip = 0.5f, FarClip = 3000f
                },
                new StoreCameraPreset
                {
                    Id = "ground",
                    DisplayName = "地表（歩行目線）",
                    TargetLatitude = 10f, TargetLongitude = 0f, TargetHeightOffset = 1.6f,
                    Elevation = 3f, Azimuth = 200f, Distance = 14f,
                    FieldOfView = 55f, NearClip = 0.3f, FarClip = 2000f
                },
                new StoreCameraPreset
                {
                    Id = "horizon",
                    DisplayName = "地平線（球体が分かる）",
                    TargetLatitude = 10f, TargetLongitude = 0f, TargetHeightOffset = 1.0f,
                    Elevation = -2f, Azimuth = 110f, Distance = 26f,
                    FieldOfView = 60f, NearClip = 0.3f, FarClip = 3000f
                },
                new StoreCameraPreset
                {
                    Id = "topdown",
                    DisplayName = "真上（配置が読める）",
                    TargetLatitude = 10f, TargetLongitude = 0f, TargetHeightOffset = 0f,
                    Elevation = 88f, Azimuth = 0f, Distance = 95f,
                    FieldOfView = 35f, NearClip = 1f, FarClip = 4000f
                },
            };
        }
    }
}
