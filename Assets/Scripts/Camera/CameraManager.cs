using System;
using UnityEngine;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
public class CameraManager : GameManager<CameraManager>
{
    [Header("メインカメラ制御")]
    [ReadOnly] public Casino_CameraMoveCtrl Casino_MainCameraCtrl;
    [ReadOnly] public HorizontalFOVFitter FOVFitter;
    [ReadOnly] public ModelUICameraCtrl ModelUICameraCtrl;

    [Header("UICanvas制御")]
    [ReadOnly] public UIcanvasCtrl UICanvasCtrl;

    [Header("カメラ設定")]
    public CameraSetting HomeCameraSettings;
    public CameraSetting CasinoCameraSettings;

    [Header("一人称視点設定")]
    public bool FirstPersonMode = false;
    public float MouseSensitivity = 2f;
    public float GamepadLookSensitivity = 1f;
    public float FirstPersonMoveSpeed = 5f;
    public float MinPitch = -80f;
    public float MaxPitch = 80f;

    [Header("\u8a2a\u554f\u5148\u306e\u4f4f\u5b85")]
    public float VisitHouseMoveSpeed = 2.2f;
    public float VisitHouseEyeHeight = 1.8f;

    [Header("LOD設定")]
    // 概観モード中はLODを実質無効化するため、しきい値を必ず上回る大きな値にする
    public float OverviewLodBias = 1000f;

    public event Action OnSettingsChanged;
    public void NotifyChanged() => OnSettingsChanged?.Invoke();

    // ズーム距離に応じてLODGroupの切り替え距離を動的に伸縮させる（HomeCameraSettingsのMinDistance/MaxDistanceを基準に線形補間）
    public void UpdateDynamicLodBias(float distance)
    {
        if (HomeCameraSettings == null) return;

        float t = Mathf.InverseLerp(HomeCameraSettings.MinDistance, HomeCameraSettings.MaxDistance, distance);
        QualitySettings.lodBias = Mathf.Lerp(1f, HomeCameraSettings.MaxLodBias, t);
    }

    // 概観モード用にLODを実質無効化する（SwitchToCamera_Eventでの遠距離表示対策）
    public void ApplyOverviewLodBiasOverride() => QualitySettings.lodBias = OverviewLodBias;

    // シーン遷移時など、ズーム距離と無関係にLODを標準状態へ戻す
    public void ResetLodBias() => QualitySettings.lodBias = 1f;
}
