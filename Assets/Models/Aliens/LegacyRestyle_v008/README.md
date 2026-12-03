# スネーゴン・うさぎ星人の承認版（2026-09-11）

`Prefabs/Snagon.prefab` と `Prefabs/RabbitAlien.prefab` は、URP Lit材質・Generic Avatar・6動作を設定したモデル用Prefab。
`Animator.SetInteger("Action", value)` で動作を選択する。

| Action | 動作 | スネーゴン | うさぎ星人 |
|---|---|---|---|
| 0 | Idle | 4秒 | 4秒 |
| 1 | Walk | 1.333333秒 | 1.6秒・2回の跳躍 |
| 2 | LookAround | 5秒 | 5秒 |
| 3 | Happy | 3秒 | 3秒・3回の跳躍 |
| 4 | Sad | 4秒 | 4秒 |
| 5 | Abducted | 4秒 | 4秒 |

全動作ループ、遷移0.15秒、Root Motion無効。その場の動作で、移動や捕獲時の持ち上げ位置はゲーム側で制御する。
スネーゴンは口なし・上下の瞼、腹部ウェイト修正、着地直後の脚の切り替えを反映。
うさぎ星人は黄色い耳の根元と口元の修正、高い跳躍、強めの喜びを反映。

- スネーゴン: 15,472三角形、34骨、9 SkinnedMeshRenderer。
- うさぎ星人: 11,678三角形、21骨、5 SkinnedMeshRenderer。
- 各1材質。2KのBaseColor、Normal、MetallicSmoothnessを使用。Roughnessは制作元マップ。
- MetallicSmoothnessはR=0、G=1、B=0、A=1-Roughness。
- アニメーション圧縮なし、resampleCurves=false、FBXは0.25フレーム間隔でベイク。
- スキン最大4影響。全アクションを含めて描画境界を設定。

検証: 全12クリップ・1,300ポーズの境界計算、Blenderとの108ポーズの頂点照合。
サンプル頂点の最大変形差はスネーゴン0.00555mm、うさぎ星人0.05305mm。
Animatorで108ポーズと12状態への遷移を別途確認。PrefabのAvatarは両方有効。

2026-09-12: 既存ゲーム用 `Assets/Prefabs/Aliens/pfb_mdl_Snagon.prefab` と `pfb_mdl_Rabbit.prefab` に接続済み。新しい `Animation/*_Game.controller`、捕獲フェード用 `Materials/*_Game.mat`、注視リグ・当たり判定を設定した。移動速度はSnagon 0.23076923 m/s、Rabbit 0.11 m/s。旧モデル用の追加跳躍は外し、承認済みアクションをそのまま再生する。詳細と未検証範囲は `Docs/NPC_LatestModels_20260912_Import.md`。本編Playによる一連の統合操作は未検証。

編集原本:
`作業用フォルダー`

書き出し派生・QA・動画:
同フォルダの親にある `UnityExport_v001/`。原本はSHA256一致で保持。
