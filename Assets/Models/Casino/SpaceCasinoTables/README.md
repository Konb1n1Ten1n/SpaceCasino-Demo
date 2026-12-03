# SpaceCasino 卓3種のFBX

PlayCard・ルーレット・チンチロの新しい描画モデルと専用衝突メッシュです。

- `FBX/`：描画用12本（4組×LOD0/1/2）、衝突専用9本、計21本。
- `Textures/`：実際の描画に使用する8枚。AI生成画像は使用していません。
- `Materials/`：URP/Lit材質5個。描画FBXのMaterial Remapへ割り当て済み。
- `Documentation/physics_manifest.json`：衝突メッシュ名、対応部品、静的/動的の区別、Convex指定。
- `Documentation/qa_isolated_physics.json`：制作時に隔離Unity 6000.3.19f1で行った物理検査の記録。本プロジェクトのゲーム動作検証ではありません。

## FBXの使い方

メートル・Scale 1。上方向はUnity Y、卓の長手はXです。LOD0のファイル名は `SC_PlayCard.fbx`・`SC_Roulette.fbx`・`SC_Chinchiro.fbx`・`SC_Chinchiro_Accessories.fbx`。各卓FBXのルートは床中央。ルーレットは卓・回転盤・球、チンチロ付属品は丼・サイコロ3個に分離しています。付属品FBXをチンチロ卓と同じルート位置に置くと卓上へ配置されます。LOD1/2は描画専用です。既存PlayCardの惑星レイアウトは長手がZなので、その組込み時はモデル側をY軸に90度回します。

今回の出力はFBX・テクスチャ・材質です。既存シーンやゲーム用Prefabの参照、ゲーム制御、席、UI、惑星重力、Physics設定は変更していません。FBXにRigidbodyやColliderコンポーネントは保存されないため、ゲーム用Prefabを組み立てる際に以下の構成が必要です。

| 衝突FBX | Unityでの構成 |
|---|---|
| SC_PlayCard_Collision / SC_Roulette_Collision / SC_Chinchiro_Collision | 固定。各メッシュに非凸MeshCollider |
| SC_RouletteRotor_Collision | 子88個の凸MeshCollider＋親Rigidbody 1個。Unity Y軸回転 |
| SC_ChinchiroBowl_Collision | 子97個の凸MeshCollider＋親Rigidbody 1個。丼も移動・回転可能 |
| SC_RouletteBall_Collision | 半径0.011mのSphereCollider＋Rigidbody。メッシュは位置確認用 |
| SC_ChinchiroDie1/2/3_Collision | 各1個の凸MeshCollider＋Rigidbody |

衝突メッシュは計194個・9,800三角形。丼・回転盤全体を1個のConvex MeshColliderにまとめると内部の空間が塞がります。描画部品は対応するRigidbodyの子にし、部品自身の原点を合わせてください。

検証済みの物理条件は1/120秒刻み、重力Y=-9.81m/s²、Bounce Threshold=0.1m/s、Contact Offset=0.0002m。球のSleep Threshold=0.000001、動的物体のSolver/Velocity Iterations=24/12です。Rigidbodyのスリープ・ソルバー等は実行時に適用する必要があります。最初の50Hz試験は一部失敗しており、固定刻みを変更した場合や惑星上では別途再検証してください。

設定済みの物理PrefabとRuntime補助コンポーネントは制作フォルダの `Physics/SpaceCasino_PhysicsColliders.unitypackage` にあります。今回はFBXとして出力し、そのパッケージやC#コードは本プロジェクトへ導入していません。

## 取り込み検証（2026-09-09）

Unity 6000.3.19f1 / URP 17.3.0の隔離環境とSpaceCasino本体で、21/21 FBXのメッシュ数・三角形数・寸法・Scale 1・描画UV2・5材質の参照を検証しました。FBX 21本とテクスチャ8枚は原本とSHA-256一致、GUID参照欠落0。詳細は `Documentation/qa_import.json`。本体のMCP Console取得はエラー0件です。ゲーム用Prefabの組込み・実ゲームの物理は今回の検査対象外です。

同じUnity/URP・Linear色空間の隔離シーンで3卓をレンダーし、テクスチャ・発光・部品配置を目視確認しました。確認画像は制作フォルダの `Previews/Unity/`。本番シーンの照明での表示確認ではありません。

既存シーンの保存確認で最初のMCP照会がタイムアウトしましたが、復旧後に今回のアセットだけを再取り込みして上記を確認しました。未保存のシーンを保存・破棄する操作は行っていません。

## クレジットと原本

銀河写真の表示には帰属表記が必要です。ゲーム内のクレジットへ [TEXTURE_CREDITS.md](Documentation/TEXTURE_CREDITS.md) の文面を反映してください。木目・布はCC0、銀河はESA/HubbleのCC BY 4.0です。

Blender原本と制作時の全検証記録：`作業用フォルダー`。Blenderの形状・UV・材質を変更した場合は、この原本から再出力します。

クレジット文書内の `source/vendor/` 等の原画・加工スクリプトへの参照は、この制作フォルダを基準にしています。
