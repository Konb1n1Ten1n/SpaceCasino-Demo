# 袋おばけ BagGhost v009

## 最新反映（2026-09-12）

Personality_v001の承認済みアクションへFBXを更新。移動周期は1.8秒、ゲームの移動速度は0.21333334 m/s。全クリップを120Hzで出力し、モデル用・ゲーム用Prefabの描画境界を更新済み。形状・UV・材質原本は維持。現在の仕様と検証結果は `Docs/NPC_LatestModels_20260912_Import.md` を参照。以下は以前の導入・書き出し時点の履歴で、旧速度や検証値を含む。


## ゲームNPC登録（2026-09-10）

ゲーム配置には `Assets/Prefabs/Aliens/pfb_mdl_BagGhost.prefab` を使う。下記の `Prefabs/BagGhost.prefab` は引き続きアート確認用。既存の形状・骨格・クリップ・材質原本は保持している。

- 定義: `Assets/SOdata/NPC/npcid_bagghost/BagGhostData.asset`。専用Condition・アイコン・会話CSVも同フォルダ。
- HomeSceneの通常出現、カジノ惑星の装飾モブ、CasinoSceneの抽選、会話データリストに登録。
- 初出現は自分で建てた緑化ポイント320以上。出現後の保持・捕獲後の再出現は既存ルール（1～3体、クールダウン3,600秒）。新規セーブの初期保証枠には追加しない。
- カジノ抽選重み1。移動速度0.16 m/s。未指定の採掘バランスはダイレオン（元はウサギ）の範囲を暫定継承：40～50チップ、100～120秒、稼働限界48時間～56時間59分59秒。
- ゲーム用Animator `Animations/BagGhost_Game.controller` は `isWalk / isTiredWalk / isTired` と `Happy / Capture` を使用。Idle→LookAroundは自動、Happyは再生後に復帰。Captureはその場のAbductedを保持し、上昇と消去は既存捕獲処理が担当。疲労移動は通常移動クリップを共用。
- 移動用カプセルと会話用トリガーは別。低速移動の停止を避けるため、4種共用の `Assets/Prefabs/Aliens/Physics/PM_Npc4_LowFriction.physicMaterial`（摩擦0.04 / Minimum）と同じ摩擦補助係数を設定。NPC間の回避力も低速向けに調整。
- `Materials/*_Game.mat` は捕獲フェード用。既存の `SpaceCasino/Aliens/Bag Film` シェーダー（URP Complex Litの照明パス）と深度書込みを使い、Normal等を継承。完全透明にするためPreserve SpecularはOFF。別の半透明物との描画順は引き続き制約がある。
- 導入会話は7行、JP/EN/CN/RU/KO。S1～S3は依頼を受ける／断る分岐、S4は散歩用の会話。長編会話・翻訳のネイティブ校正は別途。
- 袋底の約0.25mの浮遊高はモデル内の位置をそのまま使用。浮遊に足音は付けない。

検証の実測と未検証範囲は外部制作フォルダ `作業用フォルダー` の記録を参照。

以下はモデル書き出し時点の記録。そこで「ゲーム連携未検証」とある箇所は過去の検証範囲を表す。

承認済みBlender v009から作成した、モデル用Prefabと6アクション。ゲームのNPC登録・スポーン・捕獲処理への接続は別工程。

`Prefabs/BagGhost.prefab` を配置し、Animatorの整数 `Action` で動きを選ぶ。Root MotionはOFF。顔はプリントで固定。

| Action | 状態 | 秒 | ループ |
|---:|---|---:|---|
| 0 | Idle：待機 | 4.0 | あり |
| 1 | Float：浮遊移動 | 2.4 | あり |
| 2 | LookAround：見回す | 4.4 | なし |
| 3 | Happy：喜ぶ | 3.2 | なし |
| 4 | Sad：落ち込む | 4.0 | なし |
| 5 | Abducted：吸い上げ中 | 4.0 | あり |

Any Stateから0.2秒で遷移する。単発の終了後はその終端姿勢を保持するので、継続待機へ戻す側でAction=0を設定する。移動・吸い上げの移送はゲーム側でPrefab全体へ与える。布の物理シミュレーションではなく、ボーンによる遅れた揺れを焼き込んでいる。

## モデル・材質

- 11,004三角形、16ボーン、最大4ウェイト、1メッシュ・1材質。高さ約1.198m、静止時の底は地面から約0.25m。Prefabの倍率は1。
- Generic、Rootノード=`Root`、resampleCurves=false、アニメーション圧縮OFF。FBXベイク60Hz、元アクション30fps。
- 材質は `SpaceCasino/Aliens/Bag Film`。URP Complex Litの照明パスを使い、深度書き込みをForceEnabledにして袋の内壁が外へ重なって描かれるのを防ぐ。Depth WriteをAutoへ戻すと内壁の重なりが再発する。
- BaseColorはRGBを原本から保持し、Aに薄い端の透けを追加。Blend=Alpha・Preserve Specularを使用し、Shader内で拡散成分へAlphaを乗算する。NormalはOpenGL +Y、強度0.85。SpecularGlossはRGBが反射色・AがSmoothness、ClearCoatはRが量・GがSmoothness。
- BaseColorとSpecularGlossはsRGB ON。Normal・ClearCoat・HeightはsRGB OFF。全マップ2K、MipMapあり。Heightは原本データとして保持し、原本と同じくParallaxには接続していない。
- `_SpecColor` はマップ未使用時の予備値。実際の反射色はSpecularGlossを使う。
- 透けは被覆率による近似で、物理的な屈折・皮下散乱は含まない。深度を書き込むため、別の半透明オブジェクトとの重なりには制約がある。ShadowCasterはなし。

## 検証記録

- 実際に読み込まれたURPは17.3.0（Unity 6000.3.19f1）。manifest要求値17.4.0での検証ではない。
- Unityで原本の72姿勢と照合：最大差0.000125123173m（約0.125mm）。
- Animatorの6遷移成功。直接クリップ評価との54姿勢比較は最大0.000000240274m。
- 120Hz・2,646時点でRoot移動0。保存した描画境界のはみ出し0、最小余裕約0.04m。
- Blender編集原本は `作業用フォルダー`。
- 出力原本・QA JSON・確認画像・動画は同フォルダの `Export/v001/`、`qa/`、`previews/unity_v001/` と `EXPORT.md` に記録。
- Play Mode、本編のNPC連携、製品ビルド、多数個体の性能は未検証。
