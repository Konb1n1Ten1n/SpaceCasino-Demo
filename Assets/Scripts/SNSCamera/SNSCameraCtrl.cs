using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using UnityEngine;

public class SNSCameraCtrl : MonoBehaviour
{
    [SerializeField] Camera m_TargetCamera;
    [SerializeField] Vector3 m_StartPoint;
    [SerializeField] Vector3 m_EndPoint;
    [SerializeField] float m_Delay = 1;
    [SerializeField] Ease m_Ease;
    [SerializeField] bool m_PlayMove;

    void Update()
    {
        if (m_PlayMove)
        {
            m_PlayMove = false;
            m_TargetCamera.transform.localPosition = m_StartPoint;
            m_TargetCamera.transform.DOLocalMove(m_EndPoint, m_Delay).SetEase(m_Ease);
        }
    }
}
