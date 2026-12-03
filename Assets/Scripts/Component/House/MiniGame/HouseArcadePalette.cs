using SpaceCasino.UI;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.House
{
    /// <summary>
    /// 筐体のブラウン管に映る画面の共通配色（アーケード調）。
    /// ゲーム選択メニューと各ゲームの画面が同じ色で繋がるよう、ここに 1 か所で持つ。
    ///
    /// ⚠️ <see cref="RetroUiFactory"/> の琥珀一色（メニューの配色）とは意図的に変えてある。
    ///    ここは筐体の画面に映る「別のゲーム機」なので、メニューと同じ色だと画面が地続きに見える。
    ///    敵＝赤・味方＝シアン・点＝黄、という 80 年代の配色に寄せている。
    /// ⚠️ 色をゲームごとに書き写さないこと。写した先で 1 つ変えると画面ごとに色がずれる。
    /// </summary>
    public static class HouseArcadePalette
    {
        /// <summary>
        /// 画面の地。
        /// ⚠️ 完全には塗り潰さないこと。筐体のガラス（<c>M_Screen</c>）に入れた発光を
        ///    ここから透かすことで、画面全体が「電源の入ったブラウン管」に見える。
        ///    不透明にすると、ガラスの発光が一切見えなくなる。
        /// </summary>
        public static readonly Color ScreenBg = new Color(0.020f, 0.024f, 0.043f, 0.58f);

        /// <summary>画面の地明かり（管の内側からの光）。中央だけがこの色でほんのり明るい。</summary>
        public static readonly Color ScreenGlow = new Color(0.208f, 0.878f, 1f, 0.11f);

        public static readonly Color FrameCyan = new Color(0.208f, 0.878f, 1f, 0.85f);
        public static readonly Color TextMain = new Color(0.902f, 0.925f, 0.980f);
        public static readonly Color TextDim = new Color(0.541f, 0.588f, 0.706f);
        public static readonly Color ScoreYellow = new Color(1f, 0.831f, 0.278f);
        public static readonly Color EnemyRed = new Color(1f, 0.298f, 0.243f);
        public static readonly Color AllyCyan = new Color(0.208f, 0.910f, 1f);
        public static readonly Color EnergyGreen = new Color(0.478f, 1f, 0.435f);
        public static readonly Color WarnOrange = new Color(1f, 0.588f, 0.216f);

        /// <summary>ボタンの地（通常）。</summary>
        public static readonly Color ButtonBg = new Color(0.035f, 0.055f, 0.090f, 0.85f);

        /// <summary>ボタンの地（選択中・ホバー中）。</summary>
        public static readonly Color ButtonActiveBg = new Color(AllyCyan.r, AllyCyan.g, AllyCyan.b, 0.92f);

        /// <summary>ボタンの地（押せない）。</summary>
        public static readonly Color ButtonDisabledBg = new Color(0.055f, 0.065f, 0.090f, 0.50f);

        /// <summary>選択中のボタンの文字。地がシアンで明るいので暗い文字にする。</summary>
        public static readonly Color ButtonTextActive = new Color(0.020f, 0.040f, 0.060f);

        /// <summary>押せないボタンの文字。</summary>
        public static readonly Color ButtonTextDisabled = new Color(TextDim.r, TextDim.g, TextDim.b, 0.45f);

        /// <summary>
        /// <see cref="RetroUiFactory.CreateButton"/> で作ったボタン（琥珀色）をアーケード配色へ寄せる。
        /// ⚠️ 作った直後に必ず掛けること。掛け忘れたボタンだけがメニューの色のまま残る。
        /// </summary>
        public static void StyleButton(Button button)
        {
            RetroUiFactory.RestyleButton(
                button,
                background: ButtonBg,
                active: ButtonActiveBg,
                disabled: ButtonDisabledBg,
                textNormal: TextMain,
                textActive: ButtonTextActive,
                textDisabled: ButtonTextDisabled,
                frame: FrameCyan);
        }
    }
}
