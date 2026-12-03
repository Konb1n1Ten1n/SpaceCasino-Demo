using UnityEngine;
using UnityEngine.UI;

[ExecuteAlways]
[RequireComponent(typeof(Image))]
public class SciFiDialogSync : MonoBehaviour
{
    private static readonly int SizeID = Shader.PropertyToID("_Size");
    private RectTransform _rectTransform;
    private Image _image;

    void OnEnable()
    {
        _rectTransform = GetComponent<RectTransform>();
        _image = GetComponent<Image>();
        UpdateSize();
    }

    void OnRectTransformDimensionsChange()
    {
        UpdateSize();
    }

    void Update()
    {
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            UpdateSize(); // エディタ作業中（シーンビュー）のズームや変更にリアルタイム追従
        }
#endif
    }

    private void UpdateSize()
    {
        if (_rectTransform != null && _image != null && _image.materialForRendering != null)
        {
            Vector2 size = _rectTransform.rect.size;
            _image.materialForRendering.SetVector(SizeID, new Vector4(size.x, size.y, 0, 0));
        }
    }
}