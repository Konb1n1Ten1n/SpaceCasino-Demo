# ライブハウス建築オブジェクトのテクスチャ出典

すべて **CC0（パブリックドメイン相当・クレジット表記不要・商用可・再配布可）** か自作。
CC-BY など表記義務のある素材は使っていない。

| ファイル | 出典 | ライセンス | 取得日 |
|---|---|---|---|
| `brown_planks_09_diff_1k.jpg` / `_rough_` / `_nor_gl_` / `_arm_` | Poly Haven「Brown Planks 09」 <https://polyhaven.com/a/brown_planks_09> | CC0 | 2026-08-18 |
| `metal_plate_diff_1k.jpg` / `_rough_` / `_nor_gl_` / `_arm_` | Poly Haven「Metal Plate」 <https://polyhaven.com/a/metal_plate> | CC0 | 2026-08-18 |
| `denim_fabric_diff_1k.jpg` / `_rough_` / `_nor_gl_` / `_arm_` | Poly Haven「Denim Fabric」 <https://polyhaven.com/a/denim_fabric> | CC0 | 2026-08-18 |
| `tex_LiveHouse_Flyers.png` | **自作**（架空文字＋抽象柄・5×4=20コマのアトラス） | プロジェクト所有 | 2026-08-18 |

## 使い分け

| Blender のマテリアル | ベース | 備考 |
|---|---|---|
| `M_Wood` | brown_planks_09 | ステージ天面・テーブル天板・アンプ筐体・募集板の枠 |
| `M_Metal_Dark` | metal_plate（彩度0.10＋暗い色） | 支柱・脚・パネル |
| `M_Metal_Chrome` | metal_plate（彩度0.05＋明るい色） | 金具・足掛け・Tバー |
| `M_Plastic_Black` | metal_plate（彩度0.05＋ほぼ黒） | ゴム脚・ケース本体・ケーブル |
| `M_Fabric` | denim_fabric（彩度0.10＋暗い色） | アンプのグリル布・座面クッション・コルク面 |
| `M_Paper` | tex_LiveHouse_Flyers | 募集板のビラ（1枚＝アトラス1コマ） |
| `M_Emissive_Cyan` / `M_Emissive_Warm` | テクスチャなし | 発光部だけ単色 |

## Unity 側で必要になる作業

- `arm` は Poly Haven の並び（**R=AO / G=Roughness / B=Metallic**）。URP Lit が読むのは
  **R=Metallic / G=AO / A=Smoothness** なので、**そのままでは使えない**。詰め替えるか、
  個別マップ（rough を反転して smoothness）から Unity 側で作り直すこと。
- Base Color 以外（nor / rough / arm）は **sRGB を切る**（Non-Color）。
- Normal は OpenGL 系（`nor_gl`）なので **グリーンチャンネルの反転は不要**。
