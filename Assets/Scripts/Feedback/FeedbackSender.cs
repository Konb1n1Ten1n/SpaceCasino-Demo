using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace SpaceCasino.Feedback
{
    /// <summary>送信結果。ErrorCode は Worker が返す error 文字列、または通信失敗を表す独自コード。</summary>
    public readonly struct FeedbackSendResult
    {
        public readonly bool Success;
        public readonly string ErrorCode;
        public readonly long HttpStatus;

        public FeedbackSendResult(bool success, string errorCode, long httpStatus)
        {
            Success = success;
            ErrorCode = errorCode ?? string.Empty;
            HttpStatus = httpStatus;
        }

        public static FeedbackSendResult Ok() => new FeedbackSendResult(true, string.Empty, 200);
        public static FeedbackSendResult Fail(string code, long status = 0) => new FeedbackSendResult(false, code, status);
    }

    /// <summary>Cloudflare Worker のフィードバックエンドポイントへ送信する。</summary>
    public static class FeedbackSender
    {
        /// <summary>
        /// フィードバックを送信する。screenshotJpeg が null または空なら添付なしで送る。
        /// 例外は投げず、必ず FeedbackSendResult を返す。
        /// </summary>
        public static async UniTask<FeedbackSendResult> SendAsync(
            FeedbackConfigSO config,
            FeedbackReport report,
            byte[] screenshotJpeg,
            CancellationToken cancellationToken = default)
        {
            if (config == null || !config.IsConfigured)
                return FeedbackSendResult.Fail("not_configured");
            if (report == null)
                return FeedbackSendResult.Fail("bad_payload");

            var sections = new List<IMultipartFormSection>
            {
                new MultipartFormDataSection("payload", report.ToJson(), Encoding.UTF8, "application/json"),
            };

            if (screenshotJpeg != null && screenshotJpeg.Length > 0)
                sections.Add(new MultipartFormFileSection("screenshot", screenshotJpeg, "screenshot.jpg", "image/jpeg"));

            using (UnityWebRequest request = UnityWebRequest.Post(config.EndpointUrl, sections))
            {
                request.SetRequestHeader("X-SC-Client", config.ClientToken);
                request.timeout = Mathf.Max(1, Mathf.CeilToInt(config.TimeoutSeconds));

                try
                {
                    await request.SendWebRequest().ToUniTask(cancellationToken: cancellationToken);
                    return FeedbackSendResult.Ok();
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (UnityWebRequestException e)
                {
                    // Worker は失敗時も JSON で error コードを返すため、可能なら拾って原因を出し分ける
                    string code = ExtractErrorCode(e.Text);
                    if (string.IsNullOrEmpty(code))
                        code = e.ResponseCode > 0 ? $"http_{e.ResponseCode}" : "network_error";

                    Debug.LogWarning($"[Feedback] 送信に失敗しました: status={e.ResponseCode} code={code}");
                    return FeedbackSendResult.Fail(code, e.ResponseCode);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Feedback] 送信中に予期しない例外が発生しました: {e.Message}");
                    return FeedbackSendResult.Fail("unexpected");
                }
            }
        }

        /// <summary>レスポンス JSON から error フィールドの値を取り出す。取り出せなければ空文字列。</summary>
        static string ExtractErrorCode(string responseBody)
        {
            if (string.IsNullOrEmpty(responseBody)) return string.Empty;

            const string marker = "\"error\"";
            int keyIndex = responseBody.IndexOf(marker, StringComparison.Ordinal);
            if (keyIndex < 0) return string.Empty;

            int valueStart = responseBody.IndexOf('"', keyIndex + marker.Length);
            if (valueStart < 0) return string.Empty;
            valueStart++;

            int valueEnd = responseBody.IndexOf('"', valueStart);
            if (valueEnd <= valueStart) return string.Empty;

            return responseBody.Substring(valueStart, valueEnd - valueStart);
        }
    }
}
