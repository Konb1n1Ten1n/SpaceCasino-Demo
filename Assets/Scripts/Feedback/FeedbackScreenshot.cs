using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SpaceCasino.Feedback
{
    /// <summary>フィードバック添付用のスクリーンショット取得。</summary>
    public static class FeedbackScreenshot
    {
        /// <summary>
        /// 現在のフレーム末に画面をキャプチャし、maxWidth に収まるよう縮小した Texture2D を返す。
        /// UI を写したくない場合は呼び出し側で事前に該当 Canvas を無効化しておくこと。
        /// 失敗した場合は null を返す（送信フロー自体は止めない）。
        /// </summary>
        public static async UniTask<Texture2D> CaptureAsync(int maxWidth)
        {
            Texture2D captured = null;
            try
            {
                // CaptureScreenshotAsTexture はフレーム末（描画完了後）に呼ぶ必要がある
                await UniTask.WaitForEndOfFrame();
                captured = ScreenCapture.CaptureScreenshotAsTexture();
                if (captured == null) return null;

                if (captured.width <= maxWidth)
                    return captured;

                Texture2D resized = Resize(captured, maxWidth);
                UnityEngine.Object.Destroy(captured);
                return resized;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Feedback] スクリーンショットの取得に失敗しました: {e.Message}");
                if (captured != null)
                    UnityEngine.Object.Destroy(captured);
                return null;
            }
        }

        /// <summary>Texture2D を JPEG バイト列へ変換する。失敗時は null。</summary>
        public static byte[] EncodeJpeg(Texture2D texture, int quality)
        {
            if (texture == null) return null;

            try
            {
                return texture.EncodeToJPG(Mathf.Clamp(quality, 1, 100));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Feedback] スクリーンショットのエンコードに失敗しました: {e.Message}");
                return null;
            }
        }

        static Texture2D Resize(Texture2D source, int maxWidth)
        {
            int width = maxWidth;
            int height = Mathf.Max(1, Mathf.RoundToInt(source.height * (maxWidth / (float)source.width)));

            // RenderTextureReadWrite.Linear を指定すること。
            // CaptureScreenshotAsTexture が返すのは sRGB エンコード済みのバイト列であり、
            // sRGB 指定の RenderTexture を経由すると二重変換で色が破綻する。
            RenderTexture rt = RenderTexture.GetTemporary(
                width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            rt.filterMode = FilterMode.Bilinear;

            RenderTexture previous = RenderTexture.active;
            try
            {
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;

                var resized = new Texture2D(width, height, TextureFormat.RGB24, false);
                resized.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                resized.Apply(false);
                return resized;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}
