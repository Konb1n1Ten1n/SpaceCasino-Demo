using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace SpaceCasino.UI
{
    /// <summary>
    /// Kenney Input Prompts のアイコンを、Input System のコントロールパスから引くための定義。
    ///
    /// 素材は PNG から作った TMP Sprite Asset を使い、&lt;sprite="アセット名" name="グリフ名"&gt; で描く。
    /// アトラスは Assets/Fonts/InputPrompts/ に生成する。
    /// 生成し直すときは Unity のメニュー <c>Tools/Input Prompts/Sprite Asset を再生成</c>。
    ///
    /// ⚠️ アトラスに詰める絵は、下の対応表（<see cref="KeyboardMap"/> ほか）から自動で決まる。
    ///    対応表にキーを足したらアトラスを作り直すこと。作り直さないと、そのキーだけ
    ///    「タグは出るが絵が出ない」状態になる（再生成ツールが不足を検出して警告する）。
    ///
    /// ⚠️ 生成した Sprite Asset の `m_Version` を空にしないこと。
    ///    TMP_SpriteAsset は material があって version が空だと UpgradeSpriteAsset() を走らせ、
    ///    spriteInfoList（このアセットでは空）から表を作り直したうえで **その空の状態を
    ///    ディスクへ保存する**。スプライトが一撃で全部消える。`m_Version: 1.1.0` が命綱。
    /// </summary>
    [CreateAssetMenu(fileName = "InputPromptIconSet", menuName = "SpaceCasino/Input Prompt Icon Set")]
    public class InputPromptIconSetSO : ScriptableObject
    {
        [Header("キーボード＆マウス")]
        [SerializeField] TMP_SpriteAsset m_KeyboardSprites;

        [Header("ゲームパッド（Xbox 配列）")]
        [SerializeField] TMP_SpriteAsset m_GamepadSprites;

        [Header("ゲームパッド（PlayStation 配列）")]
        [SerializeField] TMP_SpriteAsset m_PlayStationSprites;

        [Header("ゲームパッド（Nintendo Switch 配列）")]
        [SerializeField] TMP_SpriteAsset m_SwitchSprites;

        [Header("大きさ")]
        [Tooltip("本文に混ぜるときの倍率(%)。等倍だと本文と同じ高さになり、キーの絵柄が潰れて読めない")]
        [SerializeField] float m_InlineSizePercent = 210f;

        [Tooltip("本文に混ぜるときの縦位置補正(em)。大きくした分だけベースラインから沈める")]
        [SerializeField] float m_InlineVerticalOffsetEm = -0.35f;

        [Tooltip("キーキャップ枠の中など、アイコン単体で置くときの倍率(%)")]
        [SerializeField] float m_StandaloneSizePercent = 130f;

        [Header("行頭の記号")]
        [Tooltip("未達成の目標に付ける印")]
        [SerializeField] string m_PendingMarkGlyph = "flair_circle_8";

        [Tooltip("達成した目標に付ける印")]
        [SerializeField] string m_CompletedMarkGlyph = "flair_small_check";

        [Tooltip("行頭の印の倍率(%)")]
        [SerializeField] float m_MarkSizePercent = 115f;

        [Tooltip("行頭の印の縦位置補正(em)")]
        [SerializeField] float m_MarkVerticalOffsetEm = -0.18f;

        [Header("配色")]
        [Tooltip("キーアイコンの色。本文より一段明るくして「押すもの」だけを目立たせる")]
        [SerializeField] Color m_IconColor = new Color(1f, 0.851f, 0.659f, 1f);   // #FFD9A8

        [Tooltip("行頭の印の色。箇条書きの一部なので本文と揃える")]
        [SerializeField] Color m_MarkColor = new Color(1f, 0.706f, 0.369f, 1f);   // #FFB45E

        [System.NonSerialized] bool _keyboardRegistered;
        [System.NonSerialized] bool _xboxRegistered;
        [System.NonSerialized] bool _playStationRegistered;
        [System.NonSerialized] bool _switchRegistered;

        // ---------------------------------------------------------------
        // 対応表
        // ⚠️ switch ではなく辞書にしてあるのは、**アトラスへ詰める絵の一覧をここから
        //    機械的に取り出すため**。switch だと生成ツール側に同じ一覧を手で持つことになり、
        //    片方だけ更新されて「対応表には在るのに絵が無い」状態が静かに生まれる。
        // ---------------------------------------------------------------

        static readonly Dictionary<string, string> KeyboardMap = new Dictionary<string, string>
        {
            { "escape", "keyboard_escape" },
            { "space", "keyboard_space" },
            { "tab", "keyboard_tab" },
            { "enter", "keyboard_enter" },
            { "numpadenter", "keyboard_numpad_enter" },
            { "numpadplus", "keyboard_numpad_plus" },
            { "backspace", "keyboard_backspace" },
            { "leftshift", "keyboard_shift" },
            { "rightshift", "keyboard_shift" },
            { "leftctrl", "keyboard_ctrl" },
            { "rightctrl", "keyboard_ctrl" },
            { "leftalt", "keyboard_alt" },
            { "rightalt", "keyboard_alt" },
            { "uparrow", "keyboard_arrow_up" },
            { "downarrow", "keyboard_arrow_down" },
            { "leftarrow", "keyboard_arrow_left" },
            { "rightarrow", "keyboard_arrow_right" },
            { "capslock", "keyboard_capslock" },
            { "delete", "keyboard_delete" },
            { "insert", "keyboard_insert" },
            { "home", "keyboard_home" },
            { "end", "keyboard_end" },
            { "pageup", "keyboard_page_up" },
            { "pagedown", "keyboard_page_down" },
            { "numlock", "keyboard_numlock" },
            { "printscreen", "keyboard_printscreen" },
            { "scrolllock", "keyboard_scroll_lock" },
            { "pause", "keyboard_pause" },
            { "leftmeta", "keyboard_win" },
            { "rightmeta", "keyboard_win" },
            { "semicolon", "keyboard_semicolon" },
            { "comma", "keyboard_comma" },
            { "period", "keyboard_period" },
            { "minus", "keyboard_minus" },
            { "equals", "keyboard_equals" },
            { "slash", "keyboard_slash_forward" },
            { "backslash", "keyboard_slash_back" },
            { "leftbracket", "keyboard_bracket_open" },
            { "rightbracket", "keyboard_bracket_close" },
            { "quote", "keyboard_apostrophe" },
            { "backquote", "keyboard_tilde" },
            { "anykey", "keyboard_any" },
        };

        static readonly Dictionary<string, string> MouseMap = new Dictionary<string, string>
        {
            { "leftbutton", "mouse_left" },
            { "rightbutton", "mouse_right" },
            { "middlebutton", "mouse_scroll" },
            { "scroll", "mouse_scroll_vertical" },
            { "scroll/y", "mouse_scroll_vertical" },
            { "scroll/up", "mouse_scroll_up" },
            { "scroll/down", "mouse_scroll_down" },
            { "delta", "mouse_move" },
            { "forwardbutton", "mouse_side_forward" },
            { "backbutton", "mouse_side_back" },
        };

        static readonly Dictionary<string, string> GamepadMap = new Dictionary<string, string>
        {
            { "buttonsouth", "xbox_button_a" },
            { "buttoneast", "xbox_button_b" },
            { "buttonwest", "xbox_button_x" },
            { "buttonnorth", "xbox_button_y" },
            { "start", "xbox_button_menu" },
            { "select", "xbox_button_view" },
            { "leftshoulder", "xbox_lb" },
            { "rightshoulder", "xbox_rb" },
            { "lefttrigger", "xbox_lt" },
            { "righttrigger", "xbox_rt" },
            { "leftstick", "xbox_stick_l" },
            { "rightstick", "xbox_stick_r" },
            { "leftstickpress", "xbox_stick_l_press" },
            { "rightstickpress", "xbox_stick_r_press" },

            // 十字キー。方向まで含めた複合パスで来る
            { "dpad", "xbox_dpad_all" },
            { "dpad/up", "xbox_dpad_up" },
            { "dpad/down", "xbox_dpad_down" },
            { "dpad/left", "xbox_dpad_left" },
            { "dpad/right", "xbox_dpad_right" },

            // スティックの方向指定（移動ヒントなどで使われる）
            { "leftstick/up", "xbox_stick_l_up" },
            { "leftstick/down", "xbox_stick_l_down" },
            { "leftstick/left", "xbox_stick_l_left" },
            { "leftstick/right", "xbox_stick_l_right" },
            { "rightstick/up", "xbox_stick_r_up" },
            { "rightstick/down", "xbox_stick_r_down" },
            { "rightstick/left", "xbox_stick_r_left" },
            { "rightstick/right", "xbox_stick_r_right" },
        };

        static readonly Dictionary<string, string> PlayStationMap = new Dictionary<string, string>
        {
            { "buttonsouth", "playstation_button_cross" },
            { "buttoneast", "playstation_button_circle" },
            { "buttonwest", "playstation_button_square" },
            { "buttonnorth", "playstation_button_triangle" },
            { "start", "playstation5_button_options" },
            { "select", "playstation5_button_create" },
            { "leftshoulder", "playstation_trigger_l1" },
            { "rightshoulder", "playstation_trigger_r1" },
            { "lefttrigger", "playstation_trigger_l2" },
            { "righttrigger", "playstation_trigger_r2" },
            { "leftstick", "playstation_stick_l" },
            { "rightstick", "playstation_stick_r" },
            { "leftstickpress", "playstation_stick_l_press" },
            { "rightstickpress", "playstation_stick_r_press" },
            { "dpad", "playstation_dpad_all" },
            { "dpad/up", "playstation_dpad_up" },
            { "dpad/down", "playstation_dpad_down" },
            { "dpad/left", "playstation_dpad_left" },
            { "dpad/right", "playstation_dpad_right" },
            { "leftstick/up", "playstation_stick_l_up" },
            { "leftstick/down", "playstation_stick_l_down" },
            { "leftstick/left", "playstation_stick_l_left" },
            { "leftstick/right", "playstation_stick_l_right" },
            { "rightstick/up", "playstation_stick_r_up" },
            { "rightstick/down", "playstation_stick_r_down" },
            { "rightstick/left", "playstation_stick_r_left" },
            { "rightstick/right", "playstation_stick_r_right" },
        };

        static readonly Dictionary<string, string> SwitchMap = new Dictionary<string, string>
        {
            // Input System の論理 South は Switch の物理 B、East は物理 A。
            { "buttonsouth", "switch_button_b" },
            { "buttoneast", "switch_button_a" },
            { "buttonwest", "switch_button_y" },
            { "buttonnorth", "switch_button_x" },
            { "start", "switch_button_plus" },
            { "select", "switch_button_minus" },
            { "leftshoulder", "switch_button_l" },
            { "rightshoulder", "switch_button_r" },
            { "lefttrigger", "switch_button_zl" },
            { "righttrigger", "switch_button_zr" },
            { "leftstick", "switch_stick_l" },
            { "rightstick", "switch_stick_r" },
            { "leftstickpress", "switch_stick_l_press" },
            { "rightstickpress", "switch_stick_r_press" },
            { "dpad", "switch_dpad_all" },
            { "dpad/up", "switch_dpad_up" },
            { "dpad/down", "switch_dpad_down" },
            { "dpad/left", "switch_dpad_left" },
            { "dpad/right", "switch_dpad_right" },
            { "leftstick/up", "switch_stick_l_up" },
            { "leftstick/down", "switch_stick_l_down" },
            { "leftstick/left", "switch_stick_l_left" },
            { "leftstick/right", "switch_stick_l_right" },
            { "rightstick/up", "switch_stick_r_up" },
            { "rightstick/down", "switch_stick_r_down" },
            { "rightstick/left", "switch_stick_r_left" },
            { "rightstick/right", "switch_stick_r_right" },
        };

        /// <summary>
        /// キーボード＆マウス側のアトラスへ詰めるべきグリフ名の一覧。生成ツールが使う。
        /// </summary>
        public IEnumerable<string> EnumerateKeyboardAtlasGlyphNames()
        {
            foreach (var v in KeyboardMap.Values) yield return v;
            foreach (var v in MouseMap.Values) yield return v;

            // 英数字とファンクションキーは規則で組み立てるので、ここで展開する
            for (char c = 'a'; c <= 'z'; c++) yield return "keyboard_" + c;
            for (char c = '0'; c <= '9'; c++) yield return "keyboard_" + c;
            for (int i = 1; i <= 12; i++) yield return "keyboard_f" + i;

            // 行頭の印もこちらのアトラスに入れる（言語に関係なく使うため）
            if (!string.IsNullOrEmpty(m_PendingMarkGlyph)) yield return m_PendingMarkGlyph;
            if (!string.IsNullOrEmpty(m_CompletedMarkGlyph)) yield return m_CompletedMarkGlyph;
        }

        /// <summary>ゲームパッド側のアトラスへ詰めるべきグリフ名の一覧。生成ツールが使う。</summary>
        public IEnumerable<string> EnumerateGamepadAtlasGlyphNames()
        {
            foreach (var v in GamepadMap.Values) yield return v;
        }

        public IEnumerable<string> EnumeratePlayStationAtlasGlyphNames()
        {
            foreach (var v in PlayStationMap.Values) yield return v;
        }

        public IEnumerable<string> EnumerateSwitchAtlasGlyphNames()
        {
            foreach (var v in SwitchMap.Values) yield return v;
        }

        // ---------------------------------------------------------------
        // 実行時
        // ---------------------------------------------------------------

        /// <summary>
        /// &lt;sprite="…"&gt; タグから名前で引けるよう登録する。何度呼んでも安全。
        /// </summary>
        public void Initialize()
        {
            // ⚠️ 登録しないと <sprite="…"> は Resources/Sprite Assets/ を探しに行き、
            //    そこに置いていないアセットは解決できずタグごと無視される。
            Register(m_KeyboardSprites, ref _keyboardRegistered);
            Register(m_GamepadSprites, ref _xboxRegistered);
            Register(m_PlayStationSprites, ref _playStationRegistered);
            Register(m_SwitchSprites, ref _switchRegistered);
        }

        static void Register(TMP_SpriteAsset asset, ref bool registered)
        {
            if (registered || asset == null) return;
            MaterialReferenceManager.AddSpriteAsset(asset);
            registered = true;
        }

        /// <summary>
        /// コントロールパス（例 "&lt;Keyboard&gt;/e"）に対応するアイコンを、
        /// そのまま TMP に流せる &lt;sprite&gt; タグ付き文字列で返す。
        /// 対応するアイコンが無ければ空文字（呼び出し側は従来の文字表記へ退避すること）。
        /// </summary>
        /// <param name="inline">
        /// 本文に混ぜるなら true（大きめにして縦位置を下げる）。
        /// キーキャップ枠の中などアイコン単体で置くなら false。
        /// </param>
        public string GetGlyphTag(string controlPath, bool gamepad, bool inline = true)
            => GetGlyphTag(controlPath,
                gamepad ? InputPromptDeviceStyle.Xbox : InputPromptDeviceStyle.KeyboardMouse,
                inline);

        public string GetGlyphTag(
            string controlPath,
            InputPromptDeviceStyle style,
            bool inline = true)
            => GetGlyphTagByName(ToGlyphName(controlPath, style), style, inline);

        /// <summary>
        /// Kenney のグリフ名を直接指定してタグを作る（バインドを持たない操作の表示用）。
        /// </summary>
        public string GetGlyphTagByName(string glyphName, bool gamepad, bool inline = true)
            => GetGlyphTagByName(glyphName,
                gamepad ? InputPromptDeviceStyle.Xbox : InputPromptDeviceStyle.KeyboardMouse,
                inline);

        public string GetGlyphTagByName(
            string glyphName,
            InputPromptDeviceStyle style,
            bool inline = true)
        {
            float size = inline ? m_InlineSizePercent : m_StandaloneSizePercent;
            float offset = inline ? m_InlineVerticalOffsetEm : 0f;
            return BuildTag(glyphName, style, size, offset, m_IconColor);
        }

        /// <summary>
        /// 目標行の先頭に付ける印のタグ。達成済みならチェック、未達成なら輪。
        ///
        /// ⚠️ 文字の ✓ や • を使わないこと。実測で U+2713 は日本語・ロシア語・韓国語の
        ///    フォントに無く、TMP の全体フォールバック（明朝）で描かれて字面が割れる。
        ///    さらに文字幅が言語ごとに違うため、右揃えのリストでは記号の縦位置がばらつく。
        ///    スプライトなら5言語とも同じ絵・同じ幅になる。
        /// </summary>
        public string GetQuestMarkTag(bool completed)
        {
            string glyph = completed ? m_CompletedMarkGlyph : m_PendingMarkGlyph;
            // 印はキーボード側のアトラスに入れてある（言語にもデバイスにも依存しないため）
            return BuildTag(glyph, InputPromptDeviceStyle.KeyboardMouse,
                m_MarkSizePercent, m_MarkVerticalOffsetEm, m_MarkColor);
        }

        string BuildTag(
            string glyphName,
            InputPromptDeviceStyle style,
            float sizePercent,
            float verticalOffsetEm,
            Color color)
        {
            Initialize();

            TMP_SpriteAsset sprites = GetSpriteAsset(style);
            if (sprites == null || string.IsNullOrEmpty(glyphName)) return string.Empty;
            if (!HasSprite(sprites, glyphName)) return string.Empty;

            // ⚠️ スプライトは既定では文字色を無視して素材の色そのままで描かれる。
            //    色を付けるにはタグの color 属性を使うこと（tint=1 は不要。
            //    tint=1 は「文字色を乗算する」指定で、行の色に引きずられてしまう）。
            //    アルファは文字色のアルファで頭打ちされるので、行のフェードには追従する。
            // ⚠️ この指定は TMP_Text 側の Tint All Sprites がオフである前提。
            //    オンにすると tint 属性の有無に関わらず乗算モードになり、ここの色が
            //    行の文字色と掛け合わされて別の色になる（プロジェクト全体でオフを確認済み）。
            string tag = $"<sprite=\"{sprites.name}\" name=\"{glyphName}\" color=#{ColorUtility.ToHtmlStringRGB(color)}>";

            // ⚠️ 入れ子は <size> が外、<voffset> が内。順序を入れ替えてはいけない。
            //    TMP の <voffset=…em> は「タグを読んだ時点の m_currentFontSize」に掛かる
            //    （TMP_Text.cs の TagUnitType.FontUnits 分岐）。<size> を内側にすると
            //    倍率が掛かる前の素のフォントサイズで計算され、沈み込みが倍率ぶん足りなくなる。
            //    実測で 210% のとき -16.2px が -7.7px になり、アイコンが 8.5px 上へ跳ねた。
            string inner = Mathf.Approximately(verticalOffsetEm, 0f)
                ? tag
                : $"<voffset={verticalOffsetEm.ToString("0.##", Culture)}em>{tag}</voffset>";

            return $"<size={sizePercent.ToString("0.#", Culture)}%>{inner}</size>";
        }

        TMP_SpriteAsset GetSpriteAsset(InputPromptDeviceStyle style)
        {
            return style switch
            {
                InputPromptDeviceStyle.KeyboardMouse => m_KeyboardSprites,
                InputPromptDeviceStyle.Xbox => m_GamepadSprites,
                InputPromptDeviceStyle.PlayStation => m_PlayStationSprites,
                InputPromptDeviceStyle.Switch => m_SwitchSprites,
                _ => null,
            };
        }

        /// <summary>
        /// ⚠️ TMP 自身の名前解決は大文字小文字を無視する（TMP_TextUtilities.GetHashCode）が、
        ///    ここは完全一致で見ている。Kenney の名前は全て小文字なので今は一致するが、
        ///    大文字を含む名前を足すと「絵は在るのにタグが空」になる。
        /// </summary>
        static bool HasSprite(TMP_SpriteAsset sprites, string glyphName)
        {
            var table = sprites.spriteCharacterTable;
            if (table == null) return false;
            for (int i = 0; i < table.Count; i++)
                if (table[i] != null && table[i].name == glyphName) return true;
            return false;
        }

        /// <summary>
        /// TMP のタグは小数点にピリオドしか受け付けないので、書式は必ず不変カルチャで作る。
        /// （ロシア語圏などのロケールでは "0,28" になってタグが壊れる）
        /// </summary>
        static System.Globalization.CultureInfo Culture => System.Globalization.CultureInfo.InvariantCulture;

        /// <summary>
        /// Input System のコントロールパスを Kenney のグリフ名へ読み替える。
        /// 対応が無ければ null を返し、呼び出し側で文字表記へ退避させる。
        /// </summary>
        public static string ToGlyphName(string controlPath, bool gamepad)
            => ToGlyphName(controlPath,
                gamepad ? InputPromptDeviceStyle.Xbox : InputPromptDeviceStyle.KeyboardMouse);

        public static string ToGlyphName(string controlPath, InputPromptDeviceStyle style)
        {
            if (string.IsNullOrEmpty(controlPath) || controlPath[0] != '<')
                return null;

            int deviceEnd = controlPath.IndexOf('>');
            if (deviceEnd < 0) return null;

            string device = controlPath.Substring(1, deviceEnd - 1);
            string control = controlPath.Substring(deviceEnd + 1).TrimStart('/');
            if (control.Length == 0) return null;

            // ⚠️ 複合パスを先頭で切り落とさないこと。Input System の十字キーは "dpadUp" ではなく
            //    "<Gamepad>/dpad/up" で来る（このプロジェクトの InputSystem_Actions.inputactions も
            //    "<Gamepad>/dpad/right" を使っている）。先頭だけ見ると方向が消えて
            //    「全方向」のアイコンになり、左を押せという表示が4方向の絵になる。
            string key = control.ToLowerInvariant();

            if (style == InputPromptDeviceStyle.Xbox)
                return GamepadMap.TryGetValue(key, out string xbox) ? xbox : null;
            if (style == InputPromptDeviceStyle.PlayStation)
                return PlayStationMap.TryGetValue(key, out string playStation) ? playStation : null;
            if (style == InputPromptDeviceStyle.Switch)
                return SwitchMap.TryGetValue(key, out string switchGlyph) ? switchGlyph : null;
            if (style == InputPromptDeviceStyle.GenericGamepad)
                return null;

            if (device == "Mouse")
                return MouseMap.TryGetValue(key, out string mouse) ? mouse : null;

            if (device == "Keyboard")
            {
                if (KeyboardMap.TryGetValue(key, out string kb)) return kb;

                // 英字1文字・数字1文字はそのまま（keyboard_e / keyboard_1）
                if (key.Length == 1)
                {
                    char c = key[0];
                    if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                        return "keyboard_" + c;
                }

                // ファンクションキー（f1〜f12）
                if (key.Length >= 2 && key[0] == 'f' && char.IsDigit(key[1]))
                    return "keyboard_" + key;
            }

            return null;
        }
    }
}
