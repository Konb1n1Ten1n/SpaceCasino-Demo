#if DEVELOPMENT_BUILD && MP_HUD_VALIDATION
using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using SpaceCasino.Network;
using SpaceCasino.UI.Minimap;
using UnityEngine;

/// <summary>検証ビルド専用。ローカル複数プロセスの参加者色と実描画色をJSON・画像へ出す。</summary>
public sealed class MultiplayerHudValidationProbe : MonoBehaviour
{
    const int SampleCount = 4;
    const int SampleIntervalMilliseconds = 15000;

    [Serializable]
    sealed class Snapshot
    {
        public int processId;
        public int sample;
        public string role;
        public string utc;
        public AvatarData[] avatars;
        public RowData[] rows;
        public ColorData selfArrow;
        public ColorData[] remoteIcons;
    }

    [Serializable]
    sealed class AvatarData
    {
        public string steamId;
        public int colorIndex;
        public ColorData color;
        public bool isLocalPlayer;
        public string location;
    }

    [Serializable]
    sealed class RowData
    {
        public string steamId;
        public string name;
        public ColorData color;
        public bool active;
    }

    [Serializable]
    struct ColorData
    {
        public float r, g, b, a;
        public ColorData(Color value) { r = value.r; g = value.g; b = value.b; a = value.a; }
    }

    string m_OutputDirectory;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void StartProbe()
    {
        string output = ReadOutputDirectory(Environment.GetCommandLineArgs());
        if (string.IsNullOrEmpty(output) || !Path.IsPathRooted(output)) return;
        var probeObject = new GameObject(nameof(MultiplayerHudValidationProbe));
        DontDestroyOnLoad(probeObject);
        var probe = probeObject.AddComponent<MultiplayerHudValidationProbe>();
        probe.m_OutputDirectory = output;
        probe.RunAsync(probe.GetCancellationTokenOnDestroy()).Forget();
    }

    static string ReadOutputDirectory(string[] args)
    {
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (string.Equals(args[i], "-mphud-output", StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }

    async UniTaskVoid RunAsync(System.Threading.CancellationToken token)
    {
        Directory.CreateDirectory(m_OutputDirectory);
        float deadline = Time.realtimeSinceStartup + 180f;
        await UniTask.WaitUntil(
            () => Ready() || Time.realtimeSinceStartup >= deadline,
            cancellationToken: token);
        if (!Ready()) return;

        for (int sample = 1; sample <= SampleCount; sample++)
        {
            UIcanvasCtrl ui = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
            if (ui != null && !ui.IsMultiplayerDialogOpen) ui.OpenMultiplayerHudDialog();
            await UniTask.Delay(300, ignoreTimeScale: true, cancellationToken: token);
            WriteSnapshot(ui, sample);
            if (sample < SampleCount)
                await UniTask.Delay(SampleIntervalMilliseconds, ignoreTimeScale: true, cancellationToken: token);
        }
    }

    static bool Ready()
    {
        UIcanvasCtrl ui = CameraManager.Instance?.UICanvasCtrl;
        return MultiplayerSession.IsActive && NetworkPlayerAvatar.LocalAvatar != null &&
               ui != null && ui.CanUseMultiplayerHudTab();
    }

    void WriteSnapshot(UIcanvasCtrl ui, int sample)
    {
        int processId = System.Diagnostics.Process.GetCurrentProcess().Id;
        var avatarData = new List<AvatarData>();
        foreach (NetworkPlayerAvatar avatar in
            FindObjectsByType<NetworkPlayerAvatar>(FindObjectsSortMode.None))
        {
            avatarData.Add(new AvatarData
            {
                steamId = avatar.SteamId.ToString(),
                colorIndex = avatar.ColorIndex,
                color = new ColorData(avatar.PlayerColor),
                isLocalPlayer = avatar.isLocalPlayer,
                location = avatar.Location.ToString(),
            });
        }

        var rowData = new List<RowData>();
        UIcanvasCtrl.MultiplayerMemberRow[] rows = ui != null ? ui.GetMultiplayerValidationRows() : null;
        if (rows != null)
        {
            foreach (UIcanvasCtrl.MultiplayerMemberRow row in rows)
            {
                if (row == null || row.Root == null) continue;
                rowData.Add(new RowData
                {
                    steamId = row.SteamId.ToString(),
                    name = row.DisplayedName,
                    color = new ColorData(row.DisplayedColor),
                    active = row.Root.activeInHierarchy,
                });
            }
        }

        MinimapHud minimap = FindFirstObjectByType<MinimapHud>(FindObjectsInactive.Include);
        Color[] remoteColors = minimap != null ? minimap.GetValidationRemoteIconColors() : Array.Empty<Color>();
        var remoteData = new ColorData[remoteColors.Length];
        for (int i = 0; i < remoteColors.Length; i++) remoteData[i] = new ColorData(remoteColors[i]);

        var snapshot = new Snapshot
        {
            processId = processId,
            sample = sample,
            role = MultiplayerSession.Role.ToString(),
            utc = DateTime.UtcNow.ToString("O"),
            avatars = avatarData.ToArray(),
            rows = rowData.ToArray(),
            selfArrow = new ColorData(minimap != null ? minimap.GetValidationSelfArrowColor() : Color.clear),
            remoteIcons = remoteData,
        };

        string prefix = $"mphud-{processId}-{sample:D2}";
        File.WriteAllText(Path.Combine(m_OutputDirectory, prefix + ".json"),
            JsonUtility.ToJson(snapshot, true));
        ScreenCapture.CaptureScreenshot(Path.Combine(m_OutputDirectory, prefix + ".png"));
    }
}
#endif
