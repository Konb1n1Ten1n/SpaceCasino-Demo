using UnityEngine;

[CreateAssetMenu(fileName = "CameraSetting", menuName = "Setting/Camera")]
public class CameraSetting : ScriptableObject
{
    [Header("移動設定")]
    public float MoveSpeed = 50f;
    public float Acceleration = 5f;
    public float Deceleration = 3f;

    [Header("距離設定")]
    public float Distance = 35f;
    public float MinDistance = 33f;
    public float MaxDistance = 45;
    public float ZoomSpeed = 2f;

    [Header("浮遊アニメーション設定")]
    public float FloatAmplitude = 0.35f;
    public float FloatSpeed = 1f;

    [Header("LOD設定")]
    // MinDistanceでbias=1、MaxDistanceでこの値になるよう線形補間する
    public float MaxLodBias = 4f;
}
