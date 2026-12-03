using System.IO;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace SpaceCasino.Capture
{
    /// <summary>
    /// 撮影用カメラの複製と PNG 書き出し。プリセット撮影と手動撮影の両方から使う。
    ///
    /// ゲームのカメラは動かさず、設定だけ複製した専用カメラを立てて RenderTexture へ描く。
    /// こうすると画面解像度に依らず任意の解像度で出力でき、ゲーム側のカメラ制御とも喧嘩しない。
    ///
    /// ⚠️ この経路で写らないものが3つある。ストア用の絵として使う前に必ず把握すること。
    ///    1. HUD … ホーム／カジノとも Canvas は Screen Space - Overlay で、
    ///              Overlay はカメラのレンダリングに乗らず画面へ直接合成される。
    ///    2. VFX Graph … 手動 cam.Render() + RenderTexture + ReadPixels では1ピクセルも写らない。
    ///              実測済みの既知事項で、Assets/Scripts/Editor/BaselineCapture.cs にも同じ記録がある。
    ///              砂嵐・流れ星・成長パルス・リザルト演出はすべて欠ける。
    ///    3. カメラスタックのオーバーレイ … cameraStack は複製していないので、
    ///              3D UI リグ等のオーバーレイカメラが描くものは乗らない。
    ///    いずれも要る絵は <see cref="StoreManualCapture"/> の ScreenCapture 経路で撮ること。
    /// </summary>
    public static class StoreCaptureCamera
    {
        /// <summary>
        /// 撮影に使う元カメラを決める。Camera.main が無いシーンでも撮れるようにする。
        /// </summary>
        public static Camera ResolveSourceCamera()
        {
            Camera main = Camera.main;
            if (main != null && main.isActiveAndEnabled) return main;

            // タグが付いていない／メインカメラが無効なシーン向けの保険。
            // 実際に画面へ出ているのは深度が最大の Base カメラなので、それを選ぶ。
            Camera[] cameras = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None);
            Camera best = null;
            foreach (Camera cam in cameras)
            {
                if (cam == null || !cam.isActiveAndEnabled) continue;

                // ⚠️ GetUniversalAdditionalCameraData() は無ければ AddComponent する副作用がある。
                //    ここは全カメラを舐めるので、それをやるとシーン中のカメラにコンポーネントが生える。
                if (cam.TryGetComponent(out UniversalAdditionalCameraData data)
                    && data.renderType != CameraRenderType.Base)
                {
                    continue;
                }

                if (best == null || cam.depth > best.depth) best = cam;
            }

            return best;
        }

        /// <summary>
        /// 元カメラの設定を複製した専用カメラで1枚描き、PNG として書き出す。
        /// </summary>
        /// <param name="source">設定の複製元。null なら失敗する。</param>
        /// <param name="configure">複製後のカメラに追加設定を入れるコールバック。null なら元カメラと同じ位置・向きで撮る。</param>
        /// <param name="width">出力の横幅(px)。</param>
        /// <param name="height">出力の縦幅(px)。</param>
        /// <param name="outputPath">書き出す PNG の絶対パス。</param>
        /// <param name="error">失敗した理由。成功時は null。</param>
        public static bool RenderToPng(
            Camera source,
            System.Action<Camera> configure,
            int width,
            int height,
            string outputPath,
            out string error)
        {
            error = null;

            if (source == null)
            {
                error = "複製元のカメラが見つかりません。";
                return false;
            }

            if (width < 16 || height < 16)
            {
                error = $"出力解像度が小さすぎます（{width}x{height}）。";
                return false;
            }

            var holder = new GameObject("StoreCaptureCamera");
            var cam = holder.AddComponent<Camera>();

            RenderTexture rt = null;
            Texture2D readback = null;
            RenderTexture previousActive = RenderTexture.active;

            try
            {
                // スカイボックス・背景色・クリップ面などの設定を引き継ぐ。
                cam.CopyFrom(source);

                // URP 固有の設定（ポストプロセス・アンチエイリアス等）は CopyFrom では移らない。
                UniversalAdditionalCameraData srcData = source.GetUniversalAdditionalCameraData();
                UniversalAdditionalCameraData dstData = cam.GetUniversalAdditionalCameraData();
                if (srcData != null && dstData != null)
                {
                    // CameraStackPostProcessRouter が付いている Base カメラでは、
                    // renderPostProcessing が「今フレームどのカメラで走らせるか」の途中結果になっていて
                    // 引き受け先がオーバーレイのときは false になっている。
                    // そのまま複製するとポストプロセス無しの眠い絵が出力されるので、本来の設定を読む。
                    bool sourcePostProcessing = srcData.renderPostProcessing;
                    if (source.TryGetComponent(out CameraStackPostProcessRouter router) && router.IsRouting)
                        sourcePostProcessing = router.BasePostProcessingEnabled;

                    dstData.renderPostProcessing = sourcePostProcessing;
                    dstData.antialiasing = srcData.antialiasing;
                    dstData.antialiasingQuality = srcData.antialiasingQuality;
                    dstData.renderShadows = srcData.renderShadows;
                    dstData.volumeLayerMask = srcData.volumeLayerMask;
                    // Overlay のままだと単独で描画できないので必ず Base にする。
                    dstData.renderType = CameraRenderType.Base;
                }

                // HUD を写さない。UI の表示状態そのものは触らないので、
                // 撮影が中断しても HUD が消えたままになる事故が起きない。
                int uiLayer = LayerMask.NameToLayer("UI");
                if (uiLayer >= 0) cam.cullingMask &= ~(1 << uiLayer);

                configure?.Invoke(cam);

                rt = new RenderTexture(width, height, 24,
                    RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                {
                    antiAliasing = 1
                };
                rt.Create();

                cam.targetTexture = rt;

                // ⚠️ アスペクトは明示代入する。CopyFrom は元カメラの aspect を
                //    「明示設定済み」フラグごと複製するため、元カメラが一度でも
                //    aspect を代入していると targetTexture の縦横比が効かず、
                //    16:9 の絵を潰した歪んだ画像になる（実測: 明示済みなら 2.5 のまま残る）。
                cam.aspect = width / (float)height;

                cam.enabled = false;
                cam.Render();

                RenderTexture.active = rt;
                readback = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                readback.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                readback.Apply(false);

                string directory = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllBytes(outputPath, readback.EncodeToPNG());
                return true;
            }
            catch (System.Exception e)
            {
                error = e.Message;
                return false;
            }
            finally
            {
                RenderTexture.active = previousActive;
                if (rt != null)
                {
                    rt.Release();
                    Object.Destroy(rt);
                }
                if (readback != null) Object.Destroy(readback);
                Object.Destroy(holder);
            }
        }
    }
}
