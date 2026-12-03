using System.IO;
using UnityEditor;
using UnityEngine;

namespace SpaceCasino.EditorTools
{
    /// <summary>
    /// ホーム惑星の砂嵐 VFX が使う砂テクスチャ2枚を C# で焼き、PNG アセットとして出力する Editor ツール。
    ///
    /// - <c>tex_SandStreak.png</c>（32×128）… 近景の「風向きに伸びた筋」。速度整列ビルボードに貼る。
    /// - <c>tex_SandSheet.png</c>（256×256）… 中景シートの fBm ノイズ。放射状フェードで四角い縁を消す。
    ///
    /// どちらも RGB は白固定でアルファだけに形を焼く。色は VFX 側の color 属性で付けるため、
    /// テクスチャに色を焼き込むと後から砂の色を変えられなくなる。
    ///
    /// ⚠️ 焼いた直後の <see cref="Texture2D"/>（＝まだメモリ上にある状態）でアルファの統計を取る。
    ///    PNG 化した後のアセットは TextureImporter の isReadable が false なので読めない。
    /// </summary>
    public static class SandstormTextureBaker
    {
        private const string OutputFolderParent = "Assets/VFX";
        private const string OutputFolderName = "Textures";
        private const string OutputFolder = OutputFolderParent + "/" + OutputFolderName;

        private const string StreakAssetPath = OutputFolder + "/tex_SandStreak.png";
        private const string SheetAssetPath = OutputFolder + "/tex_SandSheet.png";

        private const int StreakWidth = 32;
        private const int StreakHeight = 128;
        private const int SheetSize = 256;

        /// <summary>砂テクスチャ2枚を焼き直す。既存の PNG は上書きされる。</summary>
        [MenuItem("Tools/Sandstorm/Bake Textures")]
        public static void BakeTextures()
        {
            EnsureOutputFolder();

            BakeStreakTexture();
            BakeSheetTexture();

            AssetDatabase.Refresh();
        }

        /// <summary>出力先フォルダが無ければ作る。</summary>
        private static void EnsureOutputFolder()
        {
            if (AssetDatabase.IsValidFolder(OutputFolder)) return;

            AssetDatabase.CreateFolder(OutputFolderParent, OutputFolderName);
        }

        // ------------------------------------------------------------------
        // 1-A. 近景の筋（32 × 128・縦長）
        // ------------------------------------------------------------------

        /// <summary>
        /// 進行方向（V 軸）に伸びた1本の筋を焼く。
        ///
        /// ⚠️ 長辺は V（縦）であって U ではない。
        ///    `Orient Along Velocity` は `axisY = normalize(velocity)` を設定する
        ///    （VFX Graph の Orient.cs で確認済み）ため、速度に揃うのはクアッドの Y 軸＝V 方向。
        ///    横長に焼くと筋が流れと直交して見える。
        /// </summary>
        private static void BakeStreakTexture()
        {
            var tex = new Texture2D(StreakWidth, StreakHeight, TextureFormat.RGBA32, false);
            var pixels = new Color32[StreakWidth * StreakHeight];

            for (int y = 0; y < StreakHeight; y++)
            {
                float v = (y + 0.5f) / StreakHeight;

                // 長辺方向（V）: 両端を尖らせる（唐突に切れないように）
                float along = Mathf.Pow(Mathf.Sin(Mathf.PI * v), 1.5f);

                for (int x = 0; x < StreakWidth; x++)
                {
                    float u = (x + 0.5f) / StreakWidth;

                    // 短辺方向（U）: 中心が濃く、左右へ二次で減衰する
                    float across = 1f - Mathf.Abs(2f * u - 1f);
                    across = across * across;

                    float a = across * along;
                    pixels[y * StreakWidth + x] = ToWhiteWithAlpha(a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);

            WritePng(tex, StreakAssetPath, pixels);

            UnityEngine.Object.DestroyImmediate(tex);
        }

        // ------------------------------------------------------------------
        // 1-B. 中景シートのノイズ（256 × 256）
        // ------------------------------------------------------------------

        /// <summary>
        /// 4 オクターブの fBm ノイズに放射状のフェードを掛けて焼く。
        /// シートは1枚のクアッドとして使うので、放射状フェードが無いと四角い縁が見えてしまう。
        /// </summary>
        private static void BakeSheetTexture()
        {
            var tex = new Texture2D(SheetSize, SheetSize, TextureFormat.RGBA32, false);
            var pixels = new Color32[SheetSize * SheetSize];

            for (int y = 0; y < SheetSize; y++)
            {
                float v = (y + 0.5f) / SheetSize;

                for (int x = 0; x < SheetSize; x++)
                {
                    float u = (x + 0.5f) / SheetSize;

                    // fBm（Mathf.PerlinNoise を 4 オクターブ重ねる）
                    float n = 0f, amp = 0.5f, freq = 3f;
                    for (int o = 0; o < 4; o++)
                    {
                        n += Mathf.PerlinNoise(u * freq + o * 17.3f, v * freq + o * 41.7f) * amp;
                        amp *= 0.5f;
                        freq *= 2f;
                    }
                    n = Mathf.Clamp01(n);

                    // コントラストを付けて「もこもこ」を出す
                    n = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 0.85f, n));

                    // 放射状フェード（四角い縁を消す）
                    float dx = 2f * u - 1f, dy = 2f * v - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float falloff = 1f - Mathf.SmoothStep(0.15f, 1.0f, d);

                    float a = n * falloff;
                    pixels[y * SheetSize + x] = ToWhiteWithAlpha(a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);

            WritePng(tex, SheetAssetPath, pixels);

            UnityEngine.Object.DestroyImmediate(tex);
        }

        // ------------------------------------------------------------------
        // 出力
        // ------------------------------------------------------------------

        /// <summary>RGB を白に固定し、渡した値だけをアルファへ入れる。</summary>
        private static Color32 ToWhiteWithAlpha(float alpha)
        {
            byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f);
            return new Color32(255, 255, 255, a);
        }

        /// <summary>
        /// PNG として書き出し、砂テクスチャ向けのインポート設定を掛け直す。
        /// アルファの統計もここでログに出す（全面 alpha 0 でも例外は出ないので、数値で確かめる）。
        /// </summary>
        private static void WritePng(Texture2D tex, string assetPath, Color32[] pixels)
        {
            byte[] png = tex.EncodeToPNG();
            string absolutePath = Path.Combine(
                Path.GetDirectoryName(Application.dataPath) ?? string.Empty, assetPath);

            File.WriteAllBytes(absolutePath, png);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

            ConfigureImporter(assetPath);

            LogAlphaStatistics(assetPath, tex.width, tex.height, pixels);
        }

        /// <summary>砂テクスチャ向けの TextureImporter 設定を掛けて再インポートする。</summary>
        private static void ConfigureImporter(string assetPath)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning($"[SandstormTextureBaker] TextureImporter を取得できなかった: {assetPath}");
                return;
            }

            importer.textureType = TextureImporterType.Default;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.sRGBTexture = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
        }

        /// <summary>
        /// 出力先・実サイズ・アルファの最小／最大／平均をログに出す。
        /// 平均が極端に低いときは焼き方が間違っているので警告する。
        /// </summary>
        private static void LogAlphaStatistics(string assetPath, int width, int height, Color32[] pixels)
        {
            int min = 255;
            int max = 0;
            double sum = 0.0;

            for (int i = 0; i < pixels.Length; i++)
            {
                int a = pixels[i].a;
                if (a < min) min = a;
                if (a > max) max = a;
                sum += a;
            }

            double mean = pixels.Length > 0 ? sum / pixels.Length : 0.0;

            Debug.Log($"[SandstormTextureBaker] 出力: {assetPath} ({width}x{height}) " +
                      $"alpha min={min / 255f:F4} max={max / 255f:F4} mean={mean / 255.0:F4}");

            if (mean / 255.0 < 0.02)
            {
                Debug.LogWarning($"[SandstormTextureBaker] {assetPath} のアルファ平均が 0.02 未満。焼き方を見直すこと。");
            }
        }
    }
}
