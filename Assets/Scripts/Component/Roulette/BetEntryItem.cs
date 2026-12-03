using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

public class BetEntryItem : MonoBehaviour
{
    [SerializeField] TextMeshProUGUI m_NameText;
    [SerializeField] TextMeshProUGUI m_AmountText;

    int m_LastConfirmedValue = 1;
    BettingDividend m_Role;
    BetListUI m_ParentList;
    BetEntryFormatter m_Formatter;

    bool m_IsFocused;
    int m_CursorPosition;
    string m_EditingText = "";
    float m_CursorBlinkTimer;
    bool m_CursorVisible = true;
    const float CURSOR_BLINK_INTERVAL = 0.5f;
    const int MAX_DIGITS = 8;

    public RectTransform RectTransform => transform as RectTransform;
    public int CurrentValue => m_LastConfirmedValue;
    public BettingDividend Role => m_Role;
    public string AmountDisplayText => m_AmountText != null ? m_AmountText.text : m_LastConfirmedValue.ToString("N0");

    public void Initialize(BettingDividend role, int chipCount, BetListUI parentList, BetEntryFormatter formatter)
    {
        m_Role = role;
        m_ParentList = parentList;
        m_Formatter = formatter;
        m_LastConfirmedValue = chipCount;

        SetChipCount(chipCount);
    }

    void Update()
    {
        if (!m_IsFocused) return;

        // カーソル点滅処理
        m_CursorBlinkTimer += Time.deltaTime;
        if (m_CursorBlinkTimer >= CURSOR_BLINK_INTERVAL)
        {
            m_CursorBlinkTimer = 0f;
            m_CursorVisible = !m_CursorVisible;
            UpdateDisplayText();
        }

        // キーボード入力処理
        if (Keyboard.current == null) return;

        // 数字キー入力（0-9）
        for (int i = 0; i <= 9; i++)
        {
            Key numKey = GetNumberKey(i);
            if (Keyboard.current[numKey].wasPressedThisFrame)
            {
                InsertCharacter(i.ToString()[0]);
            }
        }

        // Backspace（カーソル位置から削除）
        if (Keyboard.current.backspaceKey.wasPressedThisFrame)
        {
            DeleteCharacterAtCursor();
        }

        // 左矢印キー
        if (Keyboard.current.leftArrowKey.wasPressedThisFrame)
        {
            MoveCursorLeft();
        }

        // 右矢印キー
        if (Keyboard.current.rightArrowKey.wasPressedThisFrame)
        {
            MoveCursorRight();
        }

        // Enter キー（確定）
        if (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame)
        {
            ConfirmInput();
        }
    }

    public void SetName(string name)
    {
        m_NameText.text = name;
    }

    public void SetChipCount(int chipCount)
    {
        m_LastConfirmedValue = chipCount;

        if (m_IsFocused)
        {
            // フォーカス中は編集テキストを維持
            return;
        }

        // カンマ区切り表示（Formatterを使用）
        m_AmountText.text = m_Formatter != null 
            ? m_Formatter.FormatAmount(chipCount) 
            : chipCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// EventTrigger の PointerClick から呼ばれる
    /// </summary>
    public void OnClick()
    {
        FocusInput();
    }

    public void FocusInput()
    {
        if (m_IsFocused) return;

        m_IsFocused = true;

        // カンマを除去して編集モードに
        string currentText = m_AmountText.text.Replace(",", "");
        if (int.TryParse(currentText, out int value))
        {
            m_EditingText = value.ToString();
        }
        else
        {
            m_EditingText = m_LastConfirmedValue.ToString();
        }

        // カーソルを末尾に
        m_CursorPosition = m_EditingText.Length;
        m_CursorBlinkTimer = 0f;
        m_CursorVisible = true;

        UpdateDisplayText();
        m_ParentList?.OnItemFocused(this);
    }

    public bool AdjustChipCount(int delta)
    {
        int currentValue = GetEditingValueOrCurrent();
        int maxAllowed = m_ParentList != null ? m_ParentList.GetMaxAllowedForRole(m_Role) : int.MaxValue;
        int nextValue = Mathf.Clamp(currentValue + delta, 0, maxAllowed);
        if (nextValue == currentValue)
            return false;

        m_LastConfirmedValue = nextValue;

        if (m_IsFocused)
        {
            m_EditingText = nextValue.ToString();
            m_CursorPosition = m_EditingText.Length;
            ResetCursorBlink();
            UpdateDisplayText();
        }
        else
        {
            SetChipCount(nextValue);
        }

        m_ParentList?.OnItemValueChanged(m_Role, nextValue);
        return true;
    }

    int GetEditingValueOrCurrent()
    {
        if (m_IsFocused && int.TryParse(m_EditingText, out int editingValue))
            return editingValue;

        return m_LastConfirmedValue;
    }

    public void UnfocusInput()
    {
        if (!m_IsFocused) return;

        m_IsFocused = false;
        ConfirmInput();

        // ハイライト非表示の通知
        m_ParentList?.OnItemUnfocused(this);
    }

    void InsertCharacter(char c)
    {
        // 最大桁数チェック
        if (m_EditingText.Length >= MAX_DIGITS) return;

        m_EditingText = m_EditingText.Insert(m_CursorPosition, c.ToString());
        m_CursorPosition++;
        AudioManager.Instance.PlaySE(SeType.TypingSound);

        ResetCursorBlink();
        UpdateDisplayText();
    }

    void DeleteCharacterAtCursor()
    {
        if (m_CursorPosition <= 0 || m_EditingText.Length == 0) return;

        m_EditingText = m_EditingText.Remove(m_CursorPosition - 1, 1);
        m_CursorPosition--;
        AudioManager.Instance.PlaySE(SeType.TypingSound);

        ResetCursorBlink();
        UpdateDisplayText();
    }

    void MoveCursorLeft()
    {
        if (m_CursorPosition > 0)
        {
            m_CursorPosition--;
            ResetCursorBlink();
            UpdateDisplayText();
        }
    }

    void MoveCursorRight()
    {
        if (m_CursorPosition < m_EditingText.Length)
        {
            m_CursorPosition++;
            ResetCursorBlink();
            UpdateDisplayText();
        }
    }

    void ResetCursorBlink()
    {
        m_CursorBlinkTimer = 0f;
        m_CursorVisible = true;
    }

    void UpdateDisplayText()
    {
        if (!m_IsFocused)
        {
            // 非フォーカス時はカンマ区切り表示
            SetChipCount(m_LastConfirmedValue);
            return;
        }

        // フォーカス中はカーソル付きで表示
        string displayText = m_EditingText;

        if (m_CursorPosition >= 0 && m_CursorPosition <= displayText.Length)
        {
            if (m_CursorVisible)
            {
                displayText = displayText.Insert(m_CursorPosition, "|");
            }
            else
            {
                displayText = displayText.Insert(m_CursorPosition, "<alpha=#00>|<alpha=#FF>");
            }
        }

        m_AmountText.text = displayText;
    }

    void ConfirmInput()
    {
        m_IsFocused = false;

        // 空文字の場合は前回の値に復元
        if (string.IsNullOrWhiteSpace(m_EditingText))
        {
            SetChipCount(m_LastConfirmedValue);
            m_ParentList?.OnItemValueChanged(m_Role, m_LastConfirmedValue);
            return;
        }

        // 数値変換
        if (int.TryParse(m_EditingText, out int value))
        {
            if (value <= 0)
            {
                // 0以下の場合は削除
                AudioManager.Instance.PlaySE(SeType.Cancel);
                m_ParentList?.RemoveEntry(m_Role);
            }
            else
            {
                // 残高上限（他のベット項目との合計）でクランプしてから確定
                int maxAllowed = m_ParentList != null ? m_ParentList.GetMaxAllowedForRole(m_Role) : int.MaxValue;
                value = Mathf.Min(value, maxAllowed);
                m_LastConfirmedValue = value;
                SetChipCount(value);
                AudioManager.Instance.PlaySE(SeType.RouletteBetConfirm);
                m_ParentList?.OnItemValueChanged(m_Role, value);
            }
        }
        else
        {
            // 変換失敗時は前回の値に復元
            SetChipCount(m_LastConfirmedValue);
            m_ParentList?.OnItemValueChanged(m_Role, m_LastConfirmedValue);
        }
    }

    Key GetNumberKey(int number)
    {
        return number switch
        {
            0 => Key.Digit0,
            1 => Key.Digit1,
            2 => Key.Digit2,
            3 => Key.Digit3,
            4 => Key.Digit4,
            5 => Key.Digit5,
            6 => Key.Digit6,
            7 => Key.Digit7,
            8 => Key.Digit8,
            9 => Key.Digit9,
            _ => Key.None
        };
    }
}
