using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using TMPro;
using UnityEngine;

public class SpeechBubble : MonoBehaviour
{
    [SerializeField] RendererGroupAlpha m_Group;
    [SerializeField] MeshRenderer m_BordMR;
    [SerializeField] TextMeshPro m_Contents;
    [SerializeField] float m_UpwardOffset = 0.2f;
    [SerializeField] float m_UpwardTime = 0.1f;

    public async UniTask Show(Vector3 direction, float? displayTime = 0.5f)
    {
        /*
        m_BordMR.material.color = new Color(m_BordMR.material.color.r, m_BordMR.material.color.g, m_BordMR.material.color.b, 0);
        // m_BordMR.materials[0].color = new Color(m_BordMR.materials[0].color.r, m_BordMR.materials[0].color.g, m_BordMR.materials[0].color.b, 0);
        // m_BordMR.materials[1].color = new Color(m_BordMR.materials[1].color.r, m_BordMR.materials[1].color.g, m_BordMR.materials[1].color.b, 0);
        m_Contents.color = new Color(m_Contents.color.r, m_Contents.color.g, m_Contents.color.b, 0);

        Tween bordFadeTw_0 = m_BordMR.material.DOFade(1, m_UpwardTime);
        //Tween bordFadeTw_1 = m_BordMR.material.DOFade(1, m_UpwardTime);
        Tween contentsFadeTw = m_Contents.DOFade(1, m_UpwardTime);
        */
        Tween bordUpTw = this.transform.DOMove(this.transform.position + (direction * m_UpwardOffset), m_UpwardTime);

        /*
        Sequence upSeq = DOTween.Sequence();
        upSeq.Join(bordFadeTw_0)
            //.Join(bordFadeTw_1)
            .Join(contentsFadeTw)
            .Join(bordUpTw);
        */

        await UniTask.WhenAll(
            bordUpTw.AsyncWaitForCompletion().AsUniTask(),
            CameraManager.Instance.ModelUICameraCtrl.ShowGroup(m_Group)
            );
        //await upSeq.AsyncWaitForCompletion().AsUniTask();

        await UniTask.Delay(TimeSpan.FromSeconds(displayTime.Value));

        //Sequence seq = DOTween.Sequence();
        //bordFadeTw_0 = m_BordMR.material.DOFade(0, m_UpwardTime);
        //bordFadeTw_1 = m_BordMR.material.DOFade(0, m_UpwardTime);
        //contentsFadeTw = m_Contents.DOFade(0, m_UpwardTime);
        bordUpTw = this.transform.DOMove(this.transform.position - (direction * m_UpwardOffset), m_UpwardTime);
        /*
        seq.Join(bordFadeTw_0)
            .Join(contentsFadeTw)
            .Join(bordUpTw);

        await seq.AsyncWaitForCompletion().AsUniTask();
        */

        await UniTask.WhenAll(
            bordUpTw.AsyncWaitForCompletion().AsUniTask(),
            CameraManager.Instance.ModelUICameraCtrl.HideGroup(m_Group)
            );
    }

    public void SetMessage(string t)
    {
        m_Contents.text = t;
    }

    public void ActiveSpeechBubble()
    {
        this.gameObject.SetActive(true);
    }

    public void InactiveSpeechBubble()
    {
        this.gameObject.SetActive(false);
    }
}
