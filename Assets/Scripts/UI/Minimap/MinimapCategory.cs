namespace SpaceCasino.UI.Minimap
{
    /// <summary>
    /// ミニマップに出すアイコンの分類。
    /// 惑星ごとの <see cref="MinimapIconSetSO"/> がこの分類ごとに色・形・大きさ・優先度を持ち、
    /// レーダー本体（<see cref="MinimapHud"/>）は共通のまま中身だけ差し替わる。
    ///
    /// ⚠️ 数値は SO アセットへ整数で焼かれる。既存の値は変更しないこと（並べ替えも不可）。
    ///    分類を増やすときは末尾に追加する。
    /// </summary>
    public enum MinimapCategory
    {
        /// <summary>プレイヤーが設置した建築オブジェクト（家具・建材）</summary>
        Building = 0,

        /// <summary>建築オブジェクトのうち植生・自然物（草や木。数が多いので既定では小さく薄く出す）</summary>
        Vegetation = 1,

        /// <summary>惑星を歩いている NPC・卓に着席している NPC</summary>
        Npc = 2,

        /// <summary>マルチプレイ中の他プレイヤー</summary>
        RemotePlayer = 3,

        /// <summary>チンチロ卓</summary>
        TableDice = 4,

        /// <summary>トランプ卓（ポーカー / バカラ / ブラックジャック）</summary>
        TableCard = 5,

        /// <summary>ルーレット卓</summary>
        TableRoulette = 6,

        /// <summary>スロット台</summary>
        TableSlot = 7,

        /// <summary>ポータルなどの施設。<see cref="MinimapLandmark"/> を付けた任意のオブジェクト</summary>
        Facility = 8,

        /// <summary>カジノ惑星の各エリアを代表する地点（個々の卓とは別分類）</summary>
        AreaDice = 9,
        AreaCard = 10,
        AreaRoulette = 11,
        AreaSlot = 12,
        AreaCentralPlaza = 13,
        AreaGatePlaza = 14,
        AreaWatchtower = 15,
        AreaPortal = 16,
    }
}
