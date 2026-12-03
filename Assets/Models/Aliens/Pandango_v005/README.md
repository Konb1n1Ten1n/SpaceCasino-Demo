# パンダンゴ v005 / Unity用 v001

## 最新反映（2026-09-12）

Personality_v001の承認済みアクションへFBXを更新。移動周期は1.2秒、ゲームの移動速度は0.25157234 m/s。全クリップを120Hzで出力し、モデル用・ゲーム用Prefabの描画境界を更新済み。形状・UV・材質原本は維持。現在の仕様と検証結果は `Docs/NPC_LatestModels_20260912_Import.md` を参照。以下は以前の導入・書き出し時点の履歴で、旧速度や検証値を含む。


## ゲームNPC登録（2026-09-10）

ゲーム配置には `Assets/Prefabs/Aliens/pfb_mdl_Pandango.prefab` を使う。下記の `Prefabs/Pandango.prefab` は引き続きアート確認用。既存の形状・骨格・クリップ・材質原本は保持している。

- 定義: `Assets/SOdata/NPC/npcid_pandango/PandangoData.asset`。専用Condition・アイコン・会話CSVも同フォルダ。
- HomeSceneの通常出現、カジノ惑星の装飾モブ、CasinoSceneの抽選、会話データリストに登録。
- 初出現は自分で建てた緑化ポイント320以上。出現後の保持・捕獲後の再出現は既存ルール（1～3体、クールダウン3,600秒）。新規セーブの初期保証枠には追加しない。
- カジノ抽選重み1。移動速度0.15833333 m/s。未指定の採掘バランスはダイレオン（元はウサギ）の範囲を暫定継承：40～50チップ、100～120秒、稼働限界48時間～56時間59分59秒。
- ゲーム用Animator `Animations/Pandango_Game.controller` は `isWalk / isTiredWalk / isTired` と `Happy / Capture` を使用。Idle→LookAroundは自動、Happyは再生後に復帰。Captureはその場のAbductedを保持し、上昇と消去は既存捕獲処理が担当。疲労移動は通常移動クリップを共用。
- 移動用カプセルと会話用トリガーは別。低速移動の停止を避けるため、4種共用の `Assets/Prefabs/Aliens/Physics/PM_Npc4_LowFriction.physicMaterial`（摩擦0.04 / Minimum）と同じ摩擦補助係数を設定。NPC間の回避力も低速向けに調整。
- `Materials/*_Game.mat` は捕獲フェード用。既存の `SpaceCasino/Aliens/Bag Film` シェーダー（URP Complex Litの照明パス）と深度書込みを使い、Normal等を継承。完全透明にするためPreserve SpecularはOFF。別の半透明物との描画順は引き続き制約がある。
- 影はゲーム用の接地丸影デカールで表現する。元のアート用材質と異なり、ゲーム用材質にはShadowCasterがなく、モデル形状に沿った影を地形や他の物体へ投影しない。
- 導入会話は7行、JP/EN/CN/RU/KO。S1～S3は依頼を受ける／断る分岐、S4は散歩用の会話。長編会話・翻訳のネイティブ校正は別途。

検証の実測と未検証範囲は外部制作フォルダ `作業用フォルダー` の記録を参照。

以下はモデル書き出し時点の記録。そこで「ゲーム連携未検証」とある箇所は過去の検証範囲を表す。

ユーザー承認済みの口元修正版 `Pandango_Actions_v005.blend` から出力。旧不採用モデルは制作フォルダ側の `AlienNPCs_20260909/Pandango/` に履歴として保持している。Unityでは本フォルダを更新先とし、次回の修正でもGUIDを保つ。

- 使用Prefab: `Prefabs/Pandango.prefab`。Generic Avatar / Animatorを設定済み。アイスカルゴと同じAlwaysAnimate。ゲームへの統合時に群衆向けのカリング設定を決める。
- 9,854三角形、1 SkinnedMeshRenderer、1材質。UnityのUV・法線境界分割後は6,558頂点。10骨（Rootを含む）、最大3ウェイト。
- 耳上まで1.5m、串先を含むレスト姿勢の高さ1.64351261m。外側Transform scaleは1。
- `Animator.SetInteger("Action", n)` で切り替え。Any Stateから0.2秒で遷移、同じ状態には再遷移しない。単発動作は末尾で保持されるので、再生後に呼び出し側から0（Idle）へ戻す。

| n | 状態 | 秒 | ループ |
|---|---|---|---|
| 0 | Idle | 4.0 | 有 |
| 1 | Walk | 1.6 | 有 |
| 2 | LookAround | 4.4 | 無 |
| 3 | Happy | 3.2 | 無 |
| 4 | Sad | 4.0 | 無 |
| 5 | Abducted | 4.0 | 有 |

`applyRootMotion=false`。Abductedは吊られて揺れるその場の動作。上昇位置・捕獲処理・NPCデータ・スポーン登録・コライダーはゲーム側で組み込む後続工程。本Prefabには含めない。

## 材質

URP/LitのSpecular workflow。2048四方のBaseColor、Normal（+Y）、Height、Mask、SpecularGlossを使用。BaseColor/SpecularGlossのみsRGB。MaskのGがAO、SpecularGlossのRGBが反射率、AがSmoothness。Heightは微細な視差表現（0.001）。

元Blenderの薄いSSSは標準URP/Litでは再現せず、色・法線・粗さ・反射率で近似している。ゲーム照明で艶の見え方は変わる。材質を変えず1枚のUVアトラスへ統合したBlender比較レンダと、URPプレビューを目視確認済み。

Height原本は16bit RGBA（約9.27MB）で、GPUでは圧縮される。保管容量の削減は後続の最適化候補。`_Parallax=0.001`はInspectorスライダーの下限0.005より小さいため、GUIで値を変更するときは過大な凹凸に注意する。

## 取り込み設定と検証（2026-09-09）

- FBX: Generic / CreateFromThisModel、Root motion node=Root、アニメ圧縮Off、`resampleCurves=false`、Import normals/tangents、SkinWeights=Custom・最大4・最小0.001。Unityで再サンプリングするとフレーム間の目の変形が約1mmずれるため、FBXの補間を保持する。
- 制作用リグのスケール継承を、Root直下の変形骨へ30fpsでベイク。元の制作ファイルは変更していない。
- FBX再読込: 54姿勢の表面差は最大0.029721mm。
- Unity: 静止メッシュ対応付け最大0.000376mm、54姿勢をBlender評価頂点と突き合わせた最大差0.041603mm。6クリップの尺とループ一致、Avatar有効。
- Animatorと直接Clipの54姿勢比較: 最大0.000563mm。Actionパラメータで6状態に到達。
- 全642フレームを含む境界をPrefabに保存（rootBone座標系、全幅に0.08mの余裕）。再読込後の境界外距離0m。Root移動0m、0.1mの異常注入で検査が検出することも確認。
- PreviewRenderUtilityの別シーンで確認。HomeSceneは編集・保存せず、Play Modeを開始/終了していない。実ゲームでのNPC制御は未検証。

原本・再生成スクリプト・QA JSON・画像: `作業用フォルダー`。Unity書出物は `Export/v001/`。
