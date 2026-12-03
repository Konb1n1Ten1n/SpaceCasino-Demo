#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// BgmDataSO 用カスタムインスペクタ。
/// 各BGMの「元素材（WAVファイル）」のRMS（体感音量に近い平均パワー）を計測し、
/// すべての曲がほぼ同じ音量に聞こえるように各エントリの VolumeScale を自動設定するツールを追加する。
///
/// 計測は AudioClip.GetData ではなくディスク上のWAVを直接デコードして行うため、
/// Unityのインポート設定（Load Type / 圧縮）に左右されず、純粋な元素材の音量を測れる。
/// </summary>
[CustomEditor(typeof(BgmDataSO))]
public class BgmDataSOEditor : Editor
{
    /// <summary>音量そろえの基準の決め方</summary>
    enum TargetMode
    {
        // 一番静かな曲に合わせる。VolumeScaleは減衰方向（0〜1）にしか効かないため、これが安全な既定。
        QuietestTrack = 0,
        // 手動でdBFS目標を指定する。目標が元素材より大きい曲は1.0で頭打ちになる。
        ManualDbfs = 1,
    }

    struct MeasureResult
    {
        public int Index;
        public string Label;
        public bool Ok;
        public float RmsDbfs;
        public float PeakDbfs;
        public float Scale;
        public string Note;
    }

    TargetMode m_TargetMode = TargetMode.QuietestTrack;
    float m_ManualTargetDbfs = -20f;
    readonly List<MeasureResult> m_Results = new List<MeasureResult>();

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("元素材の音量そろえ（RMS自動計測）", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "各BGMの元素材WAVを解析し、体感音量がそろうように VolumeScale を自動設定します。\n" +
            "RMS（平均パワー）による近似です。厳密なラウドネス（LUFS）ではないため、最後に耳で微調整してください。\n" +
            "VolumeScale は減衰方向（0〜1）にしか効きません。基準は『一番静かな曲』が安全です。",
            MessageType.Info);

        m_TargetMode = (TargetMode)EditorGUILayout.EnumPopup("基準", m_TargetMode);
        if (m_TargetMode == TargetMode.ManualDbfs)
        {
            m_ManualTargetDbfs = EditorGUILayout.Slider("目標RMS (dBFS)", m_ManualTargetDbfs, -40f, 0f);
        }

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("① 計測（プレビュー）"))
        {
            Measure();
        }
        using (new EditorGUI.DisabledScope(m_Results.Count == 0))
        {
            if (GUILayout.Button("② 計測結果を VolumeScale に適用"))
            {
                ApplyScales();
            }
        }
        EditorGUILayout.EndHorizontal();

        DrawResults();
    }

    void Measure()
    {
        m_Results.Clear();

        SerializedProperty entries = serializedObject.FindProperty("_entries");
        if (entries == null || entries.arraySize == 0)
        {
            EditorUtility.DisplayDialog("BGM音量計測", "エントリがありません。", "OK");
            return;
        }

        // 1st pass: 各エントリの元素材RMSを計測
        for (int i = 0; i < entries.arraySize; i++)
        {
            SerializedProperty el = entries.GetArrayElementAtIndex(i);
            var clip = el.FindPropertyRelative("_clip").objectReferenceValue as AudioClip;
            var type = (BgmType)el.FindPropertyRelative("_type").enumValueIndex;
            string label = clip != null ? $"{type} / {clip.name}" : $"{type} / (クリップ未設定)";

            var result = new MeasureResult { Index = i, Label = label };

            if (clip == null)
            {
                result.Ok = false;
                result.Note = "クリップ未設定";
                m_Results.Add(result);
                continue;
            }

            if (TryMeasureClip(clip, out float rmsDbfs, out float peakDbfs, out string error))
            {
                result.Ok = true;
                result.RmsDbfs = rmsDbfs;
                result.PeakDbfs = peakDbfs;
            }
            else
            {
                result.Ok = false;
                result.Note = error;
            }
            m_Results.Add(result);
        }

        // 2nd pass: 基準dBを決めて各スケールを算出
        float targetDb = ResolveTargetDb();
        for (int i = 0; i < m_Results.Count; i++)
        {
            MeasureResult r = m_Results[i];
            if (!r.Ok) continue;

            float deltaDb = targetDb - r.RmsDbfs;
            float scale = Mathf.Clamp01((float)Math.Pow(10.0, deltaDb / 20.0));
            r.Scale = scale;
            if (deltaDb > 0.01f)
                r.Note = "目標が元素材より大きいため1.0で頭打ち";
            else if (Mathf.Approximately(scale, 1f))
                r.Note = "基準曲（1.0）";
            m_Results[i] = r;
        }
    }

    /// <summary>基準となるdBFSを決める。QuietestTrackなら計測できた曲の最小値。</summary>
    float ResolveTargetDb()
    {
        if (m_TargetMode == TargetMode.ManualDbfs)
            return m_ManualTargetDbfs;

        float min = float.PositiveInfinity;
        foreach (MeasureResult r in m_Results)
        {
            if (r.Ok && r.RmsDbfs < min)
                min = r.RmsDbfs;
        }
        return float.IsPositiveInfinity(min) ? -20f : min;
    }

    void ApplyScales()
    {
        if (m_Results.Count == 0)
            return;

        serializedObject.Update();
        SerializedProperty entries = serializedObject.FindProperty("_entries");
        int applied = 0;
        foreach (MeasureResult r in m_Results)
        {
            if (!r.Ok) continue;
            if (r.Index < 0 || r.Index >= entries.arraySize) continue;

            SerializedProperty el = entries.GetArrayElementAtIndex(r.Index);
            el.FindPropertyRelative("_volumeScale").floatValue = r.Scale;
            applied++;
        }
        // ApplyModifiedProperties は Undo 登録とアセットのダーティ化を自動で行う
        serializedObject.ApplyModifiedProperties();
        EditorUtility.SetDirty(target);
        AssetDatabase.SaveAssetIfDirty(target);

        Debug.Log($"[BgmDataSOEditor] VolumeScale を {applied} 件のBGMに適用しました。");
    }

    void DrawResults()
    {
        if (m_Results.Count == 0)
            return;

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("計測結果", EditorStyles.boldLabel);
        EditorGUILayout.LabelField($"基準RMS: {ResolveTargetDb():0.0} dBFS", EditorStyles.miniLabel);

        foreach (MeasureResult r in m_Results)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(r.Label, EditorStyles.boldLabel);
            if (r.Ok)
            {
                EditorGUILayout.LabelField(
                    $"RMS {r.RmsDbfs:0.0} dBFS   Peak {r.PeakDbfs:0.0} dBFS   →   VolumeScale {r.Scale:0.000}");
                if (!string.IsNullOrEmpty(r.Note))
                    EditorGUILayout.LabelField(r.Note, EditorStyles.miniLabel);
            }
            else
            {
                EditorGUILayout.LabelField($"計測不可: {r.Note}", EditorStyles.miniLabel);
            }
            EditorGUILayout.EndVertical();
        }
    }

    // -------------------------------------------------------
    // 計測本体
    // -------------------------------------------------------

    /// <summary>
    /// クリップの元素材を計測する。WAVはディスクから直接デコード（元素材そのもの）。
    /// WAV以外は AudioClip.GetData にフォールバックする（インポート済みデータ・失敗しうる）。
    /// </summary>
    static bool TryMeasureClip(AudioClip clip, out float rmsDbfs, out float peakDbfs, out string error)
    {
        rmsDbfs = -150f;
        peakDbfs = -150f;
        error = null;

        string assetPath = AssetDatabase.GetAssetPath(clip);
        if (!string.IsNullOrEmpty(assetPath) &&
            assetPath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            string absPath = Path.GetFullPath(assetPath);
            if (File.Exists(absPath))
                return TryComputeWavLoudness(absPath, out rmsDbfs, out peakDbfs, out error);
        }

        // フォールバック: インポート済みのPCMを読む（圧縮/ストリーミングだと失敗しうる）
        return TryComputeClipLoudnessViaGetData(clip, out rmsDbfs, out peakDbfs, out error);
    }

    static bool TryComputeClipLoudnessViaGetData(AudioClip clip, out float rmsDbfs, out float peakDbfs, out string error)
    {
        rmsDbfs = -150f;
        peakDbfs = -150f;
        error = null;

        try
        {
            int totalSamples = clip.samples * clip.channels;
            if (totalSamples <= 0)
            {
                error = "サンプル数0";
                return false;
            }

            var data = new float[totalSamples];
            if (!clip.GetData(data, 0))
            {
                error = "WAV以外かつGetData失敗（圧縮/ストリーミング設定の可能性）";
                return false;
            }

            double sumSquares = 0;
            double peak = 0;
            for (int i = 0; i < data.Length; i++)
            {
                double s = data[i];
                sumSquares += s * s;
                double a = Math.Abs(s);
                if (a > peak) peak = a;
            }

            rmsDbfs = ToDbfs(Math.Sqrt(sumSquares / data.Length));
            peakDbfs = ToDbfs(peak);
            return true;
        }
        catch (Exception e)
        {
            error = e.Message;
            return false;
        }
    }

    // -------------------------------------------------------
    // WAV デコード（RIFF/WAVE, PCM 8/16/24/32bit・IEEE float 32/64bit, EXTENSIBLE対応）
    // -------------------------------------------------------

    static bool TryComputeWavLoudness(string absPath, out float rmsDbfs, out float peakDbfs, out string error)
    {
        rmsDbfs = -150f;
        peakDbfs = -150f;
        error = null;

        try
        {
            using var fs = new FileStream(absPath, FileMode.Open, FileAccess.Read);
            using var br = new BinaryReader(fs);

            if (ReadFourCC(br) != "RIFF") { error = "RIFFヘッダがありません"; return false; }
            br.ReadUInt32(); // RIFFチャンクサイズ
            if (ReadFourCC(br) != "WAVE") { error = "WAVE形式ではありません"; return false; }

            int audioFormat = 0;
            int bitsPerSample = 0;
            bool haveFmt = false;
            bool haveData = false;
            double sumSquares = 0;
            long sampleCount = 0;
            double peak = 0;

            while (fs.Position + 8 <= fs.Length)
            {
                string chunkId = ReadFourCC(br);
                uint chunkSize = br.ReadUInt32();
                long chunkStart = fs.Position;

                if (chunkId == "fmt ")
                {
                    audioFormat = br.ReadUInt16();
                    br.ReadUInt16();  // channels
                    br.ReadUInt32();  // sampleRate
                    br.ReadUInt32();  // byteRate
                    br.ReadUInt16();  // blockAlign
                    bitsPerSample = br.ReadUInt16();

                    if (audioFormat == 0xFFFE) // WAVE_FORMAT_EXTENSIBLE
                    {
                        ushort cbSize = br.ReadUInt16();
                        if (cbSize >= 22)
                        {
                            br.ReadUInt16(); // validBitsPerSample
                            br.ReadUInt32(); // channelMask
                            audioFormat = br.ReadUInt16(); // SubFormat GUID 先頭2バイト = 実フォーマット
                        }
                    }
                    haveFmt = true;
                }
                else if (chunkId == "data")
                {
                    if (!haveFmt) { error = "fmtチャンクがdataより前にありません"; return false; }
                    AccumulateData(br, chunkSize, audioFormat, bitsPerSample,
                        ref sumSquares, ref sampleCount, ref peak);
                    haveData = true;
                }

                // 次のチャンクへ（実サイズ + ワード境界パディング）
                long next = chunkStart + chunkSize;
                if ((chunkSize & 1) == 1) next += 1;
                if (next <= chunkStart) next = chunkStart + 8; // 破損時の無限ループ回避
                if (next > fs.Length) break;
                fs.Seek(next, SeekOrigin.Begin);
            }

            if (!haveData || sampleCount == 0)
            {
                error = "PCMデータを取得できませんでした";
                return false;
            }

            rmsDbfs = ToDbfs(Math.Sqrt(sumSquares / sampleCount));
            peakDbfs = ToDbfs(peak);
            return true;
        }
        catch (Exception e)
        {
            error = e.Message;
            return false;
        }
    }

    static void AccumulateData(
        BinaryReader br, uint dataSize, int audioFormat, int bitsPerSample,
        ref double sumSquares, ref long sampleCount, ref double peak)
    {
        int bytesPerSample = bitsPerSample / 8;
        if (bytesPerSample <= 0) return;

        long numSamples = dataSize / bytesPerSample;
        const int block = 8192;
        var buf = new byte[bytesPerSample * block];
        long read = 0;

        while (read < numSamples)
        {
            int wantSamples = (int)Math.Min(block, numSamples - read);
            int got = br.Read(buf, 0, wantSamples * bytesPerSample);
            if (got <= 0) break;

            int gotSamples = got / bytesPerSample;
            for (int i = 0; i < gotSamples; i++)
            {
                double s = DecodeSample(buf, i * bytesPerSample, audioFormat, bitsPerSample);
                sumSquares += s * s;
                double a = Math.Abs(s);
                if (a > peak) peak = a;
            }
            read += gotSamples;
            sampleCount += gotSamples;
        }
    }

    /// <summary>1サンプルを [-1, 1] の double に正規化する。WAVはリトルエンディアン。</summary>
    static double DecodeSample(byte[] b, int off, int audioFormat, int bits)
    {
        if (audioFormat == 3) // IEEE float
        {
            if (bits == 32) return BitConverter.ToSingle(b, off);
            if (bits == 64) return BitConverter.ToDouble(b, off);
            return 0;
        }

        // PCM 整数
        switch (bits)
        {
            case 8:
                return (b[off] - 128) / 128.0; // 8bitは符号なし
            case 16:
                return (short)(b[off] | (b[off + 1] << 8)) / 32768.0;
            case 24:
            {
                int v = b[off] | (b[off + 1] << 8) | (b[off + 2] << 16);
                if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000); // 符号拡張
                return v / 8388608.0;
            }
            case 32:
                return BitConverter.ToInt32(b, off) / 2147483648.0;
            default:
                return 0;
        }
    }

    static float ToDbfs(double linear) =>
        linear > 1e-9 ? (float)(20.0 * Math.Log10(linear)) : -150f;

    static string ReadFourCC(BinaryReader br) =>
        Encoding.ASCII.GetString(br.ReadBytes(4));
}
#endif
