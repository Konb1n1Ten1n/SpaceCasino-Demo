using Cysharp.Threading.Tasks;
using System;
using UnityEngine;

public partial class UIcanvasCtrl : MonoBehaviour
{
    /// <summary>
    /// ゲーム開始/終了時の瞬間処理（カメラのスナップ移動など）を実行する。
    /// 以前は全画面を黒く暗転させて瞬間移動を隠していたが、
    /// 「カジノで各ゲームを開始すると画面が暗くなる」という指摘を受けて暗転を廃止し、
    /// 暗転なしのカット切り替えにした。
    /// 呼び出し側が await / UniTask.WhenAll で扱えるよう、戻り値は UniTask のままにしている。
    /// </summary>
    public UniTask PlayGameTransitionAsync(Action midTransitionAction)
    {
        // 例外でカメラ位置が中途半端なまま止まらないよう握りつぶす（暗転していた頃と同じ方針）
        try
        {
            midTransitionAction?.Invoke();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[UIcanvasCtrl.ScreenFade] ゲーム切り替え処理で例外: {e.Message}");
        }

        return UniTask.CompletedTask;
    }
}
