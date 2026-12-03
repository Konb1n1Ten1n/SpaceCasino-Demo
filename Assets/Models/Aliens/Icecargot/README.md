# アイスカルゴ — Unity用アセット

## 最新反映（2026-09-12）

Personality_v001の承認済みアクションへFBXを更新。移動周期は1.6秒、ゲームの移動速度は0.15 m/s。全クリップを120Hzで出力し、モデル用・ゲーム用Prefabの描画境界を更新済み。形状・UV・材質原本は維持。現在の仕様と検証結果は `Docs/NPC_LatestModels_20260912_Import.md` を参照。以下は以前の導入・書き出し時点の履歴で、旧速度や検証値を含む。


## ゲームNPC登録（2026-09-10）

ゲーム配置には `Assets/Prefabs/Aliens/pfb_mdl_Icecargot.prefab` を使う。下記の `Prefabs/Icecargot.prefab` は引き続きアート確認用。既存の形状・骨格・クリップ・材質原本は保持している。

- 定義: `Assets/SOdata/NPC/npcid_icecargot/IcecargotData.asset`。専用Condition・アイコン・会話CSVも同フォルダ。
- HomeSceneの通常出現、カジノ惑星の装飾モブ、CasinoSceneの抽選、会話データリストに登録。
- 初出現は自分で建てた緑化ポイント320以上。出現後の保持・捕獲後の再出現は既存ルール（1～3体、クールダウン3,600秒）。新規セーブの初期保証枠には追加しない。
- カジノ抽選重み1。移動速度0.12 m/s。未指定の採掘バランスはダイレオン（元はウサギ）の範囲を暫定継承：40～50チップ、100～120秒、稼働限界48時間～56時間59分59秒。
- ゲーム用Animator `Animations/Icecargot_Game.controller` は `isWalk / isTiredWalk / isTired` と `Happy / Capture` を使用。Idle→LookAroundは自動、Happyは再生後に復帰。Captureはその場のAbductedを保持し、上昇と消去は既存捕獲処理が担当。疲労移動は通常移動クリップを共用。
- 移動用カプセルと会話用トリガーは別。低速移動の停止を避けるため、4種共用の `Assets/Prefabs/Aliens/Physics/PM_Npc4_LowFriction.physicMaterial`（摩擦0.04 / Minimum）と同じ摩擦補助係数を設定。NPC間の回避力も低速向けに調整。
- `Materials/*_Game.mat` は捕獲フェード用。既存の `SpaceCasino/Aliens/Bag Film` シェーダー（URP Complex Litの照明パス）と深度書込みを使い、Normal等を継承。完全透明にするためPreserve SpecularはOFF。別の半透明物との描画順は引き続き制約がある。
- 影はゲーム用の接地丸影デカールで表現する。元のアート用材質と異なり、ゲーム用材質にはShadowCasterがなく、モデル形状に沿った影を地形や他の物体へ投影しない。
- 導入会話は7行、JP/EN/CN/RU/KO。S1～S3は依頼を受ける／断る分岐、S4は散歩用の会話。長編会話・翻訳のネイティブ校正は別途。
- Slideを歩行パラメーターへ接続。手足のない滑走なので足音は付けない。

検証の実測と未検証範囲は外部制作フォルダ `作業用フォルダー` の記録を参照。

以下はモデル書き出し時点の記録。そこで「ゲーム連携未検証」とある箇所は過去の検証範囲を表す。

制作原本: `作業用フォルダー`。
書き出し: 2026-09-09。8,040三角形・12ボーン・最大4影響・2材質・全高約1m。正面はUnityの+Z。

## 使用するアセット

- `Prefabs/Icecargot.prefab`：モデルとAnimator。NPCBrainやNpcDataSOへの登録は含めない。
- `Icecargot.fbx`：Generic Avatar、6アクションクリップを内包。
- `Animations/Icecargot.controller`：整数パラメーター `Action` で切替。初期値0。
- `Materials/`：URP/Lit 2材質。`Textures/`：Body/Cone各4枚、計8枚の2K PNG。

| Action | 状態 | 秒数 | ループ |
|---:|---|---:|---|
| 0 | Idle | 4.0 | 有 |
| 1 | Slide | 2.0 | 有 |
| 2 | LookAround | 4.4 | 無 |
| 3 | Happy | 3.0 | 無 |
| 4 | Sad | 4.0 | 無 |
| 5 | Abducted | 4.0 | 有 |

切替は0.2秒のブレンド。単発クリップは最後の通常姿勢を保持するため、終了後は呼び出し側でAction=0へ戻す。ゲームのNPC定義へ接続する際は、既存のNpcDataSOのパラメーター設定方式に合わせる。

全クリップが位置を動かさないその場再生。AnimatorのApply Root MotionはOFF。Slideの前進・Abductedの上昇下降はゲーム側が担当する。Abductedは空中姿勢で始まり、全身の傾きを含む。取り込み開始・着地の専用クリップはない。

## 書き出しと質感

作者用の骨構造とは別に、出力用ではRootの下に11本の変形骨を直接並べて全フレームをベイクした。Blender特有のスケール継承とSquashドライバーの結果を、通常の位置・回転・スケールへ変換するため。作者用原本は保持している。

FBXはScale=1、FBX Unit Scale、-Z Forward/Y Up、Apply Transform OFF、Leaf Bones OFF、全アクション・1フレーム刻み・Simplify=0。UnityはGeneric、圧縮OFF、Custom skin weights・最大4・最小重み0.001（インポーターの実値）。法線・接線を取り込む。描画境界は全648フレームの形状を囲み、各辺に余白を追加した。

MaskのRはMetallic、GはAO、AはSmoothness。BaseColorのみsRGB、それ以外はLinear。NormalはOpenGL。微細な凹凸はNormalとHeight/Parallax、濡れた艶はSmoothnessで表現する。実ディスプレイスメントは使わない。Unity側でBody/ConeのSmoothness倍率を0.85/0.55に調整。Blenderの表面下散乱・コートのノードはURP/Litへ移していない。

## 検証

- FBX再読込: 6メッシュ・8,040三角形・12ボーン・6クリップ。原本との最大頂点差約0.0363mm（54姿勢）。
- Unity取込: 全高0.9999975m、最大4影響。原本との最大頂点差約0.3846mm（54姿勢、許容0.5mm）。
- Animator: 全6状態へのAction切替、位置固定、54姿勢を検査。直接クリップ評価との差は最大約0.00027mm。
- 描画境界: 648フレームで計測。URPで7枚レンダーし、正面寄り・吸い上げ・側面の見た目を確認。
- 編集中のHomeSceneは保存・変更していない。実ゲームでのスポーン、会話、捕獲イベントとの接続、Play Mode/ビルドは未検証。

詳しいJSONと制作・検証スクリプトは制作原本フォルダの `qa/` と `source/`。Unity側のモデルフォルダだけで依存は完結しており、これらの外部検証ファイルは実行時に不要。
