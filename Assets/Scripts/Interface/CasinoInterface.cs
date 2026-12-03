using UnityEngine;
using UnityEngine.Events;

public interface ICasinoInteractable
{
    public GameObject Owner { get; }
    public string InteractionPrompt { get; set; }
    public UnityEvent InteractEvent { get; set; }
    public UnityEvent ReleaseEvent { get; set; }
}
