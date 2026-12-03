# 星の裏側商店街：第三者テクスチャの出典

この10棟の細かな表面の凹凸には、Poly Havenから取得したCC0のテクスチャを使用しています。素材本体は商用利用・改変・再配布が可能です。2026-10-03に[公式ライセンス](https://polyhaven.com/license)を確認しました。サイトのプレビュー画像やロゴは使用していません。

- [木材 brown_planks_09](https://polyhaven.com/a/brown_planks_09)
- [金属 metal_plate](https://polyhaven.com/a/metal_plate)
- [布 denim_fabric](https://polyhaven.com/a/denim_fabric)
- [塗り壁 plastered_wall_04](https://polyhaven.com/a/plastered_wall_04)
- [岩 rock_face_03](https://polyhaven.com/a/rock_face_03)

取得した20ファイルのURL・SHA256・ライセンスは同じフォルダーの`texture-provenance.json`に記録しています。モデルの造形はBlenderMCP経由で新規作成し、色と法線を各棟のアトラスへ焼き込みました。元のハイトマップは制作原本のフォルダーに保管していますが、頂点を増やす変位には使っていません。

UnityにはBaseColor、NormalGL、MetallicOcclusionSmoothnessを収録しています。最後のマップのチャンネルはR=金属度、G=1（遮蔽の個別ベイクなし）、B=0、A=滑らかさです。透明シェーダー、発光、変位を前提にしていません。

Blender原本・単独Roughness・元素材・三面図・検証ログの保存先：
`作業用フォルダー`
