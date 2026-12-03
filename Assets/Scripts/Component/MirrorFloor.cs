using UnityEngine;

public class MirrorFloor : MonoBehaviour
{
    [SerializeField] ReflectionProbe rp;

    void Update()
    {
        rp.transform.position = new Vector3(
        CameraManager.Instance.Casino_MainCameraCtrl.transform.position.x,
        CameraManager.Instance.Casino_MainCameraCtrl.transform.position.y * -1,
        CameraManager.Instance.Casino_MainCameraCtrl.transform.position.z
    );

        rp.RenderProbe();
    }
}
