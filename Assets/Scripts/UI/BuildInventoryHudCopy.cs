using TextImport;

internal enum BuildPlacementHudReason
{
    None,
    TargetMissing,
    ActivityArea,
    Collision,
    SurfaceNotFound,
    Unknown,
}

/// <summary>建築インベントリHUDで追加する文言。既存商品名・説明はTextDataSOを権威にする。</summary>
internal static class BuildInventoryHudCopy
{
    static string Pick(LocalizationLanguage language, params string[] values)
    {
        int index = UnityEngine.Mathf.Clamp((int)language, 0, values.Length - 1);
        return values[index];
    }

    public static string BuildTitle(LocalizationLanguage l) => Pick(l,
        "お気に入りを、ここに。", "Place your favorites here.", "把喜欢的，放在这里。", "Любимое — сюда.", "좋아하는 것을, 여기에.");
    public static string BuildEyebrow(LocalizationLanguage l) => Pick(l,
        "OAS / BUILD COLLECTION", "OAS / BUILD COLLECTION", "OAS / 建造收藏", "OAS / КОЛЛЕКЦИЯ", "OAS / 건축 컬렉션");
    public static string BuildDescription(LocalizationLanguage l) => Pick(l,
        "いま配置できる所持品から選びましょう。",
        "Choose from the items you can place here.",
        "从当前可放置的物品中选择。",
        "Выберите предмет, который можно разместить здесь.",
        "지금 배치할 수 있는 소지품에서 선택하세요.");
    public static string ShopTitle(LocalizationLanguage l) => Pick(l,
        "惑星に、ひとつ。", "One more thing for your planet.", "为你的星球，添上一件。", "Ещё одна вещь для планеты.", "행성에, 하나 더.");
    public static string ShopEyebrow(LocalizationLanguage l) => Pick(l,
        "OAS / SUPPLY CATALOGUE", "OAS / SUPPLY CATALOGUE", "OAS / 补给目录", "OAS / КАТАЛОГ", "OAS / 보급 카탈로그");
    public static string ShopDescription(LocalizationLanguage l) => Pick(l,
        "景色をつくる、小さなカタログ。",
        "A small catalogue for shaping the view.",
        "用小小目录，装点你的风景。",
        "Небольшой каталог для вашего пейзажа.",
        "풍경을 만드는 작은 카탈로그.");
    public static string SelectedItem(LocalizationLanguage l) => Pick(l,
        "選択したアイテム", "Selected item", "已选物品", "Выбранный предмет", "선택한 아이템");
    public static string CurrentArea(LocalizationLanguage l, bool indoor) => indoor
        ? Pick(l, "現在地・屋内", "Current area · Indoor", "当前位置・室内", "Место · В помещении", "현재 위치・실내")
        : Pick(l, "現在地・屋外", "Current area · Outdoor", "当前位置・室外", "Место · Снаружи", "현재 위치・실외");
    public static string Search(LocalizationLanguage l) => Pick(l,
        "名前を検索", "Search by name", "按名称搜索", "Поиск по названию", "이름 검색");
    public static string CategoryAll(LocalizationLanguage l) => Pick(l,
        "すべてのカテゴリ", "All categories", "全部类别", "Все категории", "모든 카테고리");
    public static string Category(LocalizationLanguage l, GreenCategory category) => category switch
    {
        GreenCategory.Vegetation => Pick(l, "植物", "Plants", "植物", "Растения", "식물"),
        GreenCategory.Natural => Pick(l, "自然物", "Natural", "自然物", "Природное", "자연물"),
        GreenCategory.Structure => Pick(l, "建造物", "Structures", "建造物", "Сооружения", "건조물"),
        _ => Pick(l, "家具", "Furniture", "家具", "Мебель", "가구")
    };
    public static string RarityAll(LocalizationLanguage l) => Pick(l,
        "すべてのレア度", "All rarities", "全部稀有度", "Любая редкость", "모든 희귀도");
    public static string CategoryLabel(LocalizationLanguage l) => Pick(l,
        "カテゴリ", "Category", "类别", "Категория", "카테고리");
    public static string RarityLabel(LocalizationLanguage l) => Pick(l,
        "レア度", "Rarity", "稀有度", "Редкость", "희귀도");
    public static string RarityFilter(LocalizationLanguage l, int rarity) => Pick(l,
        $"レア度 {rarity}", $"Rarity {rarity}", $"稀有度 {rarity}", $"Редкость {rarity}", $"희귀도 {rarity}");
    public static string ShowUnavailable(LocalizationLanguage l, bool shown) => shown
        ? Pick(l, "配置不可を隠す", "Hide unavailable", "隐藏不可放置", "Скрыть недоступное", "배치 불가 숨기기")
        : Pick(l, "配置不可も表示", "Show unavailable", "显示不可放置", "Показать недоступное", "배치 불가도 표시");
    public static string ClearFilters(LocalizationLanguage l) => Pick(l,
        "絞り込み解除", "Clear filters", "清除筛选", "Сбросить фильтры", "필터 해제");
    public static string ResultCount(LocalizationLanguage l, int count) => Pick(l,
        $"{count}件", $"{count} items", $"{count} 件", $"Позиций: {count}", $"{count}개");
    public static string Empty(LocalizationLanguage l) => Pick(l,
        "条件に合う建築物がありません\n絞り込みや配置不可の表示設定を確認してください",
        "No building items match\nCheck the filters and display settings for unavailable items",
        "没有符合条件的建造物\n请检查筛选条件与不可放置物品的显示设置",
        "Нет подходящих объектов\nПроверьте фильтры и показ недоступных предметов",
        "조건에 맞는 건축물이 없습니다\n필터와 배치 불가 항목 표시 설정을 확인하세요");
    public static string Counts(LocalizationLanguage l, int unplaced, int placed, bool compact = false)
    {
        int labelSize = 10;
        int valueSize = compact ? 14 : 16;
        return Pick(l,
            $"<size={labelSize}>未配置</size> <size={valueSize}>{unplaced}</size>　<size={labelSize}>配置済み</size> <size={valueSize}>{placed}</size>",
            $"<size={labelSize}>AVAILABLE</size> <size={valueSize}>{unplaced}</size>   <size={labelSize}>PLACED</size> <size={valueSize}>{placed}</size>",
            $"<size={labelSize}>未放置</size> <size={valueSize}>{unplaced}</size>　<size={labelSize}>已放置</size> <size={valueSize}>{placed}</size>",
            $"<size={labelSize}>ДОСТУПНО</size> <size={valueSize}>{unplaced}</size>   <size={labelSize}>РАЗМЕЩЕНО</size> <size={valueSize}>{placed}</size>",
            $"<size={labelSize}>미배치</size> <size={valueSize}>{unplaced}</size>　<size={labelSize}>배치 완료</size> <size={valueSize}>{placed}</size>");
    }
    public static string RarityDetail(LocalizationLanguage l, int rarity) => Pick(l,
        $"レア度 {rarity}/3", $"Rarity {rarity}/3", $"稀有度 {rarity}/3", $"Редкость {rarity}/3", $"희귀도 {rarity}/3");
    public static string Place(LocalizationLanguage l) => Pick(l,
        "配置", "Place", "放置", "Разместить", "배치");
    public static string OpenList(LocalizationLanguage l) => Pick(l,
        "一覧", "List", "列表", "Список", "목록");
    public static string Terrain(LocalizationLanguage l) => Pick(l,
        "地形編集", "Terrain", "地形编辑", "Рельеф", "지형 편집");
    public static string Shop(LocalizationLanguage l) => Pick(l,
        "ショップへ", "Open shop", "前往商店", "В магазин", "상점으로");
    public static string ShopTab(LocalizationLanguage l) => Pick(l,
        "ショップ", "Shop", "商店", "Магазин", "상점");
    public static string BuildTab(LocalizationLanguage l) => Pick(l,
        "建築", "Build", "建造", "Строительство", "건축");
    public static string Close(LocalizationLanguage l) => Pick(l,
        "閉じる", "Close", "关闭", "Закрыть", "닫기");
    public static string Confirm(LocalizationLanguage l) => Pick(l,
        "確定", "Confirm", "确认", "Подтвердить", "확정");
    public static string Cancel(LocalizationLanguage l) => Pick(l,
        "取消", "Cancel", "取消", "Отмена", "취소");
    public static string Purchase(LocalizationLanguage l) => Pick(l,
        "購入", "Buy", "购买", "Купить", "구매");
    public static string QuantityLabel(LocalizationLanguage l) => Pick(l,
        "数量", "Quantity", "数量", "Количество", "수량");
    public static string TotalLabel(LocalizationLanguage l) => Pick(l,
        "合計", "Total", "合计", "Итого", "합계");
    public static string PurchaseConfirmation(
        LocalizationLanguage l, string itemName, int quantity, int total, bool carryHome) => Pick(l,
        $"{itemName} を {quantity}個購入しますか？\n合計 {total:N0} チップ\n購入先: {(carryHome ? "持ち帰る" : "ここで使う")}",
        $"Buy {quantity} × {itemName}?\nTotal: {total:N0} chips\nDestination: {(carryHome ? "Take home" : "Use here")}",
        $"购买 {quantity} 个 {itemName}？\n合计 {total:N0} 筹码\n去向：{(carryHome ? "带回去" : "在此使用")}",
        $"Купить {itemName}, {quantity} шт.?\nИтого: {total:N0} фишек\nНазначение: {(carryHome ? "Забрать домой" : "Использовать здесь")}",
        $"{itemName} {quantity}개를 구매할까요?\n합계 {total:N0} 칩\n구매처: {(carryHome ? "가져가기" : "여기서 사용")}");
    public static string Reason(LocalizationLanguage l, BuildInventoryHudUnavailableReason reason)
    {
        if (reason == BuildInventoryHudUnavailableReason.None) return string.Empty;
        var parts = new System.Collections.Generic.List<string>();
        if ((reason & BuildInventoryHudUnavailableReason.Unowned) != 0)
            parts.Add(Pick(l, "未所持", "Not owned", "未拥有", "Нет в наличии", "미소유"));
        if ((reason & BuildInventoryHudUnavailableReason.AllPlaced) != 0)
            parts.Add(Pick(l, "すべて配置済み", "All placed", "已全部放置", "Всё размещено", "모두 배치됨"));
        if ((reason & BuildInventoryHudUnavailableReason.IndoorOnly) != 0)
            parts.Add(Pick(l, "屋内専用", "Indoor only", "仅限室内", "Только в помещении", "실내 전용"));
        if ((reason & BuildInventoryHudUnavailableReason.OutdoorOnly) != 0)
            parts.Add(Pick(l, "屋外専用", "Outdoor only", "仅限室外", "Только снаружи", "실외 전용"));
        if ((reason & BuildInventoryHudUnavailableReason.SoldOut) != 0)
            parts.Add(Pick(l, "売切", "Sold out", "售罄", "Распродано", "품절"));
        return string.Join(" / ", parts);
    }

    public static string ShopResultCount(LocalizationLanguage l, int count) => ResultCount(l, count);
    public static string ShopEmpty(LocalizationLanguage l) => Pick(l,
        "条件に合う商品がありません\n絞り込みを解除してください",
        "No products match\nClear the filters",
        "没有符合条件的商品\n请清除筛选",
        "Нет подходящих товаров\nСбросьте фильтры",
        "조건에 맞는 상품이 없습니다\n필터를 해제하세요");
    public static string ShopRarity(LocalizationLanguage l, int rarity) => RarityDetail(l, rarity);
    public static string BalanceShortage(LocalizationLanguage l) => Pick(l,
        "チップが不足しています", "Not enough chips", "筹码不足", "Недостаточно фишек", "칩이 부족합니다");
    public static string InventoryFull(LocalizationLanguage l) => Pick(l,
        "持ち物がいっぱいです", "Inventory is full", "物品栏已满", "Инвентарь заполнен", "소지품이 가득 찼습니다");
    public static string SoldOut(LocalizationLanguage l) => Pick(l,
        "売切です", "Sold out", "已售罄", "Распродано", "품절입니다");
    public static string CarryHomeFull(LocalizationLanguage l) => Pick(l,
        "持ち帰り枠がいっぱいです", "Take-home slots are full", "带回栏位已满", "Нет места для переноса", "가져가기 슬롯이 가득 찼습니다");
    public static string Available(LocalizationLanguage l) => Pick(l,
        "購入できます", "Available", "可以购买", "Можно купить", "구매할 수 있습니다");
    public static string ChangedBeforeConfirmation(LocalizationLanguage l) => Pick(l,
        "購入内容や在庫・空き枠が変わったため\n購入を取り消しました",
        "Purchase details, stock or available space changed\nPurchase cancelled",
        "购买内容、库存或空余栏位已变更\n购买已取消",
        "Параметры покупки, запас товара или свободные места изменились\nПокупка отменена",
        "구매 내용이나 재고·빈 슬롯이 변경되어\n구매를 취소했습니다");

    /// <summary>PlanetCtrl が返す既存文面を完全一致で表示理由へ変換する。</summary>
    public static BuildPlacementHudReason ResolvePlacementReason(string sourceReason) => sourceReason switch
    {
        "配置対象の建築物がありません。" => BuildPlacementHudReason.TargetMissing,
        "緑化して活動範囲を広げると建築できます。" => BuildPlacementHudReason.ActivityArea,
        "近くに別の建築物があります。" => BuildPlacementHudReason.Collision,
        _ => BuildPlacementHudReason.Unknown,
    };

    public static string PlacementReason(LocalizationLanguage l, BuildPlacementHudReason reason) => reason switch
    {
        BuildPlacementHudReason.TargetMissing => Pick(l,
            "配置対象の建築物がありません", "There is no building to place", "没有可放置的建筑物",
            "Нет объекта для размещения", "배치할 건축물이 없습니다"),
        BuildPlacementHudReason.ActivityArea => Pick(l,
            "緑化して活動範囲を広げると建築できます",
            "Expand the activity area through greening to build here",
            "通过绿化扩大活动范围后即可在此建造",
            "Озелените планету и расширьте зону деятельности, чтобы строить здесь",
            "녹화로 활동 범위를 넓히면 이곳에 건축할 수 있습니다"),
        BuildPlacementHudReason.Collision => Pick(l,
            "近くに別の建築物があります", "Another building is too close", "附近有其他建筑物",
            "Слишком близко находится другая постройка", "근처에 다른 건축물이 있습니다"),
        BuildPlacementHudReason.SurfaceNotFound => Pick(l,
            "配置できる地面にカーソルを合わせてください",
            "Aim at ground where this object can be placed",
            "请将光标对准可放置物品的地面",
            "Наведите курсор на поверхность, где можно разместить объект",
            "배치할 수 있는 지면에 커서를 맞춰 주세요"),
        BuildPlacementHudReason.Unknown => Pick(l,
            "ここには配置できません", "This object cannot be placed here", "无法放置在这里",
            "Здесь нельзя разместить этот объект", "이곳에는 배치할 수 없습니다"),
        _ => string.Empty,
    };
}
