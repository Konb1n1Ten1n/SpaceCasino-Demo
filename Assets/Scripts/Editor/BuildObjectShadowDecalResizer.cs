using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

// 建築オブジェクトの丸影(子の DecalShadow に付いた DecalProjector)の大きさを、
// メッシュの実寸から再算出してプレハブへ書き戻すツール。
//
// 丸影は手打ちの固定値なので、モデル側のルート縮尺を掛け忘れると実物と合わなくなる。
// DecalProjector は ScaleMode が ScaleInvariant のとき、階層の lossyScale を一切見ずに
// size / pivot をワールド単位として解釈する(URP DecalUpdateCachedSystem が
// TRS(position, rotation, 1) で行列を組み直すため)。つまり親を 0.363 倍に縮めても
// 丸影だけは原寸のまま残る。ここで実測して合わせ直すのがこのツールの目的。
//
// ⚠️ NPC の丸影(GroundShadowDecalCtrl 付き)は実行時にサイズを上書きするので対象外。
//    書き換えても次の tick で戻されるうえ、プレハブ側の値とコンポーネントの初期値がずれる。
class BuildObjectShadowDecalResizer : EditorWindow
{
    // 丸影として扱う子オブジェクトの名前。Ground Decal 系の建築オブジェクト
    // (デカールそのものが商品)を巻き込まないよう、名前で絞っている。
    const string ShadowNodeName = "DecalShadow";

    const string DefaultSearchFolder = "Assets/Prefabs/BuildObject";

    class Row
    {
        public string Path;
        public string Name;

        // ⚠️ 既定は「選択しない」。ここを true にしてはいけない。
        //    このウィンドウは開くたびに Rescan() で全行を作り直すので、既定 true にすると
        //    「1点だけ直したくて開いた」ときに、探索フォルダ配下の丸影付きプレハブが全部
        //    チェック済みで並ぶ。pivot.z は物によってメートル単位で動くため、
        //    そのまま適用すると触るつもりのなかったプレハブの丸影が黙って作り替わる。
        public bool Selected;
        public bool Valid;
        public string Message;

        public Vector3 CurrentSize;
        public Vector3 CurrentPivot;
        public Vector3 NewSize;
        public Vector3 NewPivot;
    }

    readonly List<Row> _rows = new List<Row>();

    // ドメインリロードを跨いで入力値を保つ。既定へ黙って戻ると、そのまま一括適用したときに全プレハブがずれる。
    [SerializeField] string _searchFolder = DefaultSearchFolder;
    [SerializeField] float _margin = 1f;
    [SerializeField] float _slopeDegrees = 45f;
    [SerializeField] float _minThickness = 1f;
    [SerializeField] float _aboveGroundHeadroom = 0.35f;

    Vector2 _scroll;
    string _lastResult;

    [MenuItem("Tools/SpaceCasino/BuildObject/丸影サイズ再算出")]
    static void Open()
    {
        var window = GetWindow<BuildObjectShadowDecalResizer>("丸影サイズ再算出");
        window.Rescan();
    }

    void OnEnable()
    {
        // 1行の固定幅の合計は チェック18 + 名前200 + サイズ330 + 倍率120 + 沈み150 + ボタン50 = 868px。
        // スクロールバー・box の余白・要素間スペースを足すと 880 では右端のボタンが欠ける。
        minSize = new Vector2(1000, 320);
        if (string.IsNullOrEmpty(_searchFolder)) _searchFolder = DefaultSearchFolder;
        Rescan();
    }

    void OnGUI()
    {
        EditorGUILayout.HelpBox(
            "子に「" + ShadowNodeName + "」を持つプレハブを探し、メッシュの実寸(真上から見たシルエット)から丸影の大きさを算出します。\n" +
            "DecalProjector は ScaleInvariant なので、階層の縮尺を掛けたワールド実寸で計算します。\n" +
            "⚠ 既定では1つも選択されていません。適用したいプレハブだけチェックしてください" +
            "(pivot.z は物によってメートル単位で動くため、全選択のまま適用すると触るつもりのないプレハブの丸影まで作り替わります)。",
            MessageType.Info);

        using (new EditorGUILayout.HorizontalScope())
        {
            _searchFolder = EditorGUILayout.TextField("探索フォルダ", _searchFolder);
            if (GUILayout.Button("再スキャン", GUILayout.Width(100))) Rescan();
        }

        _margin = EditorGUILayout.Slider(
            new GUIContent("余白の係数", "1.0 でシルエットぴったり。大きくすると外側へ広がる"), _margin, 0.5f, 1.5f);
        _slopeDegrees = EditorGUILayout.Slider(
            new GUIContent("想定する最大斜度(度)", "投影ボックスの厚みを決める。斜面で丸影の縁が箱から出ると欠ける"), _slopeDegrees, 0f, 60f);
        _minThickness = EditorGUILayout.FloatField(
            new GUIContent("厚みの下限(m)", "平らな地面でも最低限これだけの厚みを持たせる"), _minThickness);
        _minThickness = Mathf.Max(0.01f, _minThickness);
        _aboveGroundHeadroom = EditorGUILayout.FloatField(
            new GUIContent("接地面より上の余裕(m)",
                "投影ボックスの上端を接地面のこの高さまでに抑える。大きすぎると自分の天面に自分の丸影が焼き付き、" +
                "小さすぎると斜面や球面のたわみで丸影の上り側が欠ける"), _aboveGroundHeadroom);
        _aboveGroundHeadroom = Mathf.Max(0f, _aboveGroundHeadroom);

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("この設定で再計算", GUILayout.Height(22))) Recalculate();
            if (GUILayout.Button("全選択", GUILayout.Width(80), GUILayout.Height(22)))
                foreach (Row row in _rows) row.Selected = row.Valid;
            if (GUILayout.Button("全解除", GUILayout.Width(80), GUILayout.Height(22)))
                foreach (Row row in _rows) row.Selected = false;
        }

        EditorGUILayout.Space();

        using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll))
        {
            _scroll = scroll.scrollPosition;

            foreach (Row row in _rows)
            {
                using (new EditorGUILayout.HorizontalScope("box"))
                {
                    using (new EditorGUI.DisabledScope(!row.Valid))
                        row.Selected = EditorGUILayout.Toggle(row.Selected && row.Valid, GUILayout.Width(18));

                    EditorGUILayout.LabelField(row.Name, GUILayout.Width(200));

                    if (!row.Valid)
                    {
                        EditorGUILayout.LabelField(row.Message);
                    }
                    else
                    {
                        EditorGUILayout.LabelField(
                            $"現在 {Format(row.CurrentSize)}  →  {Format(row.NewSize)}", GUILayout.Width(330));
                        EditorGUILayout.LabelField(
                            $"倍率 x{Ratio(row.CurrentSize.x, row.NewSize.x):0.00} / y{Ratio(row.CurrentSize.y, row.NewSize.y):0.00}",
                            GUILayout.Width(120));

                        // 大きさが変わらなくても pivot.z（投影ボックスの沈み込み）は動く。
                        // ここに出しておかないと「倍率 x1.00」の行で丸影が数メートル動いても一覧で気づけない。
                        EditorGUILayout.LabelField(
                            $"沈み {row.CurrentPivot.z:0.###} → {row.NewPivot.z:0.###}", GUILayout.Width(150));

                        if (GUILayout.Button("選択", GUILayout.Width(50)))
                            Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(row.Path);
                    }
                }
            }
        }

        EditorGUILayout.Space();

        using (new EditorGUI.DisabledScope(_rows.Count == 0))
        {
            if (GUILayout.Button("選択したものをプレハブへ適用", GUILayout.Height(26)))
                Apply();
        }

        if (!string.IsNullOrEmpty(_lastResult))
            EditorGUILayout.HelpBox(_lastResult, MessageType.None);
    }

    static string Format(Vector3 size) => $"{size.x:0.###} x {size.y:0.###} (厚み {size.z:0.###})";

    static float Ratio(float current, float updated) => Mathf.Approximately(current, 0f) ? 0f : updated / current;

    void Rescan()
    {
        _rows.Clear();
        _lastResult = null;

        if (!AssetDatabase.IsValidFolder(_searchFolder))
        {
            _lastResult = $"フォルダが見つかりません: {_searchFolder}";
            return;
        }

        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { _searchFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            Row row = Measure(path);
            if (row != null) _rows.Add(row);
        }

        _rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
    }

    void Recalculate()
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            Row updated = Measure(_rows[i].Path);
            if (updated == null) continue;

            // 選択状態はユーザーが触っているので引き継ぐ
            updated.Selected = _rows[i].Selected;
            _rows[i] = updated;
        }
    }

    /// <summary>
    /// プレハブ1件を計測します。丸影を持たないプレハブは null を返します。
    /// </summary>
    Row Measure(string path)
    {
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) return null;

        DecalProjector projector = FindShadowProjector(asset);
        if (projector == null) return null;

        var row = new Row
        {
            Path = path,
            Name = asset.name,
            CurrentSize = projector.size,
            CurrentPivot = projector.pivot,
        };

        // NPC の丸影は実行時に上書きされるので触らない
        if (asset.GetComponentInChildren<GroundShadowDecalCtrl>(true) != null)
        {
            row.Message = "GroundShadowDecalCtrl が実行時に上書きするため対象外";
            return row;
        }

        if (!TryComputeFootprint(asset.transform, projector, out Vector3 size, out Vector3 pivot, out string error))
        {
            row.Message = error;
            return row;
        }

        row.NewSize = size;
        row.NewPivot = pivot;
        row.Valid = true;
        return row;
    }

    static DecalProjector FindShadowProjector(GameObject root)
    {
        foreach (DecalProjector projector in root.GetComponentsInChildren<DecalProjector>(true))
        {
            if (projector.gameObject.name == ShadowNodeName) return projector;
        }

        return null;
    }

    /// <summary>
    /// メッシュの実寸から、丸影の size と pivot を求めます。
    ///
    /// プロジェクターのローカル軸(right / up / forward)へメッシュの頂点範囲を投影して求めるので、
    /// 丸影ノードがヨー回転していても、親が縮尺を持っていても正しい値になります。
    /// forward は投影方向(＝真下)で、size.z はその方向の箱の厚みです。
    /// </summary>
    bool TryComputeFootprint(Transform root, DecalProjector projector, out Vector3 size, out Vector3 pivot, out string error)
    {
        size = Vector3.zero;
        pivot = Vector3.zero;
        error = null;

        Transform projectorTransform = projector.transform;
        Vector3 right = projectorTransform.right;
        Vector3 up = projectorTransform.up;
        Vector3 forward = projectorTransform.forward;
        Vector3 origin = projectorTransform.position;

        // 投影方向がルートの真下を向いていないと、ここで求める幅は「真上から見たシルエット」ではなくなる
        if (Vector3.Dot(forward, -root.up) < 0.9f)
        {
            error = "DecalShadow が真下を向いていません(回転を確認してください)";
            return false;
        }

        float minRight = float.MaxValue, maxRight = float.MinValue;
        float minUp = float.MaxValue, maxUp = float.MinValue;
        bool any = false;

        foreach (Renderer renderer in CollectSilhouetteRenderers(root))
        {
            Mesh mesh = GetSharedMesh(renderer);
            if (mesh == null) continue;

            Bounds localBounds = mesh.bounds;
            Matrix4x4 localToWorld = renderer.transform.localToWorldMatrix;

            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 local = localBounds.center + Vector3.Scale(
                    localBounds.extents,
                    new Vector3(
                        (corner & 1) == 0 ? -1f : 1f,
                        (corner & 2) == 0 ? -1f : 1f,
                        (corner & 4) == 0 ? -1f : 1f));

                Vector3 offset = localToWorld.MultiplyPoint3x4(local) - origin;

                float r = Vector3.Dot(offset, right);
                float u = Vector3.Dot(offset, up);

                minRight = Mathf.Min(minRight, r);
                maxRight = Mathf.Max(maxRight, r);
                minUp = Mathf.Min(minUp, u);
                maxUp = Mathf.Max(maxUp, u);
                any = true;
            }
        }

        if (!any)
        {
            error = "メッシュが見つかりません";
            return false;
        }

        float width = (maxRight - minRight) * _margin;
        float depth = (maxUp - minUp) * _margin;

        // 斜面では、丸影の縁が箱から出ると欠ける。半幅 x tan(斜度) の2倍＝幅 x tan(斜度) が要る厚み
        float thickness = Mathf.Max(_minThickness, Mathf.Max(width, depth) * Mathf.Tan(_slopeDegrees * Mathf.Deg2Rad));

        // 接地面はルート原点(配置時に地表へ合わせる基準)。
        float toGround = Vector3.Dot(root.position - origin, forward);

        // ⚠️ 接地面を中心に上下へ厚みの半分ずつ伸ばすと、箱が地面の上へ thickness/2 も張り出す。
        //    thickness は「斜度 _slopeDegrees でも縁が欠けない厚み」＝ほぼ幅そのものなので、
        //    幅の広い物ほど上へ伸びる（ステージ 5.2m 幅なら地面の 2.6m 上まで）。
        //    その範囲に入った自分の天面・その上に置いた物・棚の下段に、自分の丸影が焼き付く。
        //    実測(Play Mode の同一フレーム A/B): ステージ天面 14,068px・平均輝度差 31.8/255。
        //    厚みは地面側に残したいので、箱の上端だけを接地面の _aboveGroundHeadroom 上までに抑える。
        float halfThickness = thickness * 0.5f;
        float pivotForward = toGround + Mathf.Max(0f, halfThickness - _aboveGroundHeadroom);

        size = new Vector3(Round(width), Round(depth), Round(thickness));
        pivot = new Vector3(
            Round((minRight + maxRight) * 0.5f),
            Round((minUp + maxUp) * 0.5f),
            Round(pivotForward));

        return true;
    }

    static float Round(float value) => Mathf.Round(value * 1000f) * 0.001f;

    /// <summary>
    /// シルエットの計測に使うレンダラーを集めます。LODGroup がある場合、LOD1 以降は
    /// 同じ形の簡略版なので数えません(同じ範囲を二重に測るだけで結果は変わらないが、
    /// 簡略版でシルエットが痩せている個体に引きずられるのを避ける)。
    /// </summary>
    static IEnumerable<Renderer> CollectSilhouetteRenderers(Transform root)
    {
        var skipped = new HashSet<Renderer>();

        foreach (LODGroup group in root.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] lods = group.GetLODs();
            for (int i = 1; i < lods.Length; i++)
            {
                foreach (Renderer renderer in lods[i].renderers)
                {
                    if (renderer != null) skipped.Add(renderer);
                }
            }
        }

        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (skipped.Contains(renderer)) continue;
            if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;

            yield return renderer;
        }
    }

    static Mesh GetSharedMesh(Renderer renderer)
    {
        if (renderer is SkinnedMeshRenderer skinned) return skinned.sharedMesh;
        return renderer.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
    }

    void Apply()
    {
        int applied = 0;
        var failures = new List<string>();

        foreach (Row row in _rows)
        {
            if (!row.Selected || !row.Valid) continue;

            GameObject contents = PrefabUtility.LoadPrefabContents(row.Path);
            try
            {
                DecalProjector projector = FindShadowProjector(contents);
                if (projector == null)
                {
                    failures.Add($"{row.Name}: {ShadowNodeName} が見つかりません");
                    continue;
                }

                // プレハブを開き直した状態で計測し直す。ウィンドウ上の値は設定変更で古くなっている場合がある
                if (!TryComputeFootprint(contents.transform, projector, out Vector3 size, out Vector3 pivot, out string error))
                {
                    failures.Add($"{row.Name}: {error}");
                    continue;
                }

                projector.size = size;
                projector.pivot = pivot;
                EditorUtility.SetDirty(projector);

                PrefabUtility.SaveAsPrefabAsset(contents, row.Path);
                applied++;

                Debug.Log($"[丸影サイズ再算出] {row.Name}: size {Format(row.CurrentSize)} → {Format(size)} / pivot {row.CurrentPivot} → {pivot}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        AssetDatabase.SaveAssets();
        Rescan();

        _lastResult = failures.Count == 0
            ? $"{applied} 件のプレハブへ適用しました。"
            : $"{applied} 件へ適用。失敗 {failures.Count} 件: {string.Join(" / ", failures)}";
    }
}
