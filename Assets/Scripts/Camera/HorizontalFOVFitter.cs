using Cysharp.Threading.Tasks;
using UnityEngine;

public class HorizontalFOVFitter : MonoBehaviour
{
    [SerializeField] Camera m_Cam;
    public float fieldOfViewDegree;

    private enum FOVMode
    {
        Vertical,
        Horizontal
    };

    [SerializeField] private FOVMode fovMode;

    private void OnEnable()
    {
        RegisterToCameraManager();
    }

    private void Start()
    {
        RegisterToCameraManager();
    }

    /// <summary>
    /// カメラ切替（ホーム⇔カジノゲームリグ）に追従できるよう、有効化のたびに自身を登録する。
    /// 切替時は直前の Fitter から FOV 値を引き継ぎ、画角が飛ばないようにする。
    /// </summary>
    private void RegisterToCameraManager()
    {
        CameraManager mgr = CameraManager.Instance;
        if (mgr == null) return;

        if (mgr.FOVFitter != null && mgr.FOVFitter != this)
            fieldOfViewDegree = mgr.FOVFitter.fieldOfViewDegree;
        mgr.FOVFitter = this;
    }

    private void FixedUpdate()
    {
        ApplyFieldOfView();
    }

    /// <summary>
    /// fieldOfViewDegree を同一フレームで Camera へ反映する。
    /// 通常は FixedUpdate に任せてよいが、暗転を挟まないカット切り替え
    /// （<see cref="UIcanvasCtrl.PlayGameTransitionAsync"/>）では次の FixedUpdate まで
    /// 古い画角のまま描画されてしまうため、画角を切り替えた直後にこれを呼ぶ。
    /// </summary>
    public void ApplyImmediately()
    {
        ApplyFieldOfView();
    }

    private void ApplyFieldOfView()
    {
        if (m_Cam == null) return;

        float currentAspectRatio = m_Cam.aspect;
        float verticalFov = 0;
        switch (fovMode)
        {
            case FOVMode.Vertical: // this.fieldOfViewDegreeが垂直画角
                verticalFov = fieldOfViewDegree;
                break;
            case FOVMode.Horizontal: // this.fieldOfViewDegreeが水平画角
                verticalFov = HorizontalToVerticalFov(fieldOfViewDegree, currentAspectRatio);
                break;
        }

        m_Cam.fieldOfView = verticalFov;
    }

    private float HorizontalToVerticalFov(float horizontalFov, float aspectRatio)
    {
        return 2f * Mathf.Rad2Deg * Mathf.Atan(Mathf.Tan(horizontalFov * 0.5f * Mathf.Deg2Rad) / aspectRatio);
    }

    private float VerticalToHorizontalFov(float verticalFov, float aspectRatio)
    {
        return 2f * Mathf.Rad2Deg * Mathf.Atan(Mathf.Tan(verticalFov * 0.5f * Mathf.Deg2Rad) * aspectRatio);
    }
}
