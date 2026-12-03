using System;
using DG.Tweening;
using UnityEngine;

/// <summary>
/// モニュメントの発光サブメッシュだけを DOTween で脈動させる。
/// 共有マテリアルを変更せず、Renderer ごとのプロパティとして強度を上書きする。
/// </summary>
public sealed class RegimeEmissivePulse : MonoBehaviour
{
    private static readonly int EmissionIntensityId =
        Shader.PropertyToID("_EmissionIntensity");

    [SerializeField]
    private int _materialIndex = 2;

    [SerializeField]
    private float _minIntensity = 2f;

    [SerializeField]
    private float _maxIntensity = 4f;

    [SerializeField, Min(0.01f)]
    private float _duration = 1.6f;

    [SerializeField]
    private bool _enabled = true;

    private Renderer _targetRenderer;
    private MaterialPropertyBlock _propertyBlock;
    private int _resolvedMaterialIndex = -1;
    private Tween _pulseTween;

    private void OnEnable()
    {
        if (!Application.isPlaying || !_enabled)
        {
            return;
        }

        if (!TryGetComponent<Renderer>(out _targetRenderer))
        {
            Debug.LogWarning(
                $"発光脈動の対象 Renderer が見つかりません: {name}");
            return;
        }

        _resolvedMaterialIndex = ResolveMaterialIndex(
            _targetRenderer.sharedMaterials);
        if (_resolvedMaterialIndex < 0)
        {
            Debug.LogWarning(
                $"発光脈動の対象マテリアルが見つかりません: {name}");
            return;
        }

        _propertyBlock = new MaterialPropertyBlock();
        StartPulse();
    }

    private void OnDisable()
    {
        KillPulse();
    }

    private void OnDestroy()
    {
        KillPulse();
    }

    private int ResolveMaterialIndex(Material[] sharedMaterials)
    {
        for (int i = 0; i < sharedMaterials.Length; i++)
        {
            Material material = sharedMaterials[i];
            if (material != null
                && material.name.IndexOf(
                    "BloodGlow",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return i;
            }
        }

        if (_materialIndex >= 0 && _materialIndex < sharedMaterials.Length)
        {
            return _materialIndex;
        }

        return -1;
    }

    private void StartPulse()
    {
        KillPulse();

        _pulseTween = DOVirtual
            .Float(
                _minIntensity,
                _maxIntensity,
                Mathf.Max(0.01f, _duration),
                ApplyEmissionIntensity)
            .SetLoops(-1, LoopType.Yoyo)
            .SetEase(Ease.InOutSine)
            .SetLink(gameObject);
    }

    private void ApplyEmissionIntensity(float intensity)
    {
        if (_targetRenderer == null || _propertyBlock == null)
        {
            return;
        }

        _targetRenderer.GetPropertyBlock(
            _propertyBlock,
            _resolvedMaterialIndex);
        _propertyBlock.SetFloat(EmissionIntensityId, intensity);

        // MaterialPropertyBlock によりこの Renderer は SRP Batcher 対象外になるが、
        // 対象がモニュメント2体だけのため演出の独立性を優先する
        _targetRenderer.SetPropertyBlock(
            _propertyBlock,
            _resolvedMaterialIndex);
    }

    private void KillPulse()
    {
        _pulseTween?.Kill();
        _pulseTween = null;
    }
}
