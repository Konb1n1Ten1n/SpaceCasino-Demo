# SpaceCasino table texture credits

取得・利用条件確認日: 2026-09-08。最終テクスチャにAI生成画像は使用していません。
写真の原本は `source/vendor/`、取得URL・SHA-256（Poly Havenは提供MD5との一致も確認）は `source/vendor/downloads.json` に保存しています。

## PlayCard — M81の実観測写真

- 原画: [Hubble photographs grand design spiral galaxy M81 / heic0710a](https://esahubble.org/images/heic0710a/)
- 公開元: ESA/Hubble。画像種別は Observation。Hubbleの観測データによる色合成写真です。
- 原本: `source/vendor/heic0710a.jpg`（公式Publication JPEG）
- 利用許諾: [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) / [ESA/Hubble利用条件](https://esahubble.org/copyright/)
- 無料で商用利用・改変が可能。下記の完全なクレジットとライセンスを、ゲームのクレジット画面など利用者が読める場所へ掲載してください。原画との対応を明示し、オンライン掲載ではリンクを有効にしてください。権利者によるゲームの推奨・公認を示唆しないでください。
- 変更: 縦横比を保持した縮小、写真の端を紺色の余白へフェード、明度調整と色調補正、卓上の線・文字との合成。星や銀河構造のAI補完は行っていません。
- 使用先: `SC_Galaxy_M81.png` → `SC_PlayCard_Surface.png`。この画像が写るプレビューにも同じクレジットが対応します。

ゲームへ転載するクレジット:

> PlayCard table galaxy: “Hubble photographs grand design spiral galaxy M81” (heic0710a).
>
> NASA, ESA and the Hubble Heritage Team (STScI/AURA). Acknowledgment: A. Zezas and J. Huchra (Harvard-Smithsonian Center for Astrophysics)
>
> Source: https://esahubble.org/images/heic0710a/ — CC BY 4.0: https://creativecommons.org/licenses/by/4.0/
>
> Modified for SpaceCasino: resized, colour adjusted, edge faded onto a navy field and combined with table markings.

この納品フォルダーにクレジットを同梱しただけでは、ゲームの利用者への表示は完了しません。ゲーム内への掲載はUnity組込み時の作業です。

## 木目 — Poly Haven Wood Table 001

- [Wood Table 001](https://polyhaven.com/a/wood_table_001)
- 作者: Dimitrios Savva（Photography）、Rico Cilliers（Processing）
- 原本: `wood_table_001_diff_2k.jpg` / `wood_table_001_rough_2k.jpg`
- 使用先: `SC_Chinchiro_BaseColor.png` / `SC_Chinchiro_Mask.png`、`SC_Hardware_BaseColor.png` / `SC_Hardware_Mask.png` の木部タイル（8・15）。
- 変更: 回転、トリミング、縮小、明度調整、印刷文字との合成、粗さの範囲調整とSmoothnessへの変換。

## 布目 — Poly Haven Denim Fabric 02

- [Denim Fabric 02](https://polyhaven.com/a/denmin_fabric_02)
- 作者: Rob Tuytel
- 原本: `denmin_fabric_02_diff_2k.jpg`
- 使用先: `SC_RouletteLayout_BaseColor.png`、`SC_Hardware_BaseColor.png` の緑布タイル（9）。
- 変更: 細かい織り目の明度成分を抽出、縮小・反復、緑／青緑への着色、数字・罫線との合成。

Poly Havenの上記ダウンロード素材は [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) です。[公式利用条件](https://polyhaven.com/license)で商用利用・改変・再配布可、クレジット不要と確認しました。サイトの作例レンダー・ロゴは素材として使用していません。

## その他

数字・文字・罫線、無地の金属色・樹脂色、発光色、材質マスクは数式と描画コマンドで作った図案・制御画像です。生成AIや外部写真の未記載の利用はありません。
再生成: 外部Pythonで `source/make_textures.py` → 未保存のBlenderバックグラウンドセッションで `source/bake_surface.py` → 空のBlenderで `source/build_tables.py`。具体的なコマンドはREADMEを参照。ネットワーク接続やAIサービスは不要です。銀河を含む派生画像でも原画への帰属・ライセンス表記と変更の表示を保持してください（CC0素材には表示義務はありません）。
