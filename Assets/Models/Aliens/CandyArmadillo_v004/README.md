# CandyArmadillo v004

## 最新反映（2026-09-12）

Personality_v001の承認済みアクションへFBXを更新。移動周期は1.333333秒、ゲームの移動速度は0.20660378 m/s。全クリップを120Hzで出力し、モデル用・ゲーム用Prefabの描画境界を更新済み。形状・UV・材質原本は維持。現在の仕様と検証結果は `Docs/NPC_LatestModels_20260912_Import.md` を参照。以下は以前の導入・書き出し時点の履歴で、旧速度や検証値を含む。


## ゲームNPC登録（2026-09-10）

ゲーム配置には `Assets/Prefabs/Aliens/pfb_mdl_CandyArmadillo.prefab` を使う。下記の `Prefabs/CandyArmadillo.prefab` は引き続きアート確認用。既存の形状・骨格・クリップ・材質原本は保持している。

- 定義: `Assets/SOdata/NPC/npcid_candyarmadillo/CandyArmadilloData.asset`。専用Condition・アイコン・会話CSVも同フォルダ。
- HomeSceneの通常出現、カジノ惑星の装飾モブ、CasinoSceneの抽選、会話データリストに登録。
- 初出現は自分で建てた緑化ポイント320以上。出現後の保持・捕獲後の再出現は既存ルール（1～3体、クールダウン3,600秒）。新規セーブの初期保証枠には追加しない。
- カジノ抽選重み1。移動速度0.15 m/s。未指定の採掘バランスはダイレオン（元はウサギ）の範囲を暫定継承：40～50チップ、100～120秒、稼働限界48時間～56時間59分59秒。
- ゲーム用Animator `Animations/CandyArmadillo_Game.controller` は `isWalk / isTiredWalk / isTired` と `Happy / Capture` を使用。Idle→LookAroundは自動、Happyは再生後に復帰。Captureはその場のAbductedを保持し、上昇と消去は既存捕獲処理が担当。疲労移動は通常移動クリップを共用。
- 移動用カプセルと会話用トリガーは別。低速移動の停止を避けるため、4種共用の `Assets/Prefabs/Aliens/Physics/PM_Npc4_LowFriction.physicMaterial`（摩擦0.04 / Minimum）と同じ摩擦補助係数を設定。NPC間の回避力も低速向けに調整。
- `Materials/*_Game.mat` は捕獲フェード用。既存の `SpaceCasino/Aliens/Bag Film` シェーダー（URP Complex Litの照明パス）と深度書込みを使い、Normal等を継承。完全透明にするためPreserve SpecularはOFF。別の半透明物との描画順は引き続き制約がある。
- 影はゲーム用の接地丸影デカールで表現する。元のアート用材質と異なり、ゲーム用材質にはShadowCasterがなく、モデル形状に沿った影を地形や他の物体へ投影しない。
- 導入会話は7行、JP/EN/CN/RU/KO。S1～S3は依頼を受ける／断る分岐、S4は散歩用の会話。長編会話・翻訳のネイティブ校正は別途。
- 丸まり3クリップは既存FBXとアート用Animatorに保持。通常徘徊へ自動挿入する挙動は今回追加していない。

検証の実測と未検証範囲は外部制作フォルダ `作業用フォルダー` の記録を参照。

以下はモデル書き出し時点の記録。そこで「ゲーム連携未検証」とある箇所は過去の検証範囲を表す。

承認済みの外見・リグ・9アクションをゲーム用に書き出した独立したNPCアセット。
`Prefabs/CandyArmadillo.prefab` を使用する。ゲーム内のNPC登録、スポーン、捕獲処理への接続は別工程。

- 通常姿勢の高さ 1.35 m、16,106三角形、23ボーン、最大2ウェイト、7 BlendShape。
- 1 SkinnedMeshRenderer / 1マテリアル。Generic、Root Motion無効、階層を保持。
- FBXは120 Hzで評価した9 take。ゲーム側の再生速度は各クリップの秒数に従う。
- `Animations/CandyArmadillo.controller` の整数パラメーター `Action` で切り替える。

| Action | 状態 | 秒 | ループ |
|---:|---|---:|---|
| 0 | Idle | 4.0 | ○ |
| 1 | Walk | 1.8 | ○ |
| 2 | LookAround | 4.4 | — |
| 3 | Happy | 3.2 | — |
| 4 | Sad | 4.0 | — |
| 5 | Abducted | 4.0 | ○ |
| 6 | RollUp | 2.4 | — |
| 7 | CurledIdle | 3.0 | ○ |
| 8 | Unroll | 2.4 | — |

遷移時間は0.2秒。単発アクションは終端姿勢で止まり、自動でIdleへ戻らない。
丸まりは `6 → 終了後7 → 8 → 終了後0` の順で呼び出す。
同じ単発アクションの再始動には `Animator.Play("Base Layer.RollUp", 0, 0f)` などを用いる。
Abductedはその場で持ち上げられる姿勢を再生する。上昇位置はゲーム側の外側Transformで制御する。

## マテリアル

URP標準の **Complex Lit / Specular**。2,048²のBaseColor、Normal（+Y）、Height、Mask、SpecularGloss、ClearCoatを使用。
MaskはR=非金属0、G=局所的な鱗の陰影、B=未使用、A=Smoothness。
SpecularGlossはRGB=反射色・A=Smoothness、ClearCoatはR=被膜量・G=被膜Smoothness。
色テクスチャ以外はLinearで取り込む（SpecularGlossのRGBのみsRGB）。
現在の配線ではMaskのGのみを使用し、SmoothnessはSpecularGlossのAから読む。
反射色はSpecularGlossのRGBが本体で、`_SpecColor` はマップを無効にした場合の予備値。

殻が閉じた時に顔・手足の影が残らないよう、立ち姿の接触AOは使用しない。
高さ由来の浅い鱗の陰影のみMaskへ格納し、可動部同士の影はレンダラー側に任せる。
URP標準シェーダーのため、Blenderの微弱な皮下散乱は再現していない。照明による色調差は生じる。

## 検証

- FBX再取り込み: 103ポーズ、原本との最大頂点差0.00219 mm。
- Unity 6000.3.19f1: 103ポーズ、最大頂点差0.103 mm。ごく小さいスキン重みはUnityの最小値0.001で省略される。
- Animator経由81ポーズ、9状態のパラメーター遷移確認。885フレームでRoot位置と変形境界を検査。
- Boundsは全アクションを含め、サイズに0.08 mの余裕を追加。原点は移動しない。
- Unityの19静止画で通常・閉殻状態の前後左右上下と各アクションを目視確認。
- 編集用プレビューで検証。ゲーム本編のPlay Mode、実機ビルド、ゲーム内NPC制御は未検証。

原本・制作スクリプト・詳細検証データ:
`作業用フォルダー`
原本: `CandyArmadillo_Actions_v004.blend`（SHA-256 `564c57f9a38e4ee466ed4e7535332bb450a02e5c8eacc6b5607b5399b9d7a6a8`）。
