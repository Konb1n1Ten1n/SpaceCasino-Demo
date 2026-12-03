#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;

[CustomEditor(typeof(ModelButtonEventRegister))]
public class InteractModelButtonEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        ModelButtonEventRegister ctrl = (ModelButtonEventRegister)target;
        GUILayout.Space(10);
        if (GUILayout.Button("Select Simple EventTrigger"))
        {
            SimpleSelectChildEventTriggers(ctrl);
        }
        GUILayout.Space(10);
        if (GUILayout.Button("Select EventTrigger"))
        {
            SelectChildEventTriggers(ctrl);
        }
        GUILayout.Space(10);
        if (GUILayout.Button("Get EventTrigger"))
        {
            List<GameObject> objectsToSelect = new List<GameObject>();
            List<EventTrigger> events = new List<EventTrigger>();

            foreach(EventTrigger trigger in ctrl.ButtonEvents)
            {
                // スクリプトがアタッチされている親オブジェクト自身は選択から除外する
                if (trigger.gameObject == ctrl.gameObject)
                    continue;

                if (!trigger.gameObject.TryGetComponent<AttachButtonEnter_ExitAnimObj>(out var component))
                    continue;

                // リストに追加
                objectsToSelect.Add(trigger.gameObject);
                events.Add(trigger);
            }
            ctrl.ButtonEvents = events.ToArray();
            Selection.objects = objectsToSelect.ToArray();
            Debug.Log($"配下の {objectsToSelect.Count} 個の EventTrigger オブジェクトを選択しました。");
        }
        GUILayout.Space(10);
        if (GUILayout.Button("Set EventTrigger"))
        {
            foreach (EventTrigger trigger in ctrl.ButtonEvents)
            {
                EventTrigger.Entry enterEntry = trigger.triggers.Find(e => e.eventID == EventTriggerType.PointerEnter);
                EventTrigger.Entry exitEntry = trigger.triggers.Find(e => e.eventID == EventTriggerType.PointerExit);
                if (enterEntry == null || exitEntry == null)
                {
                    Debug.LogWarning(trigger.gameObject.name + "：enter または exit が使用されていません");
                    continue;
                }

                AddEventTriggerListener(
                    trigger,
                    enterEntry,
                    exitEntry,
                    ctrl.ModelUICameraCtrl.ButtonEnterAnimation,
                    ctrl.ModelUICameraCtrl.ButtonOutAnimation
                    );
            }
        }
        GUILayout.Space(10);
        if (GUILayout.Button("Remove EventTrigger"))
        {
            foreach (EventTrigger trigger in ctrl.ButtonEvents)
            {
                EventTrigger.Entry enterEntry = trigger.triggers.Find(e => e.eventID == EventTriggerType.PointerEnter);
                EventTrigger.Entry exitEntry = trigger.triggers.Find(e => e.eventID == EventTriggerType.PointerExit);
                if (enterEntry == null || exitEntry == null)
                {
                    Debug.LogWarning(trigger.gameObject.name + "：enter または exit が使用されていません");
                    continue;
                }

                RemoveEventTriggerListener(
                    enterEntry,
                    exitEntry,
                    ctrl.ModelUICameraCtrl.ButtonEnterAnimation,
                    ctrl.ModelUICameraCtrl.ButtonOutAnimation
                    );
            }
        }
        GUILayout.Space(20);
        if (GUILayout.Button("Target Button Add EventTriggerType"))
        {
            foreach (Transform child in ctrl.TargetButtonEventsParent)
            {
                if (child.TryGetComponent<EventTrigger>(out var trigger))
                {
                    EventTrigger.Entry downEntry = trigger.triggers.Find(e => e.eventID == EventTriggerType.PointerDown);
                    EventTrigger.Entry upEntry = trigger.triggers.Find(e => e.eventID == EventTriggerType.PointerUp);
                    if (downEntry == null)
                    {
                        EventTrigger.Entry newDownEntry = new EventTrigger.Entry();
                        newDownEntry.eventID = EventTriggerType.PointerDown;
                        trigger.triggers.Add(newDownEntry);
                    }
                    if (upEntry == null)
                    {
                        EventTrigger.Entry newUpEntry = new EventTrigger.Entry();
                        newUpEntry.eventID = EventTriggerType.PointerUp;
                        trigger.triggers.Add(newUpEntry);
                    }
                }
            }
        }
        GUILayout.Space(10);
        if (GUILayout.Button("Target Button Register Event"))
        {
            foreach(Transform child in ctrl.TargetButtonEventsParent)
            {
                if (child.TryGetComponent<EventTrigger>(out var trigger))
                {
                    EventTrigger.Entry downEntry = trigger.triggers.Find(e => e.eventID == EventTriggerType.PointerDown);
                    EventTrigger.Entry upEntry = trigger.triggers.Find(e => e.eventID == EventTriggerType.PointerUp);
                    if (downEntry == null || upEntry == null)
                    {
                        Debug.LogWarning(trigger.gameObject.name + "：down または up が使用されていません");
                        continue;
                    }
                    AddEventTriggerListener(
                        trigger, 
                        downEntry, 
                        upEntry, 
                        ctrl.ModelUICameraCtrl.ButtonClickDownAnimation, 
                        ctrl.ModelUICameraCtrl.ButtonClickUpAnimation
                        );
                }
            }
        }
        GUILayout.Space(20);
        if (GUILayout.Button("Select 3D_UI Layer Object"))
        {
            List<GameObject> targets = new List<GameObject>();
            foreach (var evt in ctrl.ButtonEvents)
            {
                if ((ctrl.TargetUILayer.value & (1 << evt.gameObject.layer)) != 0)
                {
                    targets.Add(evt.gameObject);
                }
            }

            Selection.objects = targets.ToArray();
        }
        GUILayout.Space(10);
        if (GUILayout.Button("Select None 3D_UI Layer Object"))
        {
            List<GameObject> targets = new List<GameObject>();
            foreach (var evt in ctrl.ButtonEvents)
            {
                if ((ctrl.TargetUILayer.value & (1 << evt.gameObject.layer)) == 0)
                {
                    targets.Add(evt.gameObject);
                }
            }

            Selection.objects = targets.ToArray();
        }
    }

    void SimpleSelectChildEventTriggers(ModelButtonEventRegister targetScript)
    {
        // 自身と配下のすべての子・孫オブジェクトからEventTriggerを取得
        EventTrigger[] triggers = targetScript.GetComponentsInChildren<EventTrigger>(true);

        // 選択状態にするGameObjectを格納するリスト
        List<GameObject> objectsToSelect = new List<GameObject>();

        foreach (EventTrigger trigger in triggers)
        {
            // スクリプトがアタッチされている親オブジェクト自身は選択から除外する
            if (trigger.gameObject == targetScript.gameObject)
            {
                continue;
            }

            // リストに追加
            objectsToSelect.Add(trigger.gameObject);
        }

        // 見つかった場合、エディター上でそれらを選択状態にする
        if (objectsToSelect.Count > 0)
        {
            // Selection.objects に配列を渡すことで、ヒエラルキー上で複数選択されます
            Selection.objects = objectsToSelect.ToArray();
            Debug.Log($"配下の {objectsToSelect.Count} 個の EventTrigger オブジェクトを選択しました。");
        }
        else
        {
            Debug.Log("配下に EventTrigger を持つオブジェクトは見つかりませんでした。");
        }
    }

    void SelectChildEventTriggers(ModelButtonEventRegister targetScript)
    {
        // 自身と配下のすべての子・孫オブジェクトからEventTriggerを取得
        EventTrigger[] triggers = targetScript.GetComponentsInChildren<EventTrigger>(true);

        // 選択状態にするGameObjectを格納するリスト
        List<GameObject> objectsToSelect = new List<GameObject>();

        foreach (EventTrigger trigger in triggers)
        {
            // スクリプトがアタッチされている親オブジェクト自身は選択から除外する
            if (trigger.gameObject == targetScript.gameObject)
                continue;

            if (!trigger.gameObject.TryGetComponent<AttachButtonEnter_ExitAnimObj>(out var component))
                continue;

            // リストに追加
            objectsToSelect.Add(trigger.gameObject);
        }

        // 見つかった場合、エディター上でそれらを選択状態にする
        if (objectsToSelect.Count > 0)
        {
            // Selection.objects に配列を渡すことで、ヒエラルキー上で複数選択されます
            Selection.objects = objectsToSelect.ToArray();
            Debug.Log($"配下の {objectsToSelect.Count} 個の EventTrigger オブジェクトを選択しました。");
        }
        else
        {
            Debug.Log("配下に EventTrigger を持つオブジェクトは見つかりませんでした。");
        }
    }

    void AddEventTriggerListener(
        EventTrigger trigger,
        EventTrigger.Entry enterEntry,
        EventTrigger.Entry exitEntry,
        UnityAction<BaseEventData> enterAction,
        UnityAction<BaseEventData> exitAction)
    {
        // 1. 変更をUnityのUndoシステム（Ctrl+Z）に記録する
        Undo.RecordObject(trigger, "Add EventTrigger Persistent Listener");

        // 2. それぞれのイベントに安全に永続リスナーを追加する
        AddPersistentListenerSafely(enterEntry.callback, enterAction);
        AddPersistentListenerSafely(exitEntry.callback, exitAction);

        // 3. 変更をシーンに通知して保存されるようにする
        EditorUtility.SetDirty(trigger);
    }

    private void AddPersistentListenerSafely(EventTrigger.TriggerEvent triggerEvent, UnityAction<BaseEventData> action)
    {
        bool alreadyExists = false;
        int count = triggerEvent.GetPersistentEventCount();

        // 既にインスペクターに同じターゲット＆同じメソッドが登録されているかチェック
        for (int i = 0; i < count; i++)
        {
            // action.Target で対象オブジェクト、action.Method.Name で関数名が取得できます
            if (triggerEvent.GetPersistentTarget(i) == (Object)action.Target &&
                triggerEvent.GetPersistentMethodName(i) == action.Method.Name)
            {
                alreadyExists = true;
                break; // 既にある場合はループを抜ける
            }
        }

        // 未登録の場合のみ、インスペクターに見える形で追加
        if (!alreadyExists)
        {
            UnityEventTools.AddPersistentListener(triggerEvent, action);
        }
    }

    void RemoveEventTriggerListener(
        EventTrigger.Entry enterEntry,
        EventTrigger.Entry exitEntry,
        UnityAction<BaseEventData> enterAction,
        UnityAction<BaseEventData> exitAction)
    {
        enterEntry.callback.RemoveListener(enterAction);
        exitEntry.callback.RemoveListener(exitAction);
    }
}
#endif