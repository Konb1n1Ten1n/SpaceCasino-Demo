using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;

public static class SaveSystemConfig
{
    public const string COMPANY_NAME = "ParasiteGameStudio";
    public const string GAME_NAME = "SpaceCasino";
    // v3: ホーム惑星の手続き地形シード（SaveData.PlanetSeed）を追加
    // v4: ホーム惑星にランドマーク（クレーター・メサ・地溝）を追加し地形が変わったため、
    //     旧セーブの建築物が地中や空中へずれないよう全スロットを破棄する
    // v5: 緑化段階を不可逆化するため、最高到達段階と報酬受領履歴を追加
    // v6: 緑化ポイントの基準値（初期配置分）を追加し、算出式を平方根ベースへ変更
    //
    // 【この番号を上げるとき】
    // フィールドを足しただけなら上げなくてよい（MessagePack は欠けたフィールドを既定値で読む）。
    // 上げるのは「読み込み時に古いデータを書き換える必要がある」ときで、そのときは
    // SaveMigrator.Migrations に v{N} → v{N+1} の変換を1本足すこと。番号だけ上げて変換を
    // 足さないと、SaveMigrator が変換不能と判断してそのスロットを破棄する。
    public const int SAVE_VERSION = 6;

    /// <summary>
    /// 読み込みを許す最小のセーブバージョン。これ未満のセーブは破棄して新規扱いにする。
    ///
    /// ⚠️ フィールドが増えた・名前が変わった程度で上げないこと。それは <see cref="SaveMigrator"/> の仕事で、
    ///    ここを上げるのは「データを直しようがない」変更のときだけである（例：v4 の地形変更。
    ///    保存済みの建築物が地中や空中へずれるため、変換では救えなかった）。
    ///    上げた分だけプレイヤーの進行が消えるので、上げた理由を必ず上のコメント欄に残すこと。
    ///
    /// v6: v5 以前は緑化ポイントの基準値（シーン初期配置分）を後から算出できない。
    ///     0 のまま読むと初期配置の木を「自分で建てた分」と誤認して緑化段階が最大になるため破棄する。
    /// </summary>
    public const int MINIMUM_COMPATIBLE_SAVE_VERSION = 6;

    public const float AUTO_SAVE_INTERVAL = 180f;
    public const int BACKUP_GENERATIONS = 3;
    public const int ARCHIVE_GENERATIONS = 3;

    /// <summary>
    /// プレイヤーが保持できるセーブスロットの上限。スロット番号は 1〜この値。
    ///
    /// ⚠️ 減らすときは注意。上限を超えた番号のスロットは選択画面に出なくなるだけで
    ///    ファイルは残るため、プレイヤーからは「セーブが消えた」ように見える。
    /// </summary>
    public const int MAX_SAVE_SLOTS = 5;

    /// <summary>スロットのサムネイル画像を入れるサブフォルダ名。</summary>
    public const string THUMBNAIL_FOLDER_NAME = ".thumbs";

    /// <summary>製品版のセーブフォルダキー。</summary>
    private const string FULL_FOLDER_KEY = "save";

    /// <summary>体験版・プレイテスト版のセーブフォルダキー。</summary>
    private const string DEMO_FOLDER_KEY = "demo";

    /// <summary>セーブフォルダの中でスロットを入れるサブフォルダ名。</summary>
    public const string SAVES_FOLDER_NAME = ".saves";

    public enum LogLevel
    {
        None,
        Error,
        Warning,
        Info,
        Verbose
    }

    public static LogLevel CurrentLogLevel = LogLevel.Info;

    /// <summary>
    /// セーブフォルダのキー。
    ///
    /// ⚠️ ここにアプリバージョンや <see cref="SAVE_VERSION"/> を混ぜてはいけない。
    ///    混ぜるとバージョンを上げた瞬間に別フォルダを見に行き、引き継ぎが無言で切れる
    ///    （実際 v0.7.2 まではそうなっていた）。バージョン差の吸収は
    ///    <see cref="SaveMigrator"/> が読み込み時に行う。
    /// </summary>
    public static string GetVersionKey()
    {
        // 体験版・プレイテスト版は製品版と persistentDataPath を共有するのでフォルダだけ分ける。
        // プレイテスト版も体験版と同じキーを使う（旧プレイテスト版＝旧 DEMO_BUILD のセーブを引き継ぐため）。
        // ここを DemoBuild.IsDemo で分岐させてはいけない（IsDemo が false の製品版で
        // MigrateOldVersionFolders が走る前提と噛み合わせるため、デファインで確定させる）。
        return UsesDemoSaveFolder ? GetDemoVersionKey() : FULL_FOLDER_KEY;
    }

    /// <summary>体験版セーブフォルダの固定キー（製品版の取り込み処理からも参照する）</summary>
    public static string GetDemoVersionKey()
    {
        return DEMO_FOLDER_KEY;
    }

    /// <summary>製品版セーブフォルダの固定キー（体験版側の除外判定から参照する）</summary>
    public static string GetFullVersionKey()
    {
        return FULL_FOLDER_KEY;
    }

    /// <summary>
    /// このビルドが体験版フォルダを使う制限つきビルドかどうか。
    /// <see cref="GetVersionKey"/> と同じデファインで判定すること（DemoBuild.IsDemo で代用しない）。
    /// </summary>
    public static bool UsesDemoSaveFolder
    {
#if DEMO_BUILD || PLAYTEST_BUILD
        get => true;
#else
        get => false;
#endif
    }

    /// <summary>
    /// フォルダキーを固定化する前に体験版が使っていたキー（demo_v1 … demo_v{SAVE_VERSION}）。
    /// 取り込み元の探索と、製品版が体験版フォルダに触らないための除外判定に使う。
    /// </summary>
    public static IEnumerable<string> EnumerateLegacyDemoFolderKeys()
    {
        for (int v = 1; v <= SAVE_VERSION; v++)
            yield return $"demo_v{v}";
    }

    private static readonly global::System.Lazy<string> s_PersistentRoot =
        new global::System.Lazy<string>(() => ResolvePersistentRoot(
            global::System.Environment.GetCommandLineArgs(), Application.persistentDataPath));

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdentity
    {
        public uint Attributes;
        public global::System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public global::System.Runtime.InteropServices.ComTypes.FILETIME AccessTime;
        public global::System.Runtime.InteropServices.ComTypes.FILETIME WriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(
        Microsoft.Win32.SafeHandles.SafeFileHandle handle, out FileIdentity information);

    private static void VerifySingleFileLink(string path)
    {
        // ハードリンクはReparsePointにならないため、公開Windows APIで実体の共有を拒否する。
        using (var stream = new global::System.IO.FileStream(path, global::System.IO.FileMode.Open,
            global::System.IO.FileAccess.Read, global::System.IO.FileShare.ReadWrite | global::System.IO.FileShare.Delete))
        {
            if (!GetFileInformationByHandle(stream.SafeFileHandle, out var identity) || identity.NumberOfLinks != 1)
                throw new global::System.ArgumentException("検証保存先のファイル実体が独立していません。");
        }
    }

    // 明示指定された検証保存先は、通常データと重ならない既存フォルダだけを許可する。
    // 不正な指定を通常保存先へ戻すと原本を変更するため、例外で読み書きを拒否する。
    private static string ResolvePersistentRoot(string[] args, string originalRoot)
    {
        const string option = "-spacecasinoTestDataRoot";
        string requested = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], option, global::System.StringComparison.Ordinal)) continue;
            if (requested != null || i + 1 >= args.Length)
                throw new global::System.ArgumentException("検証保存先の指定が重複しているか、値がありません。");
            requested = args[++i];
        }
        if (requested == null)
        {
            if (global::System.Array.IndexOf(args, "-spacecasinoPlayerAutomation") >= 0)
                throw new global::System.ArgumentException("入力検証には明示した隔離保存先が必要です。");
            return originalRoot;
        }
        if (Application.platform != RuntimePlatform.WindowsEditor && Application.platform != RuntimePlatform.WindowsPlayer)
            throw new global::System.ArgumentException("検証保存先の指定はWindows版でのみ使用できます。");
        // Windowsのデバイス表記・短縮名・末尾の別名を許すと文字列の重複検査を回避できる。
        // 検証用フォルダは通常保存先と同じドライブの、通常の長いパス表記に限定する。
        if (requested.StartsWith("\\\\", global::System.StringComparison.Ordinal) ||
            requested.Replace('\\', '/').Split('/').Any(part => part.EndsWith(".") || part.EndsWith(" ") || part.Contains("~")))
            throw new global::System.ArgumentException("検証保存先にデバイス表記や短縮名は使用できません。");
        if (!global::System.IO.Path.IsPathFullyQualified(requested))
            throw new global::System.ArgumentException("検証保存先には絶対パスを指定してください。");

        string root = global::System.IO.Path.GetFullPath(requested);
        string original = global::System.IO.Path.GetFullPath(originalRoot);
        if (!string.Equals(global::System.IO.Path.GetPathRoot(root), global::System.IO.Path.GetPathRoot(original), global::System.StringComparison.OrdinalIgnoreCase))
            throw new global::System.ArgumentException("検証保存先は通常保存先と同じドライブに作成してください。");
        string normalizedRoot = root.TrimEnd('/', '\\');
        string normalizedOriginal = original.TrimEnd('/', '\\');
        var comparison = global::System.StringComparison.OrdinalIgnoreCase;
        if (normalizedRoot.Equals(normalizedOriginal, comparison) ||
            normalizedRoot.StartsWith(normalizedOriginal + global::System.IO.Path.DirectorySeparatorChar, comparison) ||
            normalizedOriginal.StartsWith(normalizedRoot + global::System.IO.Path.DirectorySeparatorChar, comparison))
            throw new global::System.ArgumentException("検証保存先は通常保存先と重ねられません。");

        var directory = new global::System.IO.DirectoryInfo(root);
        if (!directory.Exists)
            throw new global::System.ArgumentException("検証保存先を先に作成してください。");
        for (var current = directory; current != null; current = current.Parent)
            if ((current.Attributes & global::System.IO.FileAttributes.ReparsePoint) != 0)
                throw new global::System.ArgumentException("検証保存先にリンクやジャンクションは使用できません。");
        var pending = new global::System.Collections.Generic.Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            foreach (string entry in global::System.IO.Directory.EnumerateFileSystemEntries(pending.Pop()))
            {
                var attributes = global::System.IO.File.GetAttributes(entry);
                if ((attributes & global::System.IO.FileAttributes.ReparsePoint) != 0)
                    throw new global::System.ArgumentException("検証保存先の中にリンクやジャンクションは使用できません。");
                if ((attributes & global::System.IO.FileAttributes.Directory) != 0) pending.Push(entry);
                else VerifySingleFileLink(entry);
            }
        }
        string marker = global::System.IO.Path.Combine(root, ".spacecasino-test-root");
        if (!global::System.IO.File.Exists(marker) ||
            (global::System.IO.File.GetAttributes(marker) & global::System.IO.FileAttributes.ReparsePoint) != 0 ||
            global::System.IO.File.ReadAllText(marker).Trim() != "SpaceCasino test data v1")
            throw new global::System.ArgumentException("検証保存先の確認ファイルがありません。");
        return root;
    }

    // 入力検証は通常保存先では起動できない。ファイル受付時にも同じ保護検査を通す。
    internal static string ResolveExplicitTestRoot(string[] args, string originalRoot)
    {
        if (global::System.Array.IndexOf(args, "-spacecasinoTestDataRoot") < 0)
            throw new global::System.ArgumentException("入力検証には明示した隔離保存先が必要です。");
        return ResolvePersistentRoot(args, originalRoot);
    }

    // ローカルゲストテスト時はセーブ保存先を隔離サブフォルダへ退避する
    // （同一PCのホスト＝エディタと同じ persistentDataPath を共有するため）。
    static string PersistentRoot()
    {
        string segment = SpaceCasino.Network.LocalNetConfig.SavePathSegment;
        return string.IsNullOrEmpty(segment)
            ? s_PersistentRoot.Value
            : System.IO.Path.Combine(s_PersistentRoot.Value, segment);
    }

    /// <summary>セーブフォルダの根（<c>.data/&lt;hash&gt;</c>）。スロットは直下の <c>.saves</c> に入る。</summary>
    public static string GetSaveFolderRootPath()
    {
        string versionHash = SaveEncryption.ObfuscateFolderName(GetVersionKey());
        return System.IO.Path.Combine(
            PersistentRoot(),
            ".cache",
            ".data",
            versionHash
        );
    }

    public static string GetSaveDirectoryPath()
    {
        return System.IO.Path.Combine(GetSaveFolderRootPath(), SAVES_FOLDER_NAME);
    }

    /// <summary>
    /// スロットのサムネイル画像を置くフォルダ（<c>&lt;セーブフォルダ根&gt;/.thumbs</c>）。
    ///
    /// ⚠️ <see cref="GetSaveDirectoryPath"/> の中には置かないこと。旧フォルダの取り込み
    ///    （SaveFileManager.CollectImportSlots）はあのフォルダを総なめして
    ///    「slot{N}」か「slot{N}_backup_*」に当てはまらないファイルを無視するだけなので
    ///    壊れはしないが、バックアップ世代の掃除と同じ土俵に画像を置く理由が無い。
    /// </summary>
    public static string GetThumbnailDirectoryPath()
    {
        return System.IO.Path.Combine(GetSaveFolderRootPath(), THUMBNAIL_FOLDER_NAME);
    }

    /// <summary>スロット番号に対応するサムネイル画像（PNG）のパス。</summary>
    public static string GetSlotThumbnailPath(int slotNumber)
    {
        return System.IO.Path.Combine(GetThumbnailDirectoryPath(), $"slot{slotNumber}.png");
    }

    public static string GetOldBaseDirectoryPath()
    {
        return System.IO.Path.Combine(
            PersistentRoot(),
            ".cache",
            ".data",
            "old"
        );
    }

    public static string GetDataDirectoryPath()
    {
        return System.IO.Path.Combine(
            PersistentRoot(),
            ".cache",
            ".data"
        );
    }

    public static string GetArchiveBaseDirectoryPath()
    {
        return System.IO.Path.Combine(
            PersistentRoot(),
            ".cache",
            ".data",
            ".archives"
        );
    }

    /// <summary>
    /// 設定ファイル（config.dat）のパス。制限つきビルドは製品版と別ファイルにする。
    ///
    /// 【重要】製品版・体験版・プレイテスト版は companyName / productName が同じなので
    /// persistentDataPath を共有する。config.dat は（セーブスロットと違って）バージョンキーの
    /// フォルダの外にあるため、共用のままだと制限つきビルドを1回起動しただけで
    /// LastLaunchedVersion が上書きされ、次に製品版を起動したときCBTリセットが誤爆して
    /// 製品版のセーブが全消しになる。ファイル自体を分けてこの経路を断つ。
    /// （体験版とプレイテスト版の間では共用のまま＝セーブフォルダ共用の方針と揃える）
    /// </summary>
    public static string GetConfigFilePath()
    {
        return System.IO.Path.Combine(
            PersistentRoot(),
#if DEMO_BUILD || PLAYTEST_BUILD
            "config_demo.dat"
#else
            "config.dat"
#endif
        );
    }
}
