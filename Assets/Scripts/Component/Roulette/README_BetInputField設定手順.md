# ベットシステム カスタムテキスト入力対応 - Unity設定手順

## 概要
ルーレットゲームのベット入力システムを、**TextMeshProUGUI ベースの自作入力フィールド** に変更しました。
TMP_InputField を使用せず、カーソル付きのテキスト編集機能を BetEntryItem.cs に実装しています。

---

## 📋 変更されたスクリプト

1. **BetEntryItem.cs** - 完全リニューアル（カスタムテキスト入力実装）
2. **BetListUI.cs** - SetBet メソッド追加、フォーカス管理機能追加
3. **RouletteCtrl.cs** - クリック長押し処理削除、新しいベット入力処理追加
4. **BetEntryFormatter.cs** - カンマ区切り表示に対応

---

## 🛠️ BetEntryItem プレハブの改修手順

### 1. プレハブを開く
Unityエディタで `BetEntryItem` プレハブを開きます。

### 2. TMP_InputField を削除（存在する場合）
- **TMP_InputField** コンポーネントまたはオブジェクトを削除します。

### 3. m_AmountText を追加（または確認）
1. `BetEntryItem` の子オブジェクトとして **TextMeshPro - Text (UI)** を作成します。
2. 名前を `AmountText` に変更します。
3. 位置・サイズを金額表示エリアに調整します。

### 4. TextMeshProUGUI の設定
`AmountText` オブジェクトの **TextMeshPro - Text (UI)** コンポーネントで以下を設定：

| プロパティ | 推奨設定値 |
|-----------|----------|
| **Font Size** | お好みのサイズ |
| **Alignment** | Center / Middle（または右寄せ） |
| **Color** | 白または任意の色 |
| **Extra Settings > Rich Text** | ✅ チェック（カーソル表示のため） |

### 5. EventTrigger を追加
`BetEntryItem` の**ルートオブジェクト**（BetEntryItem スクリプトがアタッチされているオブジェクト）に **EventTrigger** コンポーネントを追加します。

#### EventTrigger の設定手順：
1. **Add New Event Type** をクリック
2. **Pointer Click** を選択
3. **+** ボタンをクリックしてイベントを追加
4. オブジェクト欄に **BetEntryItem 自身**（同じオブジェクト）をドラッグ
5. 関数ドロップダウンから **BetEntryItem > OnClick()** を選択

![EventTrigger設定例](イメージ: Inspector で EventTrigger > Pointer Click > BetEntryItem.OnClick)

### 6. BetEntryItem スクリプトへの参照設定
`BetEntryItem` のルートオブジェクトで **BetEntryItem (Script)** コンポーネントを確認：

| フィールド | 割り当て |
|-----------|---------|
| **m_NameText** | 名前表示用の TextMeshProUGUI |
| **m_AmountText** | 手順3で作成した `AmountText` の TextMeshProUGUI |

### 7. Raycast Target の確認
**重要**: BetEntryItem のルートオブジェクトまたは背景 Image に **Raycast Target** が有効になっている必要があります。

- BetEntryItem に **Image** コンポーネントがある場合：
  - **Raycast Target** を ✅ チェック
  - 透明にしたい場合は **Color の Alpha を 0** に設定

- Image がない場合：
  - **Image** コンポーネントを追加
  - **Color**: 透明（RGBA: 1, 1, 1, 0）
  - **Raycast Target**: ✅ チェック

### 8. プレハブを保存
変更を保存し、プレハブ編集モードを終了します。

---

## 🎨 BetListUI の Inspector 設定

### 1. RouletteCtrl シーン内の BetListUI オブジェクトを選択

### 2. ハイライト用オブジェクトを作成
1. BetListUI の **直下**（Content の兄弟階層）に **Image** オブジェクトを作成します。
2. 名前を `Highlight` に変更します。
3. **RectTransform** を以下のように設定：
   - **Anchor**: Center / Middle
   - **Pivot**: (0.5, 0.5)
   - **Width / Height**: BetEntryItem と同じサイズ
   - **Pos Z**: 少し奥（例: -1）背面に表示されるように

4. **Image** コンポーネントで色を設定：
   - **Color**: お好みの半透明色（例: 黄色 RGBA(1, 1, 0, 0.3)）
   - **Raycast Target**: ❌ チェックを外す（クリックをブロックしないため）

5. 初期状態で **非アクティブ** にしておきます（チェックを外す）。

### 3. BetListUI スクリプトの Inspector 設定

| フィールド | 割り当て |
|-----------|---------|
| **m_ScrollRect** | ScrollRect コンポーネント |
| **m_Content** | Content の RectTransform |
| **m_ItemPrefab** | 改修済みの BetEntryItem プレハブ |
| **m_HighlightRect** | 手順2で作成した `Highlight` の RectTransform |
| **m_Formatter** | NumberAmountFormatter |

---

## 🎮 RouletteCtrl の Inspector 設定

### 確認事項
以下のフィールドが **削除されている** ことを確認してください：
- ~~m_ChipRate~~
- ~~m_HoldDelay~~
- ~~m_HoldInterval~~

これらが表示されている場合は、Unityエディタを再起動してください。

---

## ✅ 動作確認手順

### 1. シーンを実行
RouletteCtrl が含まれるシーンを再生します。

### 2. ベットエリアをクリック
1. 3D空間のベットエリア（マス）を **左クリック** します。
2. BetListUI に初期値 `1` の項目が追加され、テキスト入力モードになることを確認します。
3. ハイライト背景が表示されることを確認します。

### 3. テキスト入力モードの動作確認

#### 📝 数字入力
- キーボードの **0〜9** キーを押すと、カーソル位置に数字が挿入されます。
- **最大8桁** まで入力可能です（9桁目以降は入力が無視されます）。

#### ⬅️ Backspace
- **Backspace** キーを押すと、カーソルの**前の文字**が削除されます。

#### ◀️▶️ カーソル移動
- **左矢印キー** でカーソルが左に移動します。
- **右矢印キー** でカーソルが右に移動します。

#### 💡 カーソル表示
- 編集中は **縦線 `|`** がカーソル位置に表示されます。
- カーソルは **0.5秒ごとに点滅** します。

### 4. フォーカス時のカンマ除去
1. 既存のベット項目（例: `1,000` と表示）をクリックします。
2. テキストが `1000|` のように変換され、カーソル付きで編集可能になることを確認します。

### 5. 確定動作

#### Enter キー
- **Enter** キーを押すと入力が確定し、カンマ区切り表示に戻ります。

#### 背景クリック
- ベットエリア以外の背景をクリックすると確定します。

#### 他のマスをクリック
- 別のベットエリア（マス）をクリックすると、現在の入力を確定し、新しいマスの入力を開始します。

### 6. ハイライト表示
1. テキスト入力モード中、背面にハイライト背景が表示されることを確認します。
2. 確定するとハイライトが消えることを確認します。

### 7. 削除動作
1. テキストを `0` に変更して確定（Enter）します。
2. その項目がリストから削除されることを確認します。

### 8. 空文字の復元
1. テキストの内容を全て削除（Backspace連打）して確定します。
2. 前回の値に復元されることを確認します。

### 9. スクロール追従
1. 複数のベット項目を追加してリストをスクロールします。
2. 入力中のアイテムのハイライトがスクロールに追従することを確認します。

---

## 🔧 トラブルシューティング

### クリックしても入力モードにならない
- **EventTrigger** が正しく設定されているか確認してください。
  - EventTrigger が BetEntryItem のルートオブジェクトにアタッチされている
  - Pointer Click イベントが `BetEntryItem.OnClick()` に接続されている
- **Raycast Target** が有効になっているか確認してください。
  - BetEntryItem の Image コンポーネントで Raycast Target がチェックされている

### キーボード入力ができない
- New Input System が有効になっているか確認してください。
  - Project Settings > Player > Active Input Handling が "Input System Package (New)" または "Both" に設定されている

### カーソルが表示されない
- TextMeshPro の **Rich Text** が有効になっているか確認してください。

### ハイライトが表示されない
- `m_HighlightRect` が正しく割り当てられているか確認してください。
- Highlight オブジェクトの Z座標が Content より奥に設定されているか確認してください。

### カーソルが点滅しない
- BetEntryItem の Update() が呼ばれているか確認してください（MonoBehaviour が有効な状態か）。

### 背景クリックで確定されない
- RouletteCtrl の Update() 内で `m_BetListUI.ClearFocus()` が呼ばれているか確認してください。

---

## 📝 主な仕様まとめ

| 項目 | 仕様 |
|------|------|
| **入力方式** | TextMeshProUGUI + カスタムキーボード入力処理 |
| **入力単位** | チップ数（入力値 = 表示値） |
| **最大桁数** | 8桁（99,999,999） |
| **初期値** | 1 |
| **表示形式** | カンマ区切り（例: 1,000） |
| **編集形式** | 数字のみ + カーソル（例: 1000\|） |
| **カーソル点滅** | 0.5秒間隔 |
| **対応キー** | 0-9, Backspace, 左右矢印, Enter |
| **確定条件** | Enter / 背景クリック / 他マスクリック |
| **削除条件** | 値が0以下で確定 |
| **復元条件** | 空文字で確定 |
| **ハイライト** | 入力中のアイテムを視覚的に強調 |

---

## 🎉 完了
以上で設定は完了です。お疲れさまでした！
