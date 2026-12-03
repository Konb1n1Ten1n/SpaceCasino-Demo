using UnityEngine;
using UnityEngine.EventSystems;

public class ModelButtonEventRegister : MonoBehaviour
{
    public ModelUICameraCtrl ModelUICameraCtrl;
    public EventTrigger[] ButtonEvents;

    public Transform TargetButtonEventsParent;

    public LayerMask TargetUILayer;
}
