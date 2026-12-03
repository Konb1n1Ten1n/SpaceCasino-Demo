using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SpaceCasino.Capture
{
    /// <summary>
    /// 「いま画面に出ている絵」をそのまま高解像度で撮る手動撮影。
    ///
    /// プリセット撮影（<see cref="StoreCaptureRunner"/>）がホーム惑星専用なのに対し、
    /// こちらはシーンにもコンポーネントにも依存しない。カジノ惑星・各卓・メニュー画面など、
    /// 「その場面を作るのが人間の操作でしかできない」カットのために用意している。
    ///
    /// HUD あり／なしの2枚を出す。**経路が違うので差は HUD だけではない**:
    ///   - HUD あり … <see cref="ScreenCapture.CaptureScreenshot(string,int)"/>。
    ///                 Screen Space - Overlay の UI も VFX Graph も写る唯一の経路。
    ///                 オーバーレイカメラ（3D UI リグ等）の描画も乗る。
    ///                 解像度は「ゲームビューの実サイズ × superSize」で決まり、指定できない。
    ///   - HUD なし … 撮影用カメラを立てて RenderTexture へ描く。UI レイヤーを外して撮る。
    ///                ⚠️ この経路では VFX Graph が1ピクセルも写らず、カメラスタックの
    ///                   オーバーレイ分も落ちる（<see cref="StoreCaptureCamera"/> 参照）。
    ///                   VFX が要る絵は HUD あり側を使うこと。
    ///
    /// 2枚の構図を揃えるため、プレイヤーループ上の同じタイミングで HUD なしを描いてから
    /// ScreenCapture を要求している。順序を入れ替えないこと。
    ///
    /// ⚠️ 解像度の決定と描画は必ず <c>await</c> のあと（＝プレイヤーループ上）で行うこと。
    ///    EditorWindow の OnGUI から同期で走る区間で <see cref="Screen"/> を読むと、
    ///    ゲームビューではなく「その EditorWindow の寸法」が返る。
    /// </summary>
    public static class StoreManualCapture
    {
        /// <summary>ScreenCapture の書き出し完了を待つ上限フレーム数。</summary>
        private const int WriteWaitFrames = 600;

        /// <summary>撮影中か。Editor ウィンドウが二重起動を防ぐために読む。</summary>
        public static bool IsRunning { get; private set; }

        /// <summary>直近の結果メッセージ。Editor ウィンドウが表示する。</summary>
        public static string LastMessage { get; private set; } = "未撮影";

        /// <summary>
        /// Play 開始のたびに static を初期化する。
        ///
        /// ⚠️ このプロジェクトは Enter Play Mode Options で**ドメインリロードを無効**にしているため、
        ///    static は Play を跨いで残る。撮影の待機中に Play を止めると finally に到達せず
        ///    <see cref="IsRunning"/> が true のまま焼き付き、撮影ボタンが二度と押せなくなる。
        ///    SubsystemRegistration はリロード無効でも毎回走るので、ここで必ず戻す。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            IsRunning = false;
            LastMessage = "未撮影";
        }

        /// <summary>
        /// 現在の画面を撮る。Play Mode 中に呼ぶこと。
        /// </summary>
        /// <param name="label">ファイル名に使う見出し。空なら "shot"。</param>
        /// <param name="superSize">ゲームビューの何倍で撮るか（1〜4）。</param>
        /// <param name="captureCleanVariant">HUD なしの1枚も出すか。</param>
        /// <param name="outputFolder">書き出し先の絶対パス。</param>
        /// <param name="token">中断用。</param>
        /// <returns>書き出したファイルのパス一覧。失敗したときは空。</returns>
        public static async UniTask<string[]> CaptureAsync(
            string label,
            int superSize,
            bool captureCleanVariant,
            string outputFolder,
            CancellationToken token)
        {
            if (IsRunning)
            {
                LastMessage = "すでに撮影中です。";
                Debug.LogWarning("[StoreManualCapture] すでに撮影中です。");
                return System.Array.Empty<string>();
            }

            if (!Application.isPlaying)
            {
                LastMessage = "Play Mode でのみ撮影できます。";
                Debug.LogError("[StoreManualCapture] Play Mode でのみ撮影できます。");
                return System.Array.Empty<string>();
            }

            IsRunning = true;

            try
            {
                // ⚠️ ここから先はプレイヤーループ上で走らせる。呼び出し元は EditorWindow の OnGUI なので、
                //    最初の await より前で Screen を読むと EditorWindow の寸法が返り、
                //    HUD なし側だけウィンドウサイズの小さな画像になる。
                await UniTask.Yield(PlayerLoopTiming.Update, token);

                Directory.CreateDirectory(outputFolder);

                string safeLabel = Sanitize(label);
                int index = ResolveNextIndex(outputFolder, safeLabel);
                string hudPath = Path.Combine(outputFolder, $"{safeLabel}_{index:D2}_hud.png");
                string cleanPath = Path.Combine(outputFolder, $"{safeLabel}_{index:D2}_clean.png");

                int clampedSuper = Mathf.Clamp(superSize, 1, 4);
                int width = Screen.width * clampedSuper;
                int height = Screen.height * clampedSuper;

                var written = new System.Collections.Generic.List<string>(2);

                // HUD なしを先に描く。ScreenCapture の書き出しはフレーム末なので、
                // 先に要求してしまうと本番フレームの直前に撮影カメラの Render が1回挟まり、
                // BRG のカリングや TAA の履歴といった「最後に描いたカメラ」依存の状態を動かしうる。
                if (captureCleanVariant)
                {
                    Camera source = StoreCaptureCamera.ResolveSourceCamera();
                    bool ok = StoreCaptureCamera.RenderToPng(
                        source, configure: null, width, height, cleanPath, out string error);

                    if (ok)
                    {
                        written.Add(cleanPath);
                    }
                    else
                    {
                        Debug.LogWarning($"[StoreManualCapture] HUDなしの撮影に失敗しました: {error}");
                    }
                }

                // HUD あり。Overlay の UI と VFX を写せるのはこの経路だけ。
                ScreenCapture.CaptureScreenshot(hudPath, clampedSuper);

                // 書き出しは非同期なので、ファイルが出て「サイズが2回連続で同じ」になるまで待つ。
                bool appeared = await WaitForFileAsync(hudPath, token);
                if (appeared)
                {
                    written.Add(hudPath);
                }
                else
                {
                    Debug.LogWarning(
                        $"[StoreManualCapture] HUDありの書き出しを確認できませんでした（{WriteWaitFrames}フレーム待機）: {hudPath}");
                }

                LastMessage = BuildResultMessage(written, hudPath, cleanPath, width, height);
                Debug.Log($"[StoreManualCapture] {LastMessage} → {outputFolder}");

                return written.ToArray();
            }
            catch (System.OperationCanceledException)
            {
                LastMessage = "中断しました。";
                throw;
            }
            finally
            {
                IsRunning = false;
            }
        }

        /// <summary>
        /// 書き出しが終わるまで待つ。
        ///
        /// ⚠️ 存在チェックだけでは足りない。ScreenCapture の書き込みは非同期で、
        ///    4K の PNG では数フレームかかる。存在した瞬間に読むと壊れた画像を掴む。
        ///    同リポジトリの BaselineCapture が採っている「サイズが2回連続で同じ」を使う。
        /// </summary>
        private static async UniTask<bool> WaitForFileAsync(string path, CancellationToken token)
        {
            long lastSize = -1L;
            bool hasLastSize = false;

            for (int i = 0; i < WriteWaitFrames; i++)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, token);

                long size = -1L;
                try
                {
                    if (File.Exists(path)) size = new FileInfo(path).Length;
                }
                catch (System.IO.IOException)
                {
                    // 書き込み中はサイズを取れないことがある。次のフレームで取り直す。
                    hasLastSize = false;
                    continue;
                }

                if (size <= 0L)
                {
                    hasLastSize = false;
                    continue;
                }

                if (hasLastSize && size == lastSize) return true;

                lastSize = size;
                hasLastSize = true;
            }

            return false;
        }

        /// <summary>
        /// 実際に書けたファイルだけを名乗る結果メッセージを組む。
        /// 書けなかったファイル名を「出力した」と表示しないためのもの。
        /// </summary>
        private static string BuildResultMessage(
            System.Collections.Generic.List<string> written,
            string hudPath, string cleanPath, int cleanWidth, int cleanHeight)
        {
            if (written.Count == 0) return "撮影に失敗しました。Console を確認してください。";

            var parts = new System.Collections.Generic.List<string>(2);
            if (written.Contains(hudPath))
            {
                // HUD あり側の実寸はゲームビュー依存で、ここからは確定できない。
                parts.Add($"{Path.GetFileName(hudPath)}（HUDあり）");
            }
            if (written.Contains(cleanPath))
            {
                parts.Add($"{Path.GetFileName(cleanPath)}（HUDなし {cleanWidth}x{cleanHeight}）");
            }

            return $"{written.Count}枚を出力: {string.Join(" / ", parts)}";
        }

        /// <summary>同じ見出しで撮り足せるように、既存ファイルの次の番号を返す。</summary>
        private static int ResolveNextIndex(string folder, string label)
        {
            int max = 0;
            foreach (string path in Directory.GetFiles(folder, $"{label}_*.png"))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                string[] parts = name.Split('_');

                // "<label>_<index>_hud" / "<label>_<index>_clean" の <index> を読む。
                // ラベル自体に '_' が含まれていても、番号は末尾から2つ目に来る。
                if (parts.Length < 3) continue;
                if (int.TryParse(parts[parts.Length - 2], out int value) && value > max) max = value;
            }

            return max + 1;
        }

        /// <summary>ファイル名に使えない文字を落とす。</summary>
        private static string Sanitize(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return "shot";

            var builder = new System.Text.StringBuilder(label.Length);
            foreach (char c in label.Trim())
            {
                builder.Append(System.Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            }

            string sanitized = builder.ToString();
            return string.IsNullOrWhiteSpace(sanitized) ? "shot" : sanitized;
        }
    }
}
