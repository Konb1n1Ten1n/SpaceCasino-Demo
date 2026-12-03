# 服屋建築オブジェクトのテクスチャ出典

すべて **CC0（パブリックドメイン相当・クレジット表記不要・商用可・再配布可）**。
CC-BY など表記義務のある素材は使っていない。ライブハウステーマと同じ3点を使い回している
（`Assets/Models/Decorations/LiveHouse/Textures/` からコピー）。

| ファイル | 出典 | ライセンス | 取得日 |
|---|---|---|---|
| `brown_planks_09_diff_1k.jpg` / `_rough_` / `_nor_gl_` / `_arm_` | Poly Haven「Brown Planks 09」 <https://polyhaven.com/a/brown_planks_09> | CC0 | 2026-08-18 |
| `metal_plate_diff_1k.jpg` / `_rough_` / `_nor_gl_` / `_arm_` | Poly Haven「Metal Plate」 <https://polyhaven.com/a/metal_plate> | CC0 | 2026-08-18 |
| `denim_fabric_diff_1k.jpg` / `_rough_` / `_nor_gl_` / `_arm_` | Poly Haven「Denim Fabric」 <https://polyhaven.com/a/denim_fabric> | CC0 | 2026-08-18 |

## 使い分け（Blender 側のマテリアル）

| マテリアル | ベース | タイリング | 服屋での用途 |
|---|---|---|---|
| `M_Wood` | brown_planks_09 | 1.0 | ミシン台・カウンター本体・平台の胴と天板・試着室の床・ベンチ・姿見 |
| `M_Metal_Dark` | metal_plate（彩度0.10・暗色） | 6.0 | 試着室の壁・ロール棚のフレーム・カウンターの凹パネル・平台のスカート |
| `M_Metal_Chrome` | metal_plate（彩度0.05・明色） | 4.5 | 金具・取っ手・フック・鏡面・レジ筐体・ロールの巻き軸 |
| `M_Plastic_Black` | metal_plate（彩度0.05・ほぼ黒） | **9.0** | ミシン頭部・キャスター・レジのキー |
| `M_Fabric` | denim_fabric（彩度0.10・青灰） | 3.0 | 生地ロール・たたみ服・カーテン・ベンチのクッション |
| `M_Paper` | denim_fabric（彩度0.08・生成り） | 3.2 | 生成り色の生地ロールとたたみ服 |
| `M_Accent_Red` | denim_fabric（彩度0.10・赤） | 3.4 | 赤い生地ロールとたたみ服 |
| `M_Emissive_Cyan` / `M_Emissive_Warm` | テクスチャなし | － | 発光部だけ単色 |

⚠ `metal_plate` は**縞鋼板**。粗いタイリングで貼るとダイヤ柄が丸見えになる。
ミシン頭部のような塗装面は **9.0** まで刻んで質感だけ残している（EEVEE プレビューで発覚）。

## Unity 側で必要になる作業

- `arm` は Poly Haven の並び（**R=AO / G=Roughness / B=Metallic**）。URP Lit が読むのは
  **R=Metallic / G=AO / A=Smoothness** なので**そのままでは使えない**。詰め替えるか、
  個別マップ（rough を反転して smoothness）から作り直すこと。
- Base Color 以外（nor / rough / arm）は **sRGB を切る**（Non-Color）。
- Normal は OpenGL 系（`nor_gl`）なので **グリーンチャンネルの反転は不要**。
- **`M_Metal_Chrome` は Blender の EEVEE プレビューでは真っ黒に見える**（metallic=1 で
  スクリーンスペース反射しか無いため）。Unity では反射プローブが入るので明るい金属になる。
  レジ筐体はこのマテリアルなので、**白っぽい金属**として作ること。
