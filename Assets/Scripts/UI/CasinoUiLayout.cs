using UnityEngine;

namespace SpaceCasino.UI
{
    /// <summary>カードと操作の予約領域を揃える。卓やカメラの配置は変更しない。</summary>
    internal static class CasinoUiLayout
    {
        internal static readonly Vector2 PokerDockSize = new Vector2(1120, 304);
        internal const float PokerBottom = 32f;
        internal const float PokerCommandsX = 210f;
        internal const float BlackjackCommandsX = 612f;
        internal const float BaccaratResultX = 440f;
        internal const float TopResultY = -30f;
        internal const float TopResultHeight = 306f;
        internal const float BaccaratResultWidth = 452f;
        internal const float TopResultButtonY = TopResultY - TopResultHeight - 8f;
        internal const float BaccaratResultButtonSpacing = 226f;
        internal static readonly Vector2 BaccaratResultButtonSize = new Vector2(214, 64);

        internal static void PlacePokerDock(RectTransform rect)
            => OasGameUiStyle.Place(rect, new Vector2(.5f, 0), new Vector2(0, PokerBottom), PokerDockSize);

        internal static void PlacePokerCard(RectTransform rect, int index)
            => OasGameUiStyle.Place(rect, new Vector2(.5f, 0), new Vector2(-440 + index * 190, 30), new Vector2(174, 244));
    }
}
