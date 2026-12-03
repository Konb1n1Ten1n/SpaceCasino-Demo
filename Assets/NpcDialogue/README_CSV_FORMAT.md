# NPC 会話 CSV フォーマット仕様

## 概要

NPC との会話データは CSV ファイルで管理します。  
ファイル名が **NpcId** になります（例: `TavernKeeper.csv` → NpcId = `TavernKeeper`）。

インポートは Unity エディタメニュー **Tools > SpaceCasino > CBT Debug Window** の  
「NPC 会話 CSV」タブから行います。

---

## ファイル構成ルール

| 項目 | 内容 |
|------|------|
| 文字コード | **UTF-8**（BOM なし推奨） |
| 区切り文字 | カンマ `,` |
| 1行目 | **ヘッダー行**（スキップされます） |
| 2行目以降 | 会話データ（1行 = 1エントリー） |
| セル内改行 | `"..."` でセルを囲むことで改行を含められます（RFC4180 準拠） |
| `""` エスケープ | セル内のダブルクォートは `""` と書きます |

---

## 列定義

### 基本列（全エントリー共通）

| 列番号 | 列名 | 型 | 必須 | 説明 |
|--------|------|----|------|------|
| 0 | `LineId` | 文字列 | ✅ | このエントリーの一意な ID。他エントリーの `NextId` / `Choice*NextId` から参照されます。英数字推奨（例: `intro_01`）。 |
| 1 | `Type` | 文字列 | ✅ | エントリーの種類。`Dialogue` / `Choice` / `End` のいずれか（大文字小文字不問）。 |
| 2 | `JP` | 文字列 | | 日本語テキスト |
| 3 | `EN` | 文字列 | | 英語テキスト |
| 4 | `CN` | 文字列 | | 中国語テキスト |
| 5 | `RU` | 文字列 | | ロシア語テキスト |
| 6 | `KO` | 文字列 | | 韓国語テキスト |
| 7 | `NextId` | 文字列 | | `Type=Dialogue` のとき、次に進むエントリーの `LineId`。`end` または空欄で会話終了。 |

---

### 選択肢列（`Type=Choice` のときのみ使用）

選択肢は最大 **4択** まで。  
1択につき **6列**（JP / EN / CN / RU / KO / NextId）を使います。

| 列番号 | 列名 | 説明 |
|--------|------|------|
| 8  | `Choice0JP`     | 選択肢0の日本語ラベル |
| 9  | `Choice0EN`     | 選択肢0の英語ラベル |
| 10 | `Choice0CN`     | 選択肢0の中国語ラベル |
| 11 | `Choice0RU`     | 選択肢0のロシア語ラベル |
| 12 | `Choice0KO`     | 選択肢0の韓国語ラベル |
| 13 | `Choice0NextId` | 選択肢0を選んだとき次に進む `LineId`。`end` または空欄で会話終了。 |
| 14 | `Choice1JP`     | 選択肢1の日本語ラベル |
| 15 | `Choice1EN`     | 選択肢1の英語ラベル |
| 16 | `Choice1CN`     | 選択肢1の中国語ラベル |
| 17 | `Choice1RU`     | 選択肢1のロシア語ラベル |
| 18 | `Choice1KO`     | 選択肢1の韓国語ラベル |
| 19 | `Choice1NextId` | 選択肢1を選んだとき次に進む `LineId` |
| 20 | `Choice2JP`     | 選択肢2の日本語ラベル |
| 21 | `Choice2EN`     | 選択肢2の英語ラベル |
| 22 | `Choice2CN`     | 選択肢2の中国語ラベル |
| 23 | `Choice2RU`     | 選択肢2のロシア語ラベル |
| 24 | `Choice2KO`     | 選択肢2の韓国語ラベル |
| 25 | `Choice2NextId` | 選択肢2を選んだとき次に進む `LineId` |
| 26 | `Choice3JP`     | 選択肢3の日本語ラベル |
| 27 | `Choice3EN`     | 選択肢3の英語ラベル |
| 28 | `Choice3CN`     | 選択肢3の中国語ラベル |
| 29 | `Choice3RU`     | 選択肢3のロシア語ラベル |
| 30 | `Choice3KO`     | 選択肢3の韓国語ラベル |
| 31 | `Choice3NextId` | 選択肢3を選んだとき次に進む `LineId` |

> 使わない選択肢の列は空欄のままで構いません。  
> 選択肢が 2 択であれば Choice2・Choice3 の列は空欄にします。

---

## `Type` の種類と動作

| Type | 動作 |
|------|------|
| `Dialogue` | セリフを1行表示。クリックまたは「次へ」ボタンで `NextId` のエントリーへ進む。 |
| `Choice` | セリフを表示したあと選択肢ボタンを表示。選んだボタンの `Choice*NextId` へ進む。 |
| `End` | 会話を終了する。テキストを表示してから閉じたい場合に使用。 |

---

## ヘッダー行（コピー用）

```
LineId,Type,JP,EN,CN,RU,KO,NextId,Choice0JP,Choice0EN,Choice0CN,Choice0RU,Choice0KO,Choice0NextId,Choice1JP,Choice1EN,Choice1CN,Choice1RU,Choice1KO,Choice1NextId,Choice2JP,Choice2EN,Choice2CN,Choice2RU,Choice2KO,Choice2NextId,Choice3JP,Choice3EN,Choice3CN,Choice3RU,Choice3KO,Choice3NextId
```

---

## 記述例

### 例1：シンプルな3セリフの会話

```csv
LineId,Type,JP,EN,CN,RU,KO,NextId,...
intro_01,Dialogue,いらっしゃいませ！,Welcome!,,,,intro_02
intro_02,Dialogue,何かお探しですか？,Looking for something?,,,,intro_03
intro_03,End,またのお越しを！,See you again!,,,,
```

### 例2：選択肢で分岐する会話

```csv
LineId,Type,JP,EN,CN,RU,KO,NextId,Choice0JP,Choice0EN,...,Choice0NextId,Choice1JP,Choice1EN,...,Choice1NextId
greet,Dialogue,こんにちは！,Hello!,,,,choice_01
choice_01,Choice,何の用ですか？,What do you need?,,,,,,はい買います,Yes please,,,,buy_01,いいえ結構,No thanks,,,,end_01
buy_01,Dialogue,ありがとうございます！,Thank you!,,,,end_01
end_01,End,またね！,Goodbye!,,,,
```

### 例3：セル内改行（複数行テキスト）

```csv
LineId,Type,JP,...
story_01,Dialogue,"昔々、この星では
大きな戦争があった。",Once upon a time...,,,,story_02
```

> セルを `"..."` で囲み、その中に実際の改行を入れます。

---

### 例4：選択肢から捕獲演出に派生する

`Choice*NextId` に **`[CAPTURE]`** と書くと、その選択肢を選んだ瞬間に  
会話が終了して NPC の捕獲アニメーション（CaptureState）が起動します。

```csv
LineId,Type,JP,EN,...,NextId,Choice0JP,Choice0EN,...,Choice0NextId,Choice1JP,...,Choice1NextId
pre_capture,Choice,捕まえちゃいます！,I'm going to catch you!,,,,,,はい、どうぞ,Sure...,,,,end_ok,いやだ！逃げる！,No! Run!,,,,[CAPTURE]
end_ok,End,ありがとうございます。,Thank you.,,,,
```

上の例では「いやだ！逃げる！」を選んだとき `[CAPTURE]` が発火し、  
NPC が捕獲演出（スポットライト上昇フェード）に移行します。

> **大文字小文字は問いません**（`[capture]` や `[Capture]` も動作します）。

---

## [CAPTURE] キーワード

| 記入場所 | 動作 |
|----------|------|
| `Choice*NextId` 列 | その選択肢を選んだ際に捕獲演出を開始 |
| `NextId` 列（Dialogue タイプ） | そのセリフを読み終えてクリックした際に捕獲演出を開始 |

捕獲演出の内容は **CaptureState**（スポットライト照射 → NPC 上昇 → フェードアウト）です。  
会話終了処理（カメラ復帰・カーソル復帰）は捕獲開始前に自動で実行されます。

---

## よくあるミス

| ミス | 対処 |
|------|------|
| `LineId` が重複している | `LineId` はファイル内で一意にしてください |
| `NextId` に存在しない `LineId` を指定 | 会話が強制終了します。スペルミスに注意 |
| `Type=Choice` なのに選択肢列が空 | 選択肢ボタンが表示されず進行不能になります |
| ファイルを Excel で保存した | Excel の自動変換（日付型変換など）に注意。保存時に「CSV UTF-8」を選んでください |
| ファイル名に日本語を使っている | NpcId に日本語が入るため、英数字ファイル名を推奨します |

---

## Unity インスペクター セットアップ手順

### UIcanvasCtrl の NpcDialogueGroup

| フィールド | 設定内容 |
|---|---|
| DialogueParent | 会話UIルートの RectTransform |
| DialogueCanvasGroup | 同オブジェクトの CanvasGroup |
| NpcNameTMP | NPC名表示の TextMeshProUGUI |
| LineTMP | セリフ表示の TextMeshProUGUI（1エントリー分） |
| NextButton | 次へボタン（任意。クリック進行でも動作） |
| **ChoiceContainer** | 選択肢ボタン群の **親** RectTransform（後述の VerticalLayoutGroup をここにアタッチ） |
| ChoiceButtons[0〜3] | 選択肢ボタン4つを順番に登録 |

### 選択肢の中央揃えレイアウト設定

1. `ChoiceContainer` に **Vertical Layout Group** コンポーネントをアタッチする
2. 以下のように設定する

| Vertical Layout Group プロパティ | 推奨値 |
|---|---|
| Child Alignment | **Middle Center** |
| Control Child Size (Width) | ✅ チェックON |
| Control Child Size (Height) | チェックOFF（各ボタンの高さは固定推奨） |
| Use Child Scale | ✅ チェックON |
| Child Force Expand (Width) | ✅ チェックON |
| Child Force Expand (Height) | チェックOFF |
| Spacing | 8〜16 px 程度 |

3. `ChoiceContainer` 自体の **Pivot** を `(0.5, 0.5)` に設定する
4. **Content Size Fitter** を `ChoiceContainer` にアタッチし、  
   `Vertical Fit = Preferred Size` にすると選択肢数に応じて縦幅が自動調整される

> コードの `ShowChoiceButtons()` は表示後に `LayoutRebuilder.ForceRebuildLayoutImmediate()` を  
> 自動で呼び出すため、ボタン表示直後に正しい位置で描画されます。
