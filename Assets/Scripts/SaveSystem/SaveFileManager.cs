using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MessagePack;
using UnityEngine;

public static partial class SaveFileManager
{
    private static ISaveStorage _storage = new LocalFileStorage();

    public static void SetStorage(ISaveStorage storage) => _storage = storage;

    private static void Log(string message, SaveSystemConfig.LogLevel level = SaveSystemConfig.LogLevel.Info)
    {
        if (SaveSystemConfig.CurrentLogLevel >= level)
            Debug.Log($"[SaveFileManager] {message}");
    }

    private static void EnsureSaveDirectoryExists()
    {
        string savePath = SaveSystemConfig.GetSaveDirectoryPath();
        if (!_storage.DirectoryExists(savePath))
        {
            _storage.CreateDirectory(savePath);
            Log($"Created save directory: {savePath}");
        }
    }

    /// <summary>
    /// 体験版が固定キー化する前に使っていたフォルダ名（難読化ハッシュ）の一覧。
    /// 製品版がこれらを掴まないよう、取り込み・アーカイブの両方で除外に使う。
    /// </summary>
    private static HashSet<string> BuildLegacyDemoFolderHashes()
    {
        var hashes = new HashSet<string>();
        foreach (string key in SaveSystemConfig.EnumerateLegacyDemoFolderKeys())
            hashes.Add(SaveEncryption.ObfuscateFolderName(key));
        return hashes;
    }

    public static void MigrateOldVersionFolders()
    {
        try
        {
            string dataDir = SaveSystemConfig.GetDataDirectoryPath();
            if (!_storage.DirectoryExists(dataDir)) return;

            string currentVersionHash = SaveEncryption.ObfuscateFolderName(SaveSystemConfig.GetVersionKey());
            // 固定キーの2フォルダ（製品版・体験版）は現役なのでアーカイブ対象から除外する。
            // ⚠️ 呼び出し側が !DemoBuild.IsDemo で守っているが、ここでも製品版フォルダを名指しで
            //    守っておくこと。体験版ビルドからこれが走ると、製品版のセーブが丸ごと .archives へ
            //    移され、3世代で削除される。
            // 固定キー化する前の体験版フォルダ（demo_v2 等）も、体験版ビルドがまだ取り込んでいない
            // 可能性があるため触らない（アーカイブは3世代で刈られるので、退避＝消失になりうる）。
            string demoVersionHash = SaveEncryption.ObfuscateFolderName(SaveSystemConfig.GetDemoVersionKey());
            string fullVersionHash = SaveEncryption.ObfuscateFolderName(SaveSystemConfig.GetFullVersionKey());
            HashSet<string> legacyDemoHashes = BuildLegacyDemoFolderHashes();
            string archiveBaseDir = SaveSystemConfig.GetArchiveBaseDirectoryPath();

            foreach (string subDir in _storage.GetDirectories(dataDir))
            {
                string dirName = Path.GetFileName(subDir);
                if (dirName == "old" || dirName == ".archives" ||
                    dirName == currentVersionHash || dirName == demoVersionHash ||
                    dirName == fullVersionHash ||
                    legacyDemoHashes.Contains(dirName)) continue;

                if (!_storage.DirectoryExists(archiveBaseDir))
                    _storage.CreateDirectory(archiveBaseDir);

                string destDir = Path.Combine(archiveBaseDir, dirName);

                if (_storage.DirectoryExists(destDir))
                {
                    Log($"Archive already exists: {dirName}", SaveSystemConfig.LogLevel.Warning);
                    continue;
                }

                _storage.Move(subDir, destDir);
                Log($"Archived: {dirName}");
            }

            PruneOldArchives();
        }
        catch (Exception ex)
        {
            Log($"Failed to migrate: {ex.Message}", SaveSystemConfig.LogLevel.Error);
        }
    }

    /// <summary>
    /// バージョン別フォルダ運用だった頃のセーブを、固定フォルダへ1回だけ取り込む。
    ///
    /// v0.7.2 までフォルダ名に <c>{Application.version}_v{SAVE_VERSION}</c> が入っていたため、
    /// アプリを更新するたびに別フォルダを見に行って引き継ぎが切れていた。その頃のセーブを拾う。
    ///
    /// ・現行フォルダに既にセーブがある場合は取り込まない（進行中のデータを上書きしない）。
    /// ・いずれの場合もマーカーを書いて以後スキップする（削除したセーブが復活しないようにする）。
    /// ・コピー元は消さない。失敗しても元データは無傷で残る。
    ///
    /// ⚠️ <see cref="MigrateOldVersionFolders"/> より先に呼ぶこと。あちらは旧フォルダを
    ///    <c>.archives</c> へ動かし、3世代を超えた分を削除するため、後から呼ぶと取り込み元が消える。
    /// </summary>
    public static void ImportLegacySavesIfNeeded()
    {
        try
        {
            string currentSavesDir = SaveSystemConfig.GetSaveDirectoryPath();
            string markerPath = Path.Combine(SaveSystemConfig.GetSaveFolderRootPath(), ".imported_legacy");

            // 前回の取り込みが移動の途中で落ちていたら、まずその続きを済ませる
            DrainImportStaging(currentSavesDir);

            if (File.Exists(markerPath)) return;

            if (HasAnySaveData(currentSavesDir))
            {
                // 既に現行フォルダで遊んでいる。取り込みは行わないが、判断は済ませて記録する
                WriteImportMarker(markerPath, "現行フォルダに既存のセーブがあるため取り込みなし");
                return;
            }

            var slots = new Dictionary<int, ImportSlot>();
            CollectImportSlots(SaveSystemConfig.UsesDemoSaveFolder, slots);

            // 製品版のときは体験版セーブも同じ土俵に載せ、スロットごとに新しい方を採る。
            // ⚠️ 「どちらか一方のフォルダ群だけを取り込む」にしてはいけない。旧製品版フォルダに
            //    スロット2、体験版フォルダにスロット1、のように散っていると片方が永久に失われる
            //    （取り込みはどちらも1回しか判断されず、取り込み元は後でアーカイブから刈られる）。
            bool consideredDemo = false;
            if (!SaveSystemConfig.UsesDemoSaveFolder && !DemoBuild.IsDemo && IsDemoImportStillAllowed())
            {
                consideredDemo = CollectImportSlots(true, slots) > 0;
            }

            if (slots.Count == 0)
            {
                WriteImportMarker(markerPath, "取り込み元が見つからなかった");
                return;
            }

            int copied = ImportSlots(slots, currentSavesDir);
            WriteImportMarker(markerPath, $"{slots.Count} スロット / {copied} ファイル");

            // 体験版セーブも一緒に判断したのなら、体験版取り込みの枠もここで閉じる
            // （見つからなかったときは閉じない。あとから体験版を入れて遊んだ人を締め出さないため）
            if (consideredDemo)
                WriteImportMarker(GetDemoImportMarkerPath(), "旧フォルダの取り込みとまとめて判断済み");

            Log($"旧バージョンのセーブを固定フォルダへ取り込みました（{slots.Count} スロット / {copied} ファイル）");
        }
        catch (Exception ex)
        {
            // 取り込みに失敗しても起動は続ける（コピー元は消していないので、次の手立ては残っている）。
            // ⚠️ Log() は水準に関わらず Debug.Log なので、ここは明示的に LogError にする。
            //    黙って進行が引き継がれないまま新規ゲームが始まる事故を見逃さないため。
            Debug.LogError($"[SaveFileManager] 旧バージョンのセーブの取り込みに失敗しました: {ex}");
        }
    }

    private static void WriteImportMarker(string markerPath, string detail)
    {
        try
        {
            string dir = Path.GetDirectoryName(markerPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(markerPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {detail}");
        }
        catch (Exception ex)
        {
            Log($"取り込みマーカーの書き込みに失敗しました: {ex.Message}", SaveSystemConfig.LogLevel.Warning);
        }
    }

    /// <summary>取り込み元の候補（1つの <c>.saves</c> ディレクトリぶん）。</summary>
    private sealed class ImportSlot
    {
        /// <summary>
        /// スロット本体のパス。本体が失われバックアップ世代だけ残っているスロットでは null になる
        /// （その場合はバックアップだけを運び、読み込み側がそこから復元する）。
        /// </summary>
        public string MainFile;

        /// <summary>本体の更新日時。同じスロットが複数フォルダにあるとき、新しい方を採るのに使う。</summary>
        public DateTime WrittenUtc;

        /// <summary>本体があったフォルダ。バックアップ世代も必ずここからだけ運ぶ。</summary>
        public string SavesDir;
    }

    /// <summary>
    /// 取り込みで拾うスロット番号の上限。ゲームが使うのは 1〜10、ストア撮影ツールが 90 番台。
    /// スロットのファイル名は難読化されていて番号が読めないため、ここまでを総当たりで対応表にする。
    /// </summary>
    private const int MAX_IMPORTABLE_SLOT = 200;

    private static Dictionary<string, int> _slotFileNameMap;

    /// <summary>難読化されたスロットのファイル名からスロット番号を引く対応表。</summary>
    private static Dictionary<string, int> BuildSlotFileNameMap()
    {
        if (_slotFileNameMap != null) return _slotFileNameMap;

        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int n = 1; n <= MAX_IMPORTABLE_SLOT; n++)
            map[SaveEncryption.ObfuscateFilename($"slot{n}")] = n;

        _slotFileNameMap = map;
        return map;
    }

    /// <summary>
    /// そのフォルダにプレイヤーのセーブ（本体またはバックアップ世代）があるか。
    ///
    /// ⚠️ 「ファイルが1つでもあるか」では見ないこと。書き込み中の一時ファイル（<c>.tmp</c>）や
    ///    マーカーだけが残っている状態を「セーブあり」と誤判定し、本来できるはずの取り込みが止まる。
    /// ⚠️ 逆に本体だけを見るのも不足。本体が消えてバックアップ世代だけ残っているフォルダを
    ///    「空」と判定すると、そこへ別のフォルダのセーブを流し込んで両者を混ぜてしまう。
    /// </summary>
    private static bool HasAnySaveData(string savesDir)
    {
        if (!Directory.Exists(savesDir)) return false;

        Dictionary<string, int> slotNames = BuildSlotFileNameMap();
        foreach (string file in Directory.GetFiles(savesDir))
        {
            string name = Path.GetFileName(file);
            if (slotNames.ContainsKey(name)) return true;
            if (TryParseBackupSlotNumber(name, out _)) return true;
        }
        return false;
    }

    /// <summary>ファイル名が <c>slot{N}_backup_*.dat</c> なら true を返し、N を取り出す。</summary>
    private static bool TryParseBackupSlotNumber(string fileName, out int slotNumber)
    {
        slotNumber = 0;

        if (!fileName.StartsWith("slot", StringComparison.OrdinalIgnoreCase)) return false;
        if (!fileName.EndsWith(".dat", StringComparison.OrdinalIgnoreCase)) return false;

        int markerIndex = fileName.IndexOf("_backup_", StringComparison.OrdinalIgnoreCase);
        if (markerIndex <= 4) return false;

        string digits = fileName.Substring(4, markerIndex - 4);
        return int.TryParse(digits, out slotNumber) && slotNumber > 0;
    }

    /// <summary>
    /// そのスロットファイルが、このビルドで実際に読めるか（復号でき、対応バージョンの範囲内か）。
    ///
    /// 取り込みの前にこれを見ること。更新日時だけで選ぶと、対応外バージョンのセーブを
    /// わざわざコピーしてから読み込み時に破棄する羽目になり、
    /// 「1回だけ」の取り込み枠を無駄撃ちしたうえで本当に使えるセーブを取り逃がす。
    /// </summary>
    private static bool IsUsableSlotFile(string path)
    {
        try
        {
            byte[] secured = File.ReadAllBytes(path);
            byte[] serialized = SaveEncryption.VerifyDecryptDecompress(secured);
            SaveData data = MessagePackSerializer.Deserialize<SaveData>(serialized);

            if (data == null) return false;
            return data.Version >= SaveSystemConfig.MINIMUM_COMPATIBLE_SAVE_VERSION &&
                   data.Version <= SaveSystemConfig.SAVE_VERSION;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 取り込み元になりうるスロットを集めて <paramref name="into"/> へ積む。
    /// <c>.data</c> 直下と <c>.archives</c> 配下の両方を見る。
    ///
    /// ⚠️ 選別は「フォルダ単位」ではなく「スロット単位」で行うこと。フォルダの中で一番新しい
    ///    ファイルの日時でフォルダごと順位付けすると、別のスロットのせいで順位が上がった
    ///    古いフォルダが、そのスロットについては新しいフォルダに勝ってしまう。
    /// </summary>
    /// <param name="wantDemoFolders">true なら体験版フォルダだけ、false なら体験版以外だけを見る</param>
    /// <param name="into">スロット番号ごとに「一番新しい本体」を保持する辞書。呼び出しをまたいで積み増せる</param>
    /// <returns>見つかった使えるスロット本体の数（採用されたかどうかに関わらず数える）</returns>
    private static int CollectImportSlots(bool wantDemoFolders, Dictionary<int, ImportSlot> into)
    {
        Dictionary<string, int> slotNames = BuildSlotFileNameMap();

        HashSet<string> demoHashes = BuildLegacyDemoFolderHashes();
        demoHashes.Add(SaveEncryption.ObfuscateFolderName(SaveSystemConfig.GetDemoVersionKey()));

        string currentHash = SaveEncryption.ObfuscateFolderName(SaveSystemConfig.GetVersionKey());
        string dataDir = SaveSystemConfig.GetDataDirectoryPath();
        string archiveDir = SaveSystemConfig.GetArchiveBaseDirectoryPath();

        int found = 0;

        // 本体が失われバックアップだけ残っているスロットの控え。
        // 本体を持つフォルダが1つも見つからなかったスロットについてだけ、最後に採用する。
        var backupOnly = new Dictionary<int, ImportSlot>();

        foreach (string baseDir in new[] { dataDir, archiveDir })
        {
            if (!Directory.Exists(baseDir)) continue;
            bool isArchive = baseDir == archiveDir;

            foreach (string versionDir in Directory.GetDirectories(baseDir))
            {
                string dirName = Path.GetFileName(versionDir);
                if (dirName == "old" || dirName == ".archives") continue;

                if (demoHashes.Contains(dirName) != wantDemoFolders) continue;

                // .data 直下の現行フォルダは取り込み先そのものなので候補にしない。
                // ⚠️ .archives 配下に同名のフォルダがあるのは「固定キーを知らない旧ビルドが
                //    現行フォルダごと退避した」場合で、これは立派な取り込み元である。除外しないこと。
                if (!isArchive && dirName == currentHash) continue;

                string savesDir = Path.Combine(versionDir, SaveSystemConfig.SAVES_FOLDER_NAME);
                if (!Directory.Exists(savesDir)) continue;

                foreach (string file in Directory.GetFiles(savesDir))
                {
                    string fileName = Path.GetFileName(file);

                    // バックアップ世代は本体の付属物として扱う。本体を持つフォルダが1つも
                    // 無かったスロットのぶんだけ、あとで拾い上げる
                    if (TryParseBackupSlotNumber(fileName, out int backupSlot))
                    {
                        if (!IsUsableSlotFile(file)) continue;

                        DateTime backupWritten = File.GetLastWriteTimeUtc(file);
                        if (backupOnly.TryGetValue(backupSlot, out ImportSlot knownBackup) &&
                            knownBackup.WrittenUtc >= backupWritten)
                        {
                            continue;
                        }

                        backupOnly[backupSlot] = new ImportSlot
                        {
                            MainFile = null,
                            WrittenUtc = backupWritten,
                            SavesDir = savesDir,
                        };
                        continue;
                    }

                    // 対応表に無いもの（一時ファイル・マーカー）は拾わない
                    if (!slotNames.TryGetValue(fileName, out int slotNumber)) continue;
                    if (!IsUsableSlotFile(file)) continue;

                    found++;

                    DateTime written = File.GetLastWriteTimeUtc(file);
                    if (into.TryGetValue(slotNumber, out ImportSlot existing) && existing.WrittenUtc >= written)
                        continue;

                    into[slotNumber] = new ImportSlot
                    {
                        MainFile = file,
                        WrittenUtc = written,
                        SavesDir = savesDir,
                    };
                }
            }
        }

        // 本体がどこにも無かったスロットは、読めるバックアップ世代だけでも運ぶ。
        // ⚠️ 捨ててはいけない。取り込み元は直後に .archives へ退避され、3世代を超えると削除される。
        //    LoadAsync は本体が無いときバックアップから復元するので、運びさえすれば救える。
        foreach (KeyValuePair<int, ImportSlot> pair in backupOnly)
        {
            if (into.ContainsKey(pair.Key)) continue;

            into[pair.Key] = pair.Value;
            found++;
        }

        return found;
    }

    private static string GetImportStagingPath()
    {
        return Path.Combine(SaveSystemConfig.GetSaveFolderRootPath(), ".import_staging");
    }

    /// <summary>
    /// 選んだスロットを現行フォルダへ運ぶ。
    ///
    /// ⚠️ 直接 <c>.saves</c> へコピーしないこと。途中で失敗すると中途半端なファイルが残り、
    ///    次の起動で「現行フォルダにセーブあり」と誤判定されて取り込みが永久に閉じる。
    ///    いったん作業フォルダへ全部コピーし、そのあとで移す。
    /// </summary>
    /// <returns>実際に運んだファイル数</returns>
    private static int ImportSlots(Dictionary<int, ImportSlot> slots, string currentSavesDir)
    {
        string stagingDir = GetImportStagingPath();

        // ⚠️ 残っている作業フォルダを消してから始めてはいけない。前回（同じ起動の中の別の取り込みを
        //    含む）が移動の途中で落ちて残したものかもしれず、消すと運びきれなかったぶんが失われる。
        //    まず続きを片付け、それでも残るなら今回の取り込みは見送る。
        DrainImportStaging(currentSavesDir);
        if (Directory.Exists(stagingDir))
        {
            Log("前回の取り込みが完了していないため、今回の取り込みは見送ります",
                SaveSystemConfig.LogLevel.Warning);
            return 0;
        }

        try
        {
            Directory.CreateDirectory(stagingDir);

            foreach (KeyValuePair<int, ImportSlot> pair in slots)
            {
                ImportSlot slot = pair.Value;

                // 本体が失われバックアップだけ残っているスロットでは MainFile が null になる
                if (slot.MainFile != null)
                    File.Copy(slot.MainFile, Path.Combine(stagingDir, Path.GetFileName(slot.MainFile)));

                // ⚠️ バックアップ世代は本体を採ったフォルダのものだけを運ぶこと。
                //    別フォルダのぶんを混ぜると、あとで本体が読めなくなったときに
                //    まったく別のプレイ内容で「復元」してしまう。
                foreach (string backup in Directory.GetFiles(slot.SavesDir, $"slot{pair.Key}_backup_*.dat"))
                {
                    string dest = Path.Combine(stagingDir, Path.GetFileName(backup));
                    if (File.Exists(dest)) continue;
                    File.Copy(backup, dest);
                }
            }
        }
        catch
        {
            // コピー段階の失敗はまだ現行フォルダに触れていないので、作業フォルダごと捨ててやり直せる
            try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true); }
            catch { /* 後始末の失敗は握る（元データは無傷） */ }
            throw;
        }

        // ⚠️ この先で落ちたら作業フォルダを残すこと。次の起動の DrainImportStaging が続きを行う。
        //    消してしまうと「現行フォルダに一部だけある＝取り込み済み」と誤判定され、
        //    運びきれなかったスロットが永久に失われる。
        return DrainImportStaging(currentSavesDir);
    }

    /// <summary>
    /// 作業フォルダに残っているファイルを現行フォルダへ移す。
    /// 前回の取り込みが移動の途中で落ちていた場合の続きをここで行うため、取り込みの入口で必ず呼ぶこと。
    /// </summary>
    /// <returns>移したファイル数</returns>
    private static int DrainImportStaging(string currentSavesDir)
    {
        string stagingDir = GetImportStagingPath();
        if (!Directory.Exists(stagingDir)) return 0;

        if (!Directory.Exists(currentSavesDir))
            Directory.CreateDirectory(currentSavesDir);

        int moved = 0;
        foreach (string file in Directory.GetFiles(stagingDir))
        {
            string dest = Path.Combine(currentSavesDir, Path.GetFileName(file));

            // 既に運び終えていたぶん。作業フォルダ側を落として次へ進む
            if (File.Exists(dest))
            {
                File.Delete(file);
                continue;
            }

            File.Move(file, dest);
            moved++;
        }

        // 空になったときだけ片付ける（残っていれば次の起動で続きから）
        if (Directory.GetFiles(stagingDir).Length == 0)
        {
            try { Directory.Delete(stagingDir, true); }
            catch (Exception ex)
            {
                Log($"取り込み作業フォルダの後始末に失敗しました: {ex.Message}", SaveSystemConfig.LogLevel.Warning);
            }
        }

        return moved;
    }

    /// <summary>
    /// 体験版・プレイテスト版のセーブを製品版の現行フォルダへ1回だけ取り込む。
    /// 現行フォルダに既にセーブがある場合は取り込まない。いずれの場合もマーカーを書いて以後スキップする。
    /// 体験版ビルド自身では何もしない。
    /// </summary>
    public static void TryImportDemoSaves()
    {
        if (DemoBuild.IsDemo) return;

        try
        {
            if (!IsDemoImportStillAllowed()) return;

            string markerPath = GetDemoImportMarkerPath();
            string currentSavesDir = SaveSystemConfig.GetSaveDirectoryPath();

            var slots = new Dictionary<int, ImportSlot>();

            // ⚠️ 体験版セーブが1つも無いときは、マーカーを書かずに黙って戻ること。
            //    ここで書いてしまうと、製品版を先に入れた人があとから体験版・プレイテスト版を
            //    入れて遊んでも、そのセーブが二度と取り込めなくなる。
            if (CollectImportSlots(true, slots) == 0) return;

            if (HasAnySaveData(currentSavesDir))
            {
                WriteImportMarker(markerPath, "製品版に既存のセーブがあるため取り込みなし");
                return;
            }

            int copied = ImportSlots(slots, currentSavesDir);
            WriteImportMarker(markerPath, $"体験版から {slots.Count} スロット / {copied} ファイル");
            Log($"体験版セーブを現行バージョンフォルダへ取り込みました（{slots.Count} スロット / {copied} ファイル）");
        }
        catch (Exception ex)
        {
            Debug.LogError($"[SaveFileManager] 体験版セーブの取り込みに失敗しました: {ex}");
        }
    }

    /// <summary>
    /// 体験版→製品版の取り込みマーカー。
    ///
    /// ⚠️ 置き場所は製品版フォルダ（固定パス）にすること。かつては取り込み元の体験版フォルダに
    ///    置いていたが、体験版フォルダ自体が「最新のものを選ぶ」可変の場所になったため、
    ///    別の体験版フォルダが最新になった瞬間に「1回だけ」の保証が消えていた。
    /// </summary>
    private static string GetDemoImportMarkerPath()
    {
        return Path.Combine(SaveSystemConfig.GetSaveFolderRootPath(), ".imported_from_demo");
    }

    /// <summary>
    /// 体験版→製品版の取り込みが、まだ一度も判断されていないか。
    /// 「製品版セーブを後から消しても体験版データが復活しない」ための判定である。
    /// </summary>
    private static bool IsDemoImportStillAllowed()
    {
        if (File.Exists(GetDemoImportMarkerPath())) return false;

        // 旧マーカー（体験版フォルダ側に置いていた時代のもの）。
        // 既に取り込み済みのプレイヤーを二重取り込みしないために見る。
        HashSet<string> demoHashes = BuildLegacyDemoFolderHashes();
        demoHashes.Add(SaveEncryption.ObfuscateFolderName(SaveSystemConfig.GetDemoVersionKey()));

        foreach (string baseDir in new[]
                 {
                     SaveSystemConfig.GetDataDirectoryPath(),
                     SaveSystemConfig.GetArchiveBaseDirectoryPath(),
                 })
        {
            if (!Directory.Exists(baseDir)) continue;

            foreach (string versionDir in Directory.GetDirectories(baseDir))
            {
                if (!demoHashes.Contains(Path.GetFileName(versionDir))) continue;
                if (File.Exists(Path.Combine(versionDir, ".imported_to_full"))) return false;
            }
        }

        return true;
    }

    private static void PruneOldArchives()
    {
        try
        {
            string archiveBaseDir = SaveSystemConfig.GetArchiveBaseDirectoryPath();
            if (!_storage.DirectoryExists(archiveBaseDir)) return;

            string[] archiveDirs = _storage.GetDirectories(archiveBaseDir);
            Array.Sort(archiveDirs, (a, b) => Directory.GetCreationTimeUtc(a).CompareTo(Directory.GetCreationTimeUtc(b)));

            int excess = archiveDirs.Length - SaveSystemConfig.ARCHIVE_GENERATIONS;
            for (int i = 0; i < excess; i++)
            {
                _storage.DeleteDirectory(archiveDirs[i], true);
                Log($"Pruned old archive: {Path.GetFileName(archiveDirs[i])}");
            }
        }
        catch (Exception ex)
        {
            Log($"Failed to prune: {ex.Message}", SaveSystemConfig.LogLevel.Error);
        }
    }

    private static string GetSlotFilePath(int slotNumber)
    {
        string slotName = $"slot{slotNumber}";
        string obfuscatedName = SaveEncryption.ObfuscateFilename(slotName);
        return Path.Combine(SaveSystemConfig.GetSaveDirectoryPath(), obfuscatedName);
    }

    private static string GetBackupFileName(int slotNumber)
    {
        string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        return $"slot{slotNumber}_backup_{timestamp}.dat";
    }

    public static async Task SaveAsync(SaveData data, int slotNumber)
    {
        try
        {
            EnsureSaveDirectoryExists();
            string filePath = GetSlotFilePath(slotNumber);

            if (_storage.Exists(filePath))
                await CreateBackupAsync(slotNumber);

            // ⚠️ シリアライズはメインスレッドに残すこと。SaveData はゲーム側が触り続けるので、
            //    別スレッドで読むと「読んでいる最中に書き換えられる」競合になる。
            //    ただしメインスレッドでも安全とは言い切れない。上の CreateBackupAsync で
            //    既に1回 await しているため、WriteRuntimeStateToCurrentSaveData を呼んだフレームとは
            //    別フレームになりうる。セーブ同士の競合は SaveManager の _slotWriteChain で
            //    直列化したが、この「スナップショットとシリアライズの間にゲーム側が
            //    SaveData を書き換える」窓は残っており、別途対処が要る。
            byte[] serialized = MessagePackSerializer.Serialize(data);

            // 圧縮・暗号化・署名は serialized（この時点で確定した byte[]）しか触らないので、
            // スレッドプールへ逃がしてメインスレッドを空けられる（実測で約9.4ms）
            byte[] secured = await Task.Run(() => SaveEncryption.CompressEncryptSign(serialized));

            await _storage.WriteAsync(filePath, secured);
            Log($"Saved slot {slotNumber} ({secured.Length} bytes)");
        }
        catch (Exception ex)
        {
            Log($"Failed to save slot {slotNumber}: {ex.Message}", SaveSystemConfig.LogLevel.Error);
            throw;
        }
    }

    public static void Save(SaveData data, int slotNumber)
    {
        try
        {
            EnsureSaveDirectoryExists();
            string filePath = GetSlotFilePath(slotNumber);

            if (_storage.Exists(filePath))
                CreateBackup(slotNumber);

            byte[] serialized = MessagePackSerializer.Serialize(data);
            byte[] secured = SaveEncryption.CompressEncryptSign(serialized);

            _storage.Write(filePath, secured);
            Log($"Saved slot {slotNumber} ({secured.Length} bytes)");
        }
        catch (Exception ex)
        {
            Log($"Failed to save slot {slotNumber}: {ex.Message}", SaveSystemConfig.LogLevel.Error);
            throw;
        }
    }

    /// <summary>
    /// スロットを読み込み、必要ならバージョン変換を掛けて返す。
    ///
    /// ⚠️ 戻り値の <see cref="SaveLoadResult.Status"/> を必ず見ること。
    ///    「ファイルが無い」と「読めたが捨てた」を <see cref="SaveLoadResult.IsNewSave"/> で区別せずに
    ///    進めると、空のデータを既存セーブとして扱って初期チップ・初期インベントリ・
    ///    シーン初期配置のスキャンが全部飛ぶ。
    /// </summary>
    public static async Task<SaveLoadResult> LoadAsync(int slotNumber)
    {
        string filePath = GetSlotFilePath(slotNumber);

        if (!_storage.Exists(filePath))
        {
            // ⚠️ 本体が無い＝新規、と即断しないこと。書き込みは一時ファイル→置換で行うので、
            //    置換の直前に落ちると本体だけ消えてバックアップ世代だけが残る。
            //    ここでバックアップを見ずに新規扱いにすると、その場の初期セーブ保存で
            //    残っていた世代まで押し流して進行が完全に消える。
            //    スロットを意図的に消したときは DeleteSlot がバックアップも消すので、
            //    「消したはずのセーブが復活する」ことはない。
            //    ⚠️ 「バックアップは在るのに1つも読めなかった」も新規扱いにしてはいけない。
            //    原因が一時的なロックだった場合、その場の初期セーブ保存と以後のオートセーブで、
            //    読めたはずの世代が3世代の枠から押し出されて消える。
            //    TryRestoreFromBackupAsync はその場合 Unreadable を返す。
            SaveLoadResult orphanBackup = await TryRestoreFromBackupAsync(slotNumber);
            if (orphanBackup != null)
            {
                if (orphanBackup.Status == SaveLoadStatus.Loaded)
                {
                    Log($"Slot {slotNumber}: 本体が見つからないためバックアップから復元しました",
                        SaveSystemConfig.LogLevel.Warning);
                }
                return orphanBackup;
            }

            Log($"Slot {slotNumber} does not exist", SaveSystemConfig.LogLevel.Warning);
            return new SaveLoadResult { Data = new SaveData(), Status = SaveLoadStatus.NewSave };
        }

        SaveLoadResult result;

        try
        {
            byte[] secured = await _storage.ReadAsync(filePath);
            byte[] serialized = SaveEncryption.VerifyDecryptDecompress(secured);
            SaveData data = MessagePackSerializer.Deserialize<SaveData>(serialized);

            result = AcceptLoadedData(data, $"slot {slotNumber}");
        }
        catch (Exception ex)
        {
            // InvalidDataException（HMAC不一致）もそれ以外も、やることは同じ＝バックアップを辿る。
            // ⚠️ ここは「壊れている」と決めつけない。ウイルス対策ソフトやクラウド同期の一時ロックでも
            //    同じ例外が出る。Unreadable にしておけば、上書きせずに次の起動でやり直せる。
            Log($"Failed to load slot {slotNumber}: {ex.Message}", SaveSystemConfig.LogLevel.Error);
            result = new SaveLoadResult { Data = null, Status = SaveLoadStatus.Unreadable };
        }

        if (result.Status == SaveLoadStatus.Loaded) return result;

        // 新しすぎるセーブは上書きを避けるためバックアップも探さない
        // （バックアップだけ古くて読めてしまうと、そちらで本体を潰すことになる）
        if (result.Status == SaveLoadStatus.TooNew) return result;

        SaveLoadResult backup = await TryRestoreFromBackupAsync(slotNumber);

        // 使える世代が見つかったときだけ差し替える。
        // ⚠️ それ以外は本体の判定を優先すること。本体が「古すぎる（Discarded）」と確定しているのに
        //    バックアップが読めなかったことを理由に Unreadable へ格上げすると、
        //    もう使えないと分かっているスロットで保存が永久に止まる。
        if (backup != null &&
            (backup.Status == SaveLoadStatus.Loaded || backup.Status == SaveLoadStatus.TooNew))
        {
            return backup;
        }

        return result;
    }

    /// <summary>
    /// 読み出せたデータのバージョンを判定し、必要なら現行バージョンへ変換する。
    /// </summary>
    private static SaveLoadResult AcceptLoadedData(SaveData data, string source)
    {
        if (data == null)
        {
            Log($"{source}: データが空でした", SaveSystemConfig.LogLevel.Error);
            return new SaveLoadResult { Data = null, Status = SaveLoadStatus.Unreadable };
        }

        if (data.Version > SaveSystemConfig.SAVE_VERSION)
        {
            // 新しいビルドで遊んだあと古いビルドを起動した場合。読まず、書かせない。
            Log($"{source}: セーブが新しいバージョン (v{data.Version}) で作られています。" +
                $"このビルド (v{SaveSystemConfig.SAVE_VERSION}) では読み込めないため、" +
                "このスロットへの保存も停止します",
                SaveSystemConfig.LogLevel.Error);
            return new SaveLoadResult { Data = null, Status = SaveLoadStatus.TooNew };
        }

        if (data.Version < SaveSystemConfig.MINIMUM_COMPATIBLE_SAVE_VERSION)
        {
            Log($"{source}: セーブが古すぎるため破棄します " +
                $"(v{data.Version} < v{SaveSystemConfig.MINIMUM_COMPATIBLE_SAVE_VERSION})",
                SaveSystemConfig.LogLevel.Warning);
            return new SaveLoadResult { Data = new SaveData(), Status = SaveLoadStatus.Discarded };
        }

        bool migrated = SaveMigrator.Migrate(data);

        if (data.Version != SaveSystemConfig.SAVE_VERSION)
        {
            // 変換が途中で止まった＝中身が中途半端。
            // ⚠️ ここを Discarded（＝新規扱い）にしてはいけない。原因は「SAVE_VERSION を上げたのに
            //    SaveMigrator.Migrations へ変換を足し忘れた」という実装ミスであり、
            //    新規扱いにすると全プレイヤーのセーブをその場で上書きして消すことになる。
            //    Unreadable にして書き込みを止めれば、変換を足したビルドを配れば元通りに読める。
            Log($"{source}: v{data.Version} から現行 v{SaveSystemConfig.SAVE_VERSION} へ変換できませんでした。" +
                "このスロットへの保存を停止します",
                SaveSystemConfig.LogLevel.Error);
            return new SaveLoadResult { Data = null, Status = SaveLoadStatus.Unreadable };
        }

        Log($"{source}: 読み込み完了 (Version: {data.Version}{(migrated ? " / 変換あり" : "")})");
        return new SaveLoadResult { Data = data, Status = SaveLoadStatus.Loaded, WasMigrated = migrated };
    }

    private static async Task CreateBackupAsync(int slotNumber)
    {
        try
        {
            string filePath = GetSlotFilePath(slotNumber);
            string backupPath = Path.Combine(SaveSystemConfig.GetSaveDirectoryPath(), GetBackupFileName(slotNumber));

            byte[] data = await _storage.ReadAsync(filePath);
            await _storage.WriteAsync(backupPath, data);
            CleanOldBackups(slotNumber);

            Log($"Created backup for slot {slotNumber}");
        }
        catch (Exception ex)
        {
            Log($"Failed to create backup: {ex.Message}", SaveSystemConfig.LogLevel.Error);
        }
    }

    private static void CreateBackup(int slotNumber)
    {
        try
        {
            string filePath = GetSlotFilePath(slotNumber);
            string backupPath = Path.Combine(SaveSystemConfig.GetSaveDirectoryPath(), GetBackupFileName(slotNumber));

            byte[] data = _storage.Read(filePath);
            _storage.Write(backupPath, data);
            CleanOldBackups(slotNumber);

            Log($"Created backup for slot {slotNumber}");
        }
        catch (Exception ex)
        {
            Log($"Failed to create backup: {ex.Message}", SaveSystemConfig.LogLevel.Error);
        }
    }

    private static void CleanOldBackups(int slotNumber)
    {
        try
        {
            string saveDir = SaveSystemConfig.GetSaveDirectoryPath();
            string pattern = $"slot{slotNumber}_backup_*.dat";

            var backupFiles = _storage.GetFiles(saveDir, pattern);
            Array.Sort(backupFiles);
            Array.Reverse(backupFiles);

            for (int i = SaveSystemConfig.BACKUP_GENERATIONS; i < backupFiles.Length; i++)
            {
                _storage.Delete(backupFiles[i]);
                Log($"Deleted old backup: {Path.GetFileName(backupFiles[i])}");
            }
        }
        catch (Exception ex)
        {
            Log($"Failed to clean backups: {ex.Message}", SaveSystemConfig.LogLevel.Error);
        }
    }

    /// <summary>
    /// バックアップ世代を新しい順に辿り、最初に「現行バージョンとして使える」ものを返す。
    ///
    /// 戻り値の意味:
    /// ・<see cref="SaveLoadStatus.Loaded"/> — 使える世代が見つかった
    /// ・<see cref="SaveLoadStatus.TooNew"/> — 新しいビルドのバックアップがあった（打ち切り）
    /// ・<see cref="SaveLoadStatus.Unreadable"/> — 世代は在るのに1つも読めなかった
    /// ・null — そもそも世代が無い、または全部「古すぎる」だけだった
    ///
    /// ⚠️ 「読めなかった」と「無かった」を呼び出し側が区別できるようにしておくこと。
    ///    同じ null にまとめると、読めなかっただけのスロットを新規セーブとして上書きしてしまう。
    /// </summary>
    private static async Task<SaveLoadResult> TryRestoreFromBackupAsync(int slotNumber)
    {
        bool sawUnreadable = false;

        try
        {
            string saveDir = SaveSystemConfig.GetSaveDirectoryPath();
            if (!_storage.DirectoryExists(saveDir)) return null;

            string pattern = $"slot{slotNumber}_backup_*.dat";
            var backupFiles = _storage.GetFiles(saveDir, pattern);
            Array.Sort(backupFiles);
            Array.Reverse(backupFiles);

            foreach (string backupFile in backupFiles)
            {
                string name = Path.GetFileName(backupFile);
                SaveLoadResult result;

                // ⚠️ 判定まで含めて try の中に入れること。将来 SaveMigrator に変換を足すと
                //    AcceptLoadedData も例外を出しうる。外に置くと、1世代の失敗で
                //    まだ試していない残りの世代まで巻き添えで捨てることになる。
                try
                {
                    byte[] secured = await _storage.ReadAsync(backupFile);
                    byte[] serialized = SaveEncryption.VerifyDecryptDecompress(secured);
                    SaveData data = MessagePackSerializer.Deserialize<SaveData>(serialized);

                    result = AcceptLoadedData(data, $"backup {name}");
                }
                catch (Exception ex)
                {
                    Log($"Backup corrupted: {name} ({ex.Message})", SaveSystemConfig.LogLevel.Warning);
                    sawUnreadable = true;
                    continue;
                }

                // 新しすぎるバックアップが1つでもあるなら、このスロットは新しいビルドのもの。
                // 古い世代を掘り返して本体を上書きさせないよう、ここで打ち切る
                if (result.Status == SaveLoadStatus.TooNew) return result;

                if (result.Status == SaveLoadStatus.Unreadable)
                {
                    sawUnreadable = true;
                    continue;
                }

                if (result.Status != SaveLoadStatus.Loaded) continue;

                Log($"Restored from backup: {name}", SaveSystemConfig.LogLevel.Warning);
                return result;
            }
        }
        catch (Exception ex)
        {
            Log($"Failed to restore: {ex.Message}", SaveSystemConfig.LogLevel.Error);
            sawUnreadable = true;
        }

        return sawUnreadable
            ? new SaveLoadResult { Data = null, Status = SaveLoadStatus.Unreadable }
            : null;
    }

    public static async Task SaveConfigAsync(GameConfig config)
    {
        try
        {
            string configPath = SaveSystemConfig.GetConfigFilePath();
            string configDir = Path.GetDirectoryName(configPath);
            if (!string.IsNullOrEmpty(configDir) && !_storage.DirectoryExists(configDir))
                _storage.CreateDirectory(configDir);

            byte[] serialized = MessagePackSerializer.Serialize(config);
            await _storage.WriteAsync(configPath, serialized);
            Log("Saved config successfully");
        }
        catch (Exception ex)
        {
            Log($"Failed to save config: {ex.Message}", SaveSystemConfig.LogLevel.Error);
            throw;
        }
    }

    public static async Task<GameConfig> LoadConfigAsync()
    {
        try
        {
            string configPath = SaveSystemConfig.GetConfigFilePath();

            if (!_storage.Exists(configPath))
            {
                Log("Config file does not exist", SaveSystemConfig.LogLevel.Warning);
                return new GameConfig();
            }

            byte[] data = await _storage.ReadAsync(configPath);
            GameConfig config = MessagePackSerializer.Deserialize<GameConfig>(data);
            Log("Loaded config successfully");
            return config;
        }
        catch (Exception ex)
        {
            Log($"Failed to load config: {ex.Message}", SaveSystemConfig.LogLevel.Error);
            return new GameConfig();
        }
    }

    public static bool SlotExists(int slotNumber)
    {
        string filePath = GetSlotFilePath(slotNumber);
        return _storage.Exists(filePath);
    }

    /// <summary>
    /// そのスロットのバックアップ世代が1つでも残っているか。
    ///
    /// ⚠️ 「本体が無い＝空きスロット」と即断しないために要る。書き込みは一時ファイル→置換で
    ///    行うので、置換の直前に落ちると本体だけ消えてバックアップ世代だけが残る。その状態を
    ///    空きスロットとして見せると、プレイヤーは復元できたはずのセーブの上に新規ゲームを始める。
    /// </summary>
    public static bool HasAnyBackup(int slotNumber)
    {
        try
        {
            string saveDir = SaveSystemConfig.GetSaveDirectoryPath();
            if (!_storage.DirectoryExists(saveDir)) return false;

            return _storage.GetFiles(saveDir, $"slot{slotNumber}_backup_*.dat").Length > 0;
        }
        catch (Exception ex)
        {
            // 走査に失敗したときは「ある」と答える。空きスロット扱いにして
            // 上書きさせるより、選択肢から外れるほうが害が小さい
            Log($"Failed to enumerate backups for slot {slotNumber}: {ex.Message}",
                SaveSystemConfig.LogLevel.Warning);
            return true;
        }
    }

    /// <summary>
    /// スロット選択画面用に、1スロットぶんの概要を読み出す。
    ///
    /// ⚠️ ディスクには一切書かない。<see cref="LoadAsync"/> と同じ経路で読むので、
    ///    「バックアップから復元される」「新しすぎて読めない」といった判定は実際にロードしたときと一致する。
    ///    ただし変換（<see cref="SaveMigrator"/>）はメモリ上でしか走らないため、ここで読めたからといって
    ///    ディスクの中身が新しくなるわけではない。
    /// </summary>
    public static async Task<SaveSlotInfo> LoadSlotInfoAsync(int slotNumber)
    {
        // 本体もバックアップも無いなら、読みに行かずに空きと確定させる。
        // LoadAsync を通すと「存在しない」警告が毎回スロット数ぶん出るのを避ける意味もある。
        if (!SlotExists(slotNumber) && !HasAnyBackup(slotNumber))
            return SaveSlotInfo.CreateEmpty(slotNumber);

        SaveLoadResult loaded;
        try
        {
            loaded = await LoadAsync(slotNumber);
        }
        catch (Exception ex)
        {
            // LoadAsync は内部で握るので普通は来ないが、来たら「読めない」として選択させない
            Log($"Failed to read slot info {slotNumber}: {ex.Message}", SaveSystemConfig.LogLevel.Error);
            return new SaveSlotInfo { SlotNumber = slotNumber, State = SaveSlotState.Unreadable };
        }

        if (loaded.Status == SaveLoadStatus.TooNew)
            return new SaveSlotInfo { SlotNumber = slotNumber, State = SaveSlotState.TooNew };

        if (loaded.Status == SaveLoadStatus.Unreadable)
            return new SaveSlotInfo { SlotNumber = slotNumber, State = SaveSlotState.Unreadable };

        // ⚠️ Discarded（古すぎて捨てた）を空きスロットとして見せてよい。この状態のスロットを
        //    選ぶと LoadCoreAsync が新規セーブとして始めるので、表示と実際の挙動が一致する。
        if (loaded.IsNewSave || loaded.Data == null)
            return SaveSlotInfo.CreateEmpty(slotNumber);

        SaveData data = loaded.Data;
        string thumbnailPath = SaveSystemConfig.GetSlotThumbnailPath(slotNumber);

        return new SaveSlotInfo
        {
            SlotNumber = slotNumber,
            State = SaveSlotState.Ready,
            SaveTimestamp = data.SaveTimestamp,
            CharacterName = data.CharacterName,
            StarChip = data.StarChip,
            MaxReachedGrowthStage = data.MaxReachedGrowthStage,
            // ⚠️ ここでもクランプする（範囲外の値をタイトルの最大値計算へ持ち込まない）。
            //    CreateEmpty / Unreadable / TooNew の経路は 0 のままにしてあり、
            //    そのスロットは「存在するスロットの最大値」の計算から外れる
            StoryStageIndex = UnityEngine.Mathf.Clamp(data.StoryStageIndex, 1, 4),
            PlayTimeSeconds = data.PlayTimeSeconds,
            PlanetSeed = data.PlanetSeed,
            ThumbnailPath = _storage.Exists(thumbnailPath) ? thumbnailPath : null,
        };
    }

    public static void DeleteSlot(int slotNumber)
    {
        try
        {
            string filePath = GetSlotFilePath(slotNumber);
            if (_storage.Exists(filePath))
            {
                _storage.Delete(filePath);
                Log($"Deleted slot {slotNumber}");
            }

            string saveDir = SaveSystemConfig.GetSaveDirectoryPath();
            if (!_storage.DirectoryExists(saveDir)) return;

            string pattern = $"slot{slotNumber}_backup_*.dat";
            var backupFiles = _storage.GetFiles(saveDir, pattern);
            foreach (string backup in backupFiles)
                _storage.Delete(backup);

            Log($"Deleted all backups for slot {slotNumber}");

            // ⚠️ サムネイルも必ず消すこと。残すと、そのスロットに新しくセーブを作ったとき
            //    次のサムネイル撮影までのあいだ「消したはずの前のセーブの絵」が一覧に出る。
            DeleteSlotThumbnail(slotNumber);
        }
        catch (Exception ex)
        {
            Log($"Failed to delete slot: {ex.Message}", SaveSystemConfig.LogLevel.Error);
        }
    }

    public static void DeleteAllSlots(int maxSlot = 10)
    {
        for (int i = 1; i <= maxSlot; i++)
            DeleteSlot(i);
        Log("Deleted all save slots");
    }

    // ---------------------------------------------------------------
    // スロットのサムネイル画像（PNG）
    // ---------------------------------------------------------------

    /// <summary>
    /// スロットのサムネイル画像を書き出す。失敗しても例外は投げない（表示用の飾りであり、
    /// ここで落として本体のセーブや終了処理を止める理由が無いため）。
    /// </summary>
    /// <returns>書けたら true</returns>
    public static bool WriteSlotThumbnail(int slotNumber, byte[] pngBytes)
    {
        if (pngBytes == null || pngBytes.Length == 0) return false;

        try
        {
            string dir = SaveSystemConfig.GetThumbnailDirectoryPath();
            if (!_storage.DirectoryExists(dir))
                _storage.CreateDirectory(dir);

            _storage.Write(SaveSystemConfig.GetSlotThumbnailPath(slotNumber), pngBytes);
            Log($"Saved thumbnail for slot {slotNumber} ({pngBytes.Length} bytes)");
            return true;
        }
        catch (Exception ex)
        {
            Log($"Failed to save thumbnail for slot {slotNumber}: {ex.Message}",
                SaveSystemConfig.LogLevel.Warning);
            return false;
        }
    }

    /// <summary>サムネイル画像を読み出す。無い・読めないときは null。</summary>
    public static byte[] ReadSlotThumbnail(int slotNumber)
    {
        try
        {
            string path = SaveSystemConfig.GetSlotThumbnailPath(slotNumber);
            if (!_storage.Exists(path)) return null;
            return _storage.Read(path);
        }
        catch (Exception ex)
        {
            Log($"Failed to read thumbnail for slot {slotNumber}: {ex.Message}",
                SaveSystemConfig.LogLevel.Warning);
            return null;
        }
    }

    /// <summary>サムネイル画像を消す。<see cref="DeleteSlot"/> から必ず呼ばれる。</summary>
    public static void DeleteSlotThumbnail(int slotNumber)
    {
        try
        {
            string path = SaveSystemConfig.GetSlotThumbnailPath(slotNumber);
            if (_storage.Exists(path))
            {
                _storage.Delete(path);
                Log($"Deleted thumbnail for slot {slotNumber}");
            }
        }
        catch (Exception ex)
        {
            Log($"Failed to delete thumbnail for slot {slotNumber}: {ex.Message}",
                SaveSystemConfig.LogLevel.Warning);
        }
    }
}
