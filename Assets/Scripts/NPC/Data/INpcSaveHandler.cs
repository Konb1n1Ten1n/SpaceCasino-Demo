using System.Collections.Generic;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// NPC個体データをセーブ・ロードするための疎結合インターフェース。
    /// 既存の SaveManager 側でこのインターフェースを実装したアダプタを作成して
    /// <see cref="NpcDataRegistry.SetSaveHandler"/> に渡すことで連携します。
    /// </summary>
    public interface INpcSaveHandler
    {
        /// <summary>全NPC個体データをセーブシステムへ保存する</summary>
        void SaveNpcDataAll(IReadOnlyDictionary<string, NpcRuntimeData> data);

        /// <summary>セーブシステムから全NPC個体データを読み込む</summary>
        Dictionary<string, NpcRuntimeData> LoadNpcDataAll();
    }
}
