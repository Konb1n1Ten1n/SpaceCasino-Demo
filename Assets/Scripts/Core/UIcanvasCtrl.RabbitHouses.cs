using Cysharp.Threading.Tasks;
using SpaceCasino.RabbitHomeworld;
using UnityEngine;

public partial class UIcanvasCtrl
{
    bool TryDetectRabbitHouseInteraction(RaycastHit hit)
    {
        var target = hit.collider.GetComponentInParent<RabbitHouseInteractable>();
        if (target == null) return false;
        var house = target.House;
        var world = CurrentNativeWorld;
        if (house == null || house.WorldId != m_CurrentPlanetId ||
            (IsInsideVisitHouse ? ActiveVisitHouse.Exploration != house :
                world == null || world.Planet == null || !house.transform.IsChildOf(world.Planet.transform)) || hit.distance > 4f)
        { HideInteractionPrompt(); return true; }
        string prompt = house.Prompt(target, m_CurrentLanguage);
        DisplayInteractionPrompt(prompt, InteractPromptKind.Collect, target.gameObject);
        if (HasSavedInteractionPromptGuide) SetInteractionPromptGuideContext(prompt, target.gameObject, null);
        else InteractionPrompt.text = prompt;
        if (WasInteractPressedThisFrame() && !IsPointerOverNativeUi())
        {
            if (target.Kind == RabbitHouseInteractionKind.Diary)
            {
                OpenRabbitHouseDiary(house, 0);
                SaveManager.Instance?.CommitRabbitHouseProgressAsync(house.HouseId, RabbitHouseProgressAction.ReadDiary).Forget();
            }
            else UseRabbitHouseAsync(target).Forget();
        }
        return true;
    }

    void OpenRabbitHouseDiary(RabbitHouseInterior house, int page)
    {
        CloseRabbitModal();
        var definition = house.Definition;
        OpenRabbitModal(definition.Title.GetText(m_CurrentLanguage),
            definition.DiaryPages[page].GetText(m_CurrentLanguage), false,
            (house.Text("previous", m_CurrentLanguage), () => OpenRabbitHouseDiary(house, page - 1), page > 0),
            (house.Text("next", m_CurrentLanguage), () => OpenRabbitHouseDiary(house, page + 1), page < 2));
        if (m_RabbitModal != null) m_RabbitModal.Footer.text = (page + 1) + " / 3";
    }

    async UniTaskVoid UseRabbitHouseAsync(RabbitHouseInteractable target)
    {
        if (m_RabbitActionPending || target == null) return;
        m_RabbitActionPending = true;
        int visitGeneration = m_VisitHouseGeneration;
        try
        {
            var house = target.House;
            bool result = await house.InteractAsync(target);
            if (this == null) return;
            if (result) ApplyChipsHeldUI();
            if (!result && house != null && visitGeneration == m_VisitHouseGeneration &&
                m_CurrentPlanetId == house.WorldId && !m_IsMovingToPlanet)
                OpenRabbitModal(house.Text("notice", m_CurrentLanguage), house.Text("unavailable", m_CurrentLanguage), false);
        }
        finally { m_RabbitActionPending = false; }
    }
}
