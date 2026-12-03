using System.Collections.Generic;
using SpaceCasino.UI.OasEditable;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SpaceCasino.Editor.OasEditable
{
    /// <summary>OASレスポンシブレイアウトの取り込み操作を共通化する。</summary>
    public static class OasResponsiveLayoutEditorOperations
    {
        public static void CaptureCurrentProfile(OasResponsiveLayoutManager manager)
        {
            if (manager == null) return;
            Object[] targets = manager.EditorGetCaptureTargets();
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("現在のOAS HUDレイアウトをプロファイルへ取り込む");
            Undo.RegisterFullObjectHierarchyUndo(
                manager.gameObject, "現在のOAS HUDレイアウトをプロファイルへ取り込む");
            Undo.RecordObjects(targets, "現在のOAS HUDレイアウトをプロファイルへ取り込む");

            OasResponsiveLayoutManager.EditorDensityProfile profile = manager.EditorActiveProfile;
            manager.EditorCaptureCurrentLayout(profile);

            for (int i = 0; i < targets.Length; i++)
            {
                Object target = targets[i];
                if (target == null) continue;
                EditorUtility.SetDirty(target);
                if (PrefabUtility.IsPartOfPrefabInstance(target))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(target);
            }
            if (manager.gameObject.scene.IsValid())
                EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
            Undo.CollapseUndoOperations(undoGroup);
            SceneView.RepaintAll();
        }

        public static void DiscardCurrentChanges(OasResponsiveLayoutManager manager)
        {
            if (manager == null) return;
            Object[] targets = manager.EditorGetCaptureTargets();
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("OAS HUDレイアウトの未反映変更を破棄");
            Undo.RegisterFullObjectHierarchyUndo(
                manager.gameObject, "OAS HUDレイアウトの未反映変更を破棄");
            Undo.RecordObjects(targets, "OAS HUDレイアウトの未反映変更を破棄");
            manager.EditorDiscardCurrentLayoutChanges();
            for (int i = 0; i < targets.Length; i++)
            {
                Object target = targets[i];
                if (target == null) continue;
                EditorUtility.SetDirty(target);
                if (PrefabUtility.IsPartOfPrefabInstance(target))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(target);
            }
            if (manager.gameObject.scene.IsValid())
                EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
            Undo.CollapseUndoOperations(undoGroup);
            SceneView.RepaintAll();
        }
    }

    /// <summary>複数Inspectorから同じprofile状態と取り込み操作を表示する。</summary>
    public static class OasResponsiveLayoutEditorUi
    {
        public static void DrawCaptureControls(OasResponsiveLayoutManager manager)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("レスポンシブレイアウト", EditorStyles.boldLabel);
            if (manager == null)
            {
                EditorGUILayout.HelpBox("親階層にOasResponsiveLayoutManagerがありません。", MessageType.Warning);
                return;
            }

            EditorGUILayout.LabelField("現在のプロファイル", manager.EditorActiveProfileName);
            if (manager.EditorTryGetUnappliedChanges(out string summary))
                EditorGUILayout.HelpBox(summary, MessageType.Warning);
            else
                EditorGUILayout.HelpBox("現在のRect/Layout値はプロファイルへ反映済みです。", MessageType.Info);

            EditorGUILayout.HelpBox(
                "CommonScaleRootは解像度から算出する派生値のため取り込みません。" +
                "ServiceCards/Minimapは下部の利用可能幅を求める読み取り対象で、" +
                "取り込みによって位置・寸法を上書きしません。",
                MessageType.Info);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("現在のRectTransformを現在プロファイルへ反映"))
                    OasResponsiveLayoutEditorOperations.CaptureCurrentProfile(manager);
            }
        }

        public static OasResponsiveLayoutManager FindManager(Transform start)
        {
            Transform current = start;
            while (current != null)
            {
                if (current.TryGetComponent(out OasResponsiveLayoutManager manager)) return manager;
                current = current.parent;
            }
            return null;
        }
    }

    [CustomEditor(typeof(OasResponsiveLayoutManager))]
    public sealed class OasResponsiveLayoutManagerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            OasResponsiveLayoutEditorUi.DrawCaptureControls((OasResponsiveLayoutManager)target);
        }
    }

    [CustomEditor(typeof(ItemSliderCtrl))]
    public sealed class OasItemSliderLayoutEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var slider = (ItemSliderCtrl)target;
            OasResponsiveLayoutManager manager = slider != null
                ? OasResponsiveLayoutEditorUi.FindManager(slider.transform)
                : null;
            OasResponsiveLayoutEditorUi.DrawCaptureControls(manager);
        }
    }

    /// <summary>未取り込みのHUD編集をPlay開始前に確認する。</summary>
    [InitializeOnLoad]
    public static class OasResponsiveLayoutPlayGuard
    {
        static readonly List<OasResponsiveLayoutManager> s_PendingManagers = new List<OasResponsiveLayoutManager>();
        static bool s_RestartQueued;

        public static bool HasPendingConfirmation => s_PendingManagers.Count > 0;
        public static string PendingSummary { get; private set; } = string.Empty;

        static OasResponsiveLayoutPlayGuard()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            AssemblyReloadEvents.beforeAssemblyReload += CancelPendingConfirmation;
            EditorApplication.quitting += CancelPendingConfirmation;
        }

        static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                CancelPendingConfirmation();
                return;
            }
            if (state != PlayModeStateChange.ExitingEditMode) return;

            OasResponsiveLayoutManager[] managers = Object.FindObjectsByType<OasResponsiveLayoutManager>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            var changedManagers = new List<OasResponsiveLayoutManager>();
            var summaries = new List<string>();
            for (int i = 0; i < managers.Length; i++)
            {
                OasResponsiveLayoutManager manager = managers[i];
                if (manager == null || !manager.EditorTryGetUnappliedChanges(out string summary)) continue;
                changedManagers.Add(manager);
                summaries.Add($"[{manager.gameObject.name} / {manager.EditorActiveProfileName}]\n{summary}");
            }
            if (changedManagers.Count == 0)
            {
                CancelPendingConfirmation();
                return;
            }

            // 同期ダイアログでEditorの主スレッドを止めず、判断が済むまでPlayだけを中止する。
            EditorApplication.isPlaying = false;
            ReplacePendingManagers(changedManagers);
            PendingSummary = string.Join("\n\n", summaries);
            EditorApplication.update -= ShowPendingConfirmation;
            EditorApplication.update += ShowPendingConfirmation;
        }

        static void ShowPendingConfirmation()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                EditorApplication.isUpdating) return;
            EditorApplication.update -= ShowPendingConfirmation;
            if (!HasPendingConfirmation) return;
            if (Application.isBatchMode)
            {
                Debug.LogWarning("OAS HUDに未反映のレイアウト編集があるため、バッチ実行のPlayを中止しました。編集値は保持しています。");
                CancelPendingConfirmation();
                return;
            }
            OasResponsiveLayoutPendingWindow.ShowConfirmation();
        }

        static void ReplacePendingManagers(List<OasResponsiveLayoutManager> managers)
        {
            for (int i = 0; i < s_PendingManagers.Count; i++)
            {
                OasResponsiveLayoutManager previous = s_PendingManagers[i];
                if (previous != null && !managers.Contains(previous)) previous.EditorResumeAutomaticLayout(true);
            }
            s_PendingManagers.Clear();
            s_PendingManagers.AddRange(managers);
            for (int i = 0; i < managers.Count; i++) managers[i].EditorPauseAutomaticLayout();
        }

        /// <summary>確認待ちの選択をEditor確認窓とMCPで共用する。確認なしの自動取り込みは行わない。</summary>
        public static bool TryResolvePendingConfirmation(OasPlayGuardChoice choice)
        {
            if (!HasPendingConfirmation) return false;
            if (choice == OasPlayGuardChoice.Cancel)
            {
                CancelPendingConfirmation();
                return true;
            }
            if (choice != OasPlayGuardChoice.Capture && choice != OasPlayGuardChoice.DiscardAndContinue)
                return false;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                EditorApplication.isUpdating) return false;

            // 非モーダルの待機中に解像度・profile・編集値が変わったら、古い確認へ操作を適用しない。
            var currentManagers = new List<OasResponsiveLayoutManager>();
            var currentSummaries = new List<string>();
            for (int i = 0; i < s_PendingManagers.Count; i++)
            {
                OasResponsiveLayoutManager manager = s_PendingManagers[i];
                if (manager == null || !manager.EditorTryGetUnappliedChanges(out string summary)) continue;
                currentManagers.Add(manager);
                currentSummaries.Add($"[{manager.gameObject.name} / {manager.EditorActiveProfileName}]\n{summary}");
            }
            string currentSummary = string.Join("\n\n", currentSummaries);
            if (currentSummary != PendingSummary)
            {
                ReplacePendingManagers(currentManagers);
                PendingSummary = currentSummary;
                if (!HasPendingConfirmation) CancelPendingConfirmation();
                else ShowPendingConfirmation();
                return false;
            }

            OasResponsiveLayoutManager[] managers = s_PendingManagers.ToArray();
            int remaining = 0;
            for (int i = 0; i < managers.Length; i++)
            {
                OasResponsiveLayoutManager manager = managers[i];
                if (manager == null) continue;
                remaining++;
                if (choice == OasPlayGuardChoice.Capture)
                    OasResponsiveLayoutEditorOperations.CaptureCurrentProfile(manager);
                else
                    OasResponsiveLayoutEditorOperations.DiscardCurrentChanges(manager);
            }

            for (int i = 0; i < managers.Length; i++)
                if (managers[i] != null) managers[i].EditorResumeAutomaticLayout(false);
            CancelPendingConfirmation();
            if (remaining == 0) return false;
            if (choice == OasPlayGuardChoice.Capture) return true;

            s_RestartQueued = true;
            EditorApplication.update += RestartPlayAfterDiscard;
            return true;
        }

        public static void CancelPendingConfirmation()
        {
            for (int i = 0; i < s_PendingManagers.Count; i++)
                if (s_PendingManagers[i] != null) s_PendingManagers[i].EditorResumeAutomaticLayout(true);
            s_PendingManagers.Clear();
            PendingSummary = string.Empty;
            s_RestartQueued = false;
            EditorApplication.update -= ShowPendingConfirmation;
            EditorApplication.update -= RestartPlayAfterDiscard;
            OasResponsiveLayoutPendingWindow.CloseConfirmation();
        }

        static void RestartPlayAfterDiscard()
        {
            EditorApplication.update -= RestartPlayAfterDiscard;
            if (!s_RestartQueued) return;
            s_RestartQueued = false;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                Debug.LogWarning("OAS HUDの確認後にコンパイルまたは更新が始まったため、Playを開始しませんでした。");
                return;
            }
            // 判断後に別の編集が入った場合も、通常のPlayガードで再確認する。
            EditorApplication.isPlaying = true;
        }
    }

    /// <summary>EditorとMCPを止めずに未反映レイアウトの選択を待つ。</summary>
    public sealed class OasResponsiveLayoutPendingWindow : EditorWindow
    {
        static OasResponsiveLayoutPendingWindow s_Window;
        Vector2 m_Scroll;

        public static void ShowConfirmation()
        {
            s_Window = GetWindow<OasResponsiveLayoutPendingWindow>(
                "OAS HUDの未反映レイアウト", false, typeof(SceneView));
            s_Window.minSize = new Vector2(440f, 300f);
            s_Window.Repaint();
        }

        public static void CloseConfirmation()
        {
            OasResponsiveLayoutPendingWindow window = s_Window;
            s_Window = null;
            if (window != null) window.Close();
        }

        void OnDisable()
        {
            if (s_Window == this) s_Window = null;
            OasResponsiveLayoutPlayGuard.CancelPendingConfirmation();
        }

        void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "未反映のHUD編集があるためPlayを中止しました。変更の扱いを選んでください。" +
                "確認待ちの間もEditorとMCPは操作できます。",
                MessageType.Warning);
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            EditorGUILayout.LabelField(OasResponsiveLayoutPlayGuard.PendingSummary, EditorStyles.wordWrappedLabel);
            EditorGUILayout.EndScrollView();
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode ||
                       EditorApplication.isCompiling || EditorApplication.isUpdating))
            {
                if (GUILayout.Button("取り込む（Playは停止したまま）"))
                    OasResponsiveLayoutPlayGuard.TryResolvePendingConfirmation(OasPlayGuardChoice.Capture);
                if (GUILayout.Button("変更を破棄してPlayを続ける"))
                    OasResponsiveLayoutPlayGuard.TryResolvePendingConfirmation(OasPlayGuardChoice.DiscardAndContinue);
            }
            if (GUILayout.Button("Playを中止（編集は保持）"))
                OasResponsiveLayoutPlayGuard.TryResolvePendingConfirmation(OasPlayGuardChoice.Cancel);
        }
    }
}
