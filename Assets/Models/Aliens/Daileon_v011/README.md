# ダイレオン v011

`Prefabs/Daileon.prefab` は材質、Generic Avatar、6動作のAnimator設定済み。
12,014三角形／24骨／1 SkinnedMeshRenderer・2材質。体2K、口内1K。
体はURP Complex Lit、口内は暗紫の宝石模様を保つURP Simple Lit。

`Animator.SetInteger("Action", value)` で切り替える。0=Idle、1=Walk、2=LookAround、3=Happy、4=Sad、5=Abducted。
全動作ループ、遷移0.2秒。Root Motion無効。歩行や持ち上げ位置はゲーム側で制御する。
Walkは1.6秒、想定移動速度約0.1583m/s。Abductedは4秒、その場の浮遊姿勢。

39個の `DQCorrect_*` BlendShapeはBlenderの体積保持変形を再現する補正で、クリップから自動設定される。
新しい任意の動作に対する補正は別途原本から再ベイクする。モデル・アニメーション圧縮は無効、スキンは4影響。
HeightとRoughnessは元マップとして同梱。描画にはBaseColor、Normal、SpecularGlossを使用。

2026-09-10検証：FBX再読込、Unityでの全6動作・2,598ポーズの境界、54ポーズのAnimator比較、6遷移が通過。
原本とのUnity変形差は最大0.153mm未満。

ゲーム用は `Assets/Prefabs/Aliens/pfb_mdl_Daileon.prefab`。`npcid_daileon` として
HomeSceneの通常NPC・カジノ惑星モブ、およびCasinoSceneの出現テーブルへ登録済み。
通常NPCの初出現条件は緑化320ポイント。初期保証枠は変更せず、既存の1～3体・再出現1時間を使用する。
CasinoSceneの抽選ウェイトは1（既存のウサギ3、スナゴン2は維持）。

ゲーム用 `Daileon_Game.controller` は `isWalk` / `isTiredWalk` / `isTired` と
`Happy` / `Capture` をNPCBrainから受け取り、6本の元クリップを再利用する。
追加のボーン追従や上下動は付けず、体積補正を維持する。Capture後はAbductedを保持する。
ゲーム用材質はフェード対応。体は既存の `SpaceCasino/Aliens/Bag Film` のComplex Lit互換パスを
深度書き込み有効で利用し、通常時に背面の結晶が透けて見える問題を防ぐ。
プレビュー用Prefab・Animator・元材質は保持している。

`Assets/SOdata/NPC/npcid_daileon/` に定義・条件・アイコン・会話CSV、
`Assets/Resources/NpcDialogue/npcid_daileonDialogue.asset` に対応する会話を配置。
会話は初期導入用7行・5言語（勧誘する／断る分岐と段階4用）。採掘報酬・時間・寿命は
ウサギの既存値を暫定採用し、詳細な種別バランスと長編会話は未調整。

原本：`作業用フォルダー`
詳細：同フォルダ `EXPORT_v001.md`。動画：`Daileon_Unity_v001.mp4`。
