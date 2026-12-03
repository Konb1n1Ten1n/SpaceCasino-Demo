using DG.Tweening;
using UnityEngine;

/// <summary>
/// 監視塔のサーチライトを塔の軸まわりに連続回転させる。
/// Update は使わず、親座標系の Y 軸を DOTween で回転する。
/// </summary>
public sealed class RegimeSearchlight : MonoBehaviour
{
    [SerializeField, Min(0.01f)]
    private float _rotateDuration = 12f;

    [SerializeField, Range(0f, 1f)]
    private float _phaseOffset;

    [SerializeField, Range(0f, 90f)]
    private float _pitchAngle = 25f;

    [SerializeField]
    private bool _reverseRotation;

    private Tween _rotationTween;

    private void OnEnable()
    {
        if (!Application.isPlaying)
        {
            return;
        }

        if (!TryGetComponent<Light>(out var spotLight))
        {
            Debug.LogWarning(
                $"サーチライトに Light が設定されていません: {name}");
            return;
        }

        StartRotation();
    }

    private void OnDisable()
    {
        KillRotation();
    }

    private void OnDestroy()
    {
        KillRotation();
    }

    private void StartRotation()
    {
        KillRotation();

        float phaseAngle = _phaseOffset * 360f;
        float direction = _reverseRotation ? -1f : 1f;
        transform.localRotation =
            Quaternion.Euler(_pitchAngle, phaseAngle, 0f);

        Vector3 targetRotation = new Vector3(
            _pitchAngle,
            phaseAngle + 360f * direction,
            0f);
        _rotationTween = transform
            .DOLocalRotate(
                targetRotation,
                Mathf.Max(0.01f, _rotateDuration),
                RotateMode.FastBeyond360)
            .SetLoops(-1, LoopType.Restart)
            .SetEase(Ease.Linear)
            .SetLink(gameObject);
    }

    private void KillRotation()
    {
        _rotationTween?.Kill();
        _rotationTween = null;
    }
}
