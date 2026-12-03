using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

public partial class UIcanvasCtrl : MonoBehaviour
{
    [Header("Title Boot (POST)")]
    [SerializeField, Tooltip("ブートログ全体の親。BootBlackScreen の子に置く")]
    CanvasGroup m_BootPostGroup;
    [SerializeField, Tooltip("ブートログ本文の TMP")]
    TextMeshProUGUI m_BootPostText;
    [SerializeField, Tooltip("右下のスキップ案内 TMP。初期化が完了してスキップが解禁されるまで表示しない")]
    TextMeshProUGUI m_BootPostSkipHint;
    [SerializeField, Min(0f), Tooltip("1行あたりの最低表示間隔（秒・非スケール時間）。初期化が速く終わってもログが一瞬で流れ切らないようにする下限")]
    float m_BootPostLineInterval = 0.14f;
    [SerializeField, Min(0f), Tooltip("最終行を出してからワイプを始めるまでの余韻（秒）")]
    float m_BootPostHoldDuration = 0.45f;
    [SerializeField, Min(0f), Tooltip("ブートログを消すフェード時間（秒）")]
    float m_BootPostFadeOutDuration = 0.18f;
    [SerializeField, Min(1f), Tooltip("ブートログが1行も進まない状態がこの秒数続いたら停滞行に切り替える。1行でも進んでいる限り打ち切らないので、単に起動が遅い環境では誤爆しない")]
    float m_BootPostStageTimeout = 60f;
    [SerializeField, Tooltip("タイトルメニューをレトロ台帳行（RetroMenuRow）で表示する。true の間は旧デザインの拡大演出とグロー演出を行わない")]
    bool m_UseRetroTitleRows = true;

    const string k_BootPostCopyright = "(C) ORBITAL AMUSEMENT SYSTEMS   ALL RIGHTS RESERVED";
    /// <summary>「[100%] 」の後ろに置く、点で埋めた項目名の桁数</summary>
    const int k_BootPostLabelWidth = 28;
    /// <summary>区切り線。著作権行と同じ幅にすることで、数え間違いで幅がずれない</summary>
    static readonly string k_BootPostSeparator = new string('-', k_BootPostCopyright.Length);

    /// <summary>
    /// ブートログの進行を実際の初期化に同期させるための段階。SetInit が節目ごとに報告する。
    /// 値の大小で比較しているため、順序を入れ替えてはいけない。
    /// </summary>
    enum BootStage
    {
        None = 0,
        SaveInitialized,    // SaveManager.InitializeAsync 完了
        SaveLoaded,         // LoadAsync(1) 完了（惑星シードもこの時点で確定している）
        LanguageApplied,    // 設定読込・言語適用・言語UI構築まで完了
        PlanetReady,        // PlanetCtrl.IsReady（惑星メッシュのスキャン・復元完了）
        Completed,          // 初期化すべて完了。ここで初めてスキップが解禁される
    }

    /// <summary>SetInit が報告する初期化の進捗。ブートログの各行はこれを待って出る。</summary>
    BootStage m_BootStage = BootStage.None;

    /// <summary>
    /// 最後にブートログが1行進んだ非スケール時刻。停滞の検出に使う（総経過時間では見ない）。
    /// ⚠️ 段階報告（<see cref="ReportBootStage"/>）だけで打ち直してはいけない。惑星シードと
    /// PlanetCtrl.IsReady は LoadAsync の内側で立ち段階を上げないため、その区間で何行進んでも
    /// 予算が減り続け、正常に進んでいるのに停滞と誤判定する。
    /// </summary>
    float m_BootStageAdvancedAt;

    /// <summary>
    /// 起動時点でスロット1のセーブが存在したか。
    /// ⚠️ 読込後に SlotExists を見てはいけない。LoadCoreAsync は新規セーブのとき内部で SaveAsync() を
    /// 走らせてファイルを作るため（SaveManager.cs の isNewSave 分岐）、LoadAsync 完了後は必ず true になる。
    /// </summary>
    bool m_BootSlotExisted;

    /// <summary>
    /// ホーム惑星の PlanetCtrl。IsReady は LoadAsync の *内側* で立つため、
    /// SetInit の段階報告だけに頼らずここを直接見ることで、読込中の進捗を1行に潰さずに済む。
    /// </summary>
    PlanetCtrl m_BootPlanetCtrl;

    /// <summary>再生中のブートログ。アイリスワイプはこれの完走を待つ。</summary>
    UniTask m_BootPostTask = UniTask.CompletedTask;

    /// <summary>惑星シードが確定したか。LoadAsync の内側で立つ。参照が無い経路では待たせない。</summary>
    bool IsBootPlanetSeedReady => SaveManager.Instance == null || SaveManager.Instance.IsPlanetSeedReady;

    /// <summary>惑星の配置物スキャン・復元が終わったか。これも LoadAsync の内側で立つ。</summary>
    bool IsBootPlanetRestored => m_BootPlanetCtrl == null || m_BootPlanetCtrl.IsReady;

    /// <summary>ブートログの1行。Gate が満たされるまでその行は出ない（null なら即時）。</summary>
    readonly struct BootPostStep
    {
        public readonly Func<bool> Gate;
        public readonly Func<string> Text;

        public BootPostStep(Func<bool> gate, Func<string> text)
        {
            Gate = gate;
            Text = text;
        }
    }

    // ネオン管が点きかけてから安定するまでの各段階（到達α, 所要秒）
    static readonly (float Alpha, float Duration)[] k_TitleLogoIgnitionSteps =
    {
        (0.85f, 0.05f), (0.10f, 0.06f), (1.00f, 0.04f), (0.25f, 0.05f),
        (0.90f, 0.05f), (0.55f, 0.04f), (1.00f, 0.18f),
    };

    /// <summary>
    /// ブートログの再生を開始する。**SetInit の冒頭（初期化を始める前）で呼ぶこと。**
    /// 初期化完了後に呼ぶと、各行の待ち合わせが全て成立済みになり「進行度」にならない。
    /// 実際に流すかどうかの判定はここに集約する。
    /// </summary>
    void StartBootPostSequence()
    {
        m_BootStage = BootStage.None;
        m_BootStageAdvancedAt = Time.unscaledTime;
        m_BootSlotExisted = false;
        m_BootPlanetCtrl = null;

        if (m_BootPostGroup == null || m_BootPostText == null) return;
        // タイトルを出さないデバッグ起動と、黒画面自体を出さない経路（カジノ帰還）では演出も出さない
        if (m_NotDisplayStartMenu || !IsBootBlackScreenActive) return;

        if (m_PlanetTransform != null)
            m_PlanetTransform.TryGetComponent(out m_BootPlanetCtrl);

        // Preserve() で複数回 await できるようにしておく（待つのは FadeOutBootBlackScreenAsync だけだが、
        // 未開始の既定値 UniTask.CompletedTask と扱いを揃えて「二度 await した」事故を潰す）。
        m_BootPostTask = PlayBootPostSequenceAsync(this.GetCancellationTokenOnDestroy()).Preserve();
    }

    /// <summary>
    /// 初期化の節目を報告する。ブートログの各行はこの段階を待って出る。
    /// 段階は下げられない（報告漏れがあっても表示が巻き戻らないようにするため）。
    /// </summary>
    void ReportBootStage(BootStage stage)
    {
        if (stage <= m_BootStage) return;

        m_BootStage = stage;
        // 進んでいる限り停滞タイムアウトは効かせない。総経過時間で切ると、
        // 単に起動が遅いだけの環境で「初期化未完了なのに 100% と表示する」ことになる。
        m_BootStageAdvancedAt = Time.unscaledTime;
    }

    /// <summary>
    /// 起動時点でスロット1のセーブが存在したかを記録する。
    /// ⚠️ LoadAsync より前（InitializeAsync 直後）に呼ぶこと。読込後では新規セーブでも true になる。
    /// </summary>
    void ReportBootSaveSlotExisted(bool existed) => m_BootSlotExisted = existed;

    /// <summary>
    /// 起動時ブラックスクリーンの上に POST ログを流す。初期化と並走する。
    /// 各行は実際の初期化マイルストーン（<see cref="ReportBootStage"/> が上げる段階と、
    /// LoadAsync の内側で立つ惑星シード・PlanetCtrl.IsReady）を待ってから出るため、表示は実際の進行度になる。
    /// 初期化が完了するまでスキップ入力は受け付けない（完了時に右下へ案内を出して解禁する）。
    /// アイリスワイプはログをマスクしないため、必ずワイプの手前で完走を待ち、ログを消してから開くこと。
    /// </summary>
    async UniTask PlayBootPostSequenceAsync(CancellationToken token)
    {
        try
        {
            await RunBootPostSequenceAsync(token);
        }
        catch (Exception e)
        {
            // ⚠️ ここで必ず握ること。このタスクを待つのは SetInit が最後まで走ったときだけなので、
            //    初期化が途中で失敗・中断した起動では誰も await せず、投げた例外がどこにも出ない。
            Debug.LogWarning($"[PlayBootPostSequenceAsync] ブートログ中断: {e.Message}");

            if (m_BootPostGroup != null)
            {
                m_BootPostGroup.alpha = 0f;
                m_BootPostGroup.gameObject.SetActive(false);
            }
        }
        finally
        {
            if (m_BootPostSkipHint != null)
                m_BootPostSkipHint.gameObject.SetActive(false);
        }
    }

    /// <summary>ブートログ本体。例外は呼び出し元の <see cref="PlayBootPostSequenceAsync"/> が握る。</summary>
    async UniTask RunBootPostSequenceAsync(CancellationToken token)
    {
        BootPostStep[] steps = BuildBootPostSteps();

        m_BootPostGroup.alpha = 1f;
        m_BootPostGroup.gameObject.SetActive(true);
        m_BootPostText.text = string.Empty;
        // スキップは初期化完了まで解禁しないので、案内も最初は出さない
        if (m_BootPostSkipHint != null)
            m_BootPostSkipHint.gameObject.SetActive(false);

        StringBuilder sb = new StringBuilder();
        bool skipped = false;

        for (int i = 0; i < steps.Length; i++)
        {
            if (!await WaitBootPostGateAsync(steps[i], token))
            {
                // 行が進まなくなった。ここで残り行を出すと [100%] と "> BOOT COMPLETE" まで出てしまい、
                // 初期化が終わっていないのに終わったと表示することになる。停滞だけを告げる。
                Debug.LogWarning(
                    $"[PlayBootPostSequenceAsync] ブートログが {m_BootPostStageTimeout} 秒進まなかったため、" +
                    $"停滞表示に切り替えます。(stage={m_BootStage})");

                AppendBootPostLine(sb, new BootPostStep(null, () => k_BootPostSeparator));
                AppendBootPostLine(sb, new BootPostStep(null, () => "> STARTUP STALLED.  PLEASE STAND BY."));
                m_BootPostText.text = sb.ToString();

                // ⚠️ ここで return してはいけない。ログを消さないまま抜けるとアイリスワイプが始まり、
                //    ワイプはログをマスクしないので、開いていく画面の上に停滞行が居座る。
                //    初期化の完了を待ってから、下の通常経路でフェードアウトさせる。
                //    初期化が二度と終わらない場合は FadeOutBootBlackScreenAsync 自体が呼ばれないため、
                //    黒画面に停滞行が出たまま止まる（真っ黒で止まるより原因が分かる）。
                await UniTask.WaitUntil(() => m_BootStage >= BootStage.Completed, cancellationToken: token);

                skipped = true;   // 残り行と余韻は挟まずフェードへ抜ける
                break;
            }

            AppendBootPostLine(sb, steps[i]);
            m_BootPostText.text = sb.ToString();

            if (await WaitBootPostSecondsAsync(m_BootPostLineInterval, token))
            {
                // スキップは初期化完了後しか通らないため、残り行の値は全て確定済み
                for (int rest = i + 1; rest < steps.Length; rest++)
                    AppendBootPostLine(sb, steps[rest]);
                m_BootPostText.text = sb.ToString();
                skipped = true;
                break;
            }
        }

        if (!skipped)
            await WaitBootPostSecondsAsync(m_BootPostHoldDuration, token);

        // 案内はフェードの直前まで残す（余韻の間もスキップできるため）
        if (m_BootPostSkipHint != null)
            m_BootPostSkipHint.gameObject.SetActive(false);

        // ⚠️ SetUpdate(true) を外さないこと。他の待機は全て非スケール時間なので、ここだけ Time.timeScale に
        //    依存させると timeScale=0 の起動でこの tween が永久に終わらず、黒画面から出られなくなる。
        await m_BootPostGroup.DOFade(0f, m_BootPostFadeOutDuration)
            .SetUpdate(true)
            .ToUniTask(cancellationToken: token);

        m_BootPostGroup.alpha = 0f;
        m_BootPostGroup.gameObject.SetActive(false);
    }

    /// <summary>
    /// POST ログの各行を組み立てる。ローカライズ対象外（BIOS表記のため固定英字）。
    /// 値は行を出す瞬間に評価する（シードやセーブの有無は待機中に確定するため、先に文字列化してはいけない）。
    /// </summary>
    BootPostStep[] BuildBootPostSteps()
    {
        string version = string.IsNullOrEmpty(Application.version) ? "0.0.0" : Application.version;

        // 実際の初期化マイルストーンに紐づけた進行項目。
        // 割合は項目数から逆算するので、ここに行を足し引きしても最終行は必ず 100% になる。
        // ⚠️ 並びは「実際に早く終わる順」であること。見出しの座りが良い順に並べ替えてはいけない。
        //    後ろの行ほど遅い条件を待つようにしておかないと、先頭付近で遅い条件を待ってしまい、
        //    残り全部が既に成立済み＝0.14秒刻みで一気に流れる（＝進行度として機能しない）。
        //    とくに惑星シードと PlanetCtrl.IsReady は LoadAsync の *内側* で立つので、
        //    SetInit の段階報告（SaveLoaded 以降）より前に置くこと。
        var progress = new List<(Func<bool> Gate, string Label, Func<string> Value)>
        {
            (() => m_BootStage >= BootStage.SaveInitialized, "OPERATOR PROFILE", () => "LOADED"),
            (() => m_BootStage >= BootStage.SaveInitialized, "SESSION RECORD",
                () => m_BootSlotExisted ? "FOUND" : "NEW"),
            (null, "DISPLAY", () => $"{Screen.width}X{Screen.height}"),
            (() => IsBootPlanetSeedReady, "SURFACE CHART",
                () => SaveManager.Instance != null && SaveManager.Instance.IsPlanetSeedReady
                    ? $"0x{SaveManager.Instance.PlanetSeed:X8}"
                    : "UNCHARTED"),
            (() => IsBootPlanetSeedReady, "CLIMATE CLASS", () => "SEMI-ARID"),
            (() => IsBootPlanetRestored, "TERRAIN BUILD", () => "COMPLETE"),
            (() => IsBootPlanetRestored, "ATMOSPHERE SIM", () => "RUNNING"),
            (() => m_BootStage >= BootStage.SaveLoaded, "CONTROL LINK", () => "ESTABLISHED"),
            (() => m_BootStage >= BootStage.LanguageApplied, "LANGUAGE PACK",
                () => m_CurrentLanguage.ToString()),
            (() => m_BootStage >= BootStage.PlanetReady, "VISITOR ROUTINE", () => "STANDBY"),
            (() => m_BootStage >= BootStage.Completed, "UNIT HOME-01", () => "ONLINE"),
        };

        var steps = new List<BootPostStep>
        {
            new BootPostStep(null, () => $"SPACE CASINO OS   V{version}"),
            new BootPostStep(null, () => k_BootPostCopyright),
            new BootPostStep(null, () => k_BootPostSeparator),
        };

        for (int i = 0; i < progress.Count; i++)
        {
            // 最終項目がちょうど 100% になるよう、項目数から等分する
            int percent = Mathf.RoundToInt(100f * (i + 1) / progress.Count);
            (Func<bool> gate, string label, Func<string> value) = progress[i];
            steps.Add(new BootPostStep(gate, () => $"[{percent,3}%] {FormatBootPostLabel(label)} {value()}"));
        }

        steps.Add(new BootPostStep(null, () => k_BootPostSeparator));
        steps.Add(new BootPostStep(null, () => "> BOOT COMPLETE.  HAVE A NICE GAME."));

        return steps.ToArray();
    }

    /// <summary>項目名の後ろを点で埋めて、値の開始位置を揃える。</summary>
    static string FormatBootPostLabel(string label) =>
        (label + " ").PadRight(k_BootPostLabelWidth, '.');

    /// <summary>1行ぶんを本文へ追記する。値は追記のたびに評価する。</summary>
    static void AppendBootPostLine(StringBuilder sb, BootPostStep step)
    {
        if (sb.Length > 0) sb.Append('\n');
        sb.Append(step.Text());
    }

    /// <summary>
    /// その行が待っている条件が成立するまで待つ。成立したら true、停滞で諦めたら false。
    /// 判定は「最後に1行進んでからの経過」なので、進んでいる限り何秒かかっても打ち切らない。
    /// スキップはここでは見ない。ゲート待ち中は必ず未完了＝解禁前であり、見ても必ず不可になるため。
    /// </summary>
    async UniTask<bool> WaitBootPostGateAsync(BootPostStep step, CancellationToken token)
    {
        if (step.Gate != null)
        {
            while (!step.Gate())
            {
                token.ThrowIfCancellationRequested();

                if (Time.unscaledTime - m_BootStageAdvancedAt >= m_BootPostStageTimeout) return false;

                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
        }

        // 1行進んだので停滞タイマーを打ち直す（m_BootStageAdvancedAt の注意書きを参照）
        m_BootStageAdvancedAt = Time.unscaledTime;
        return true;
    }

    /// <summary>指定秒だけ待ちつつスキップ入力を監視する。スキップされたら true。</summary>
    async UniTask<bool> WaitBootPostSecondsAsync(float seconds, CancellationToken token)
    {
        float elapsed = 0f;
        while (elapsed < seconds)
        {
            token.ThrowIfCancellationRequested();
            if (PollBootSkip()) return true;

            await UniTask.Yield(PlayerLoopTiming.Update, token);
            elapsed += Time.unscaledDeltaTime;
        }
        return false;
    }

    /// <summary>
    /// 毎フレーム呼ぶ。初期化が完了していればスキップを解禁して右下に案内を出し、
    /// 解禁済みでスキップ入力があったときだけ true を返す。完了前は押されても何も起きない。
    /// </summary>
    bool PollBootSkip()
    {
        bool allowed = m_BootStage >= BootStage.Completed;

        if (m_BootPostSkipHint != null && m_BootPostSkipHint.gameObject.activeSelf != allowed)
        {
            m_BootPostSkipHint.gameObject.SetActive(allowed);

            // 解禁と同じフレームに来た入力は捨てる。案内を1フレームも見ないまま飛ぶのを防ぐ。
            if (allowed) return false;
        }

        return allowed && IsBootSkipInputPressed();
    }

    static bool IsBootSkipInputPressed()
    {
        if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame) return true;
        if (Mouse.current != null &&
            (Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame)) return true;
        if (Gamepad.current != null &&
            (Gamepad.current.buttonSouth.wasPressedThisFrame || Gamepad.current.startButton.wasPressedThisFrame)) return true;
        return false;
    }

    /// <summary>
    /// ネオンロゴを「点灯」させる。ブートログ→アイリスワイプが終わった後に呼ぶこと。
    /// </summary>
    async UniTask PlayTitleLogoIgnitionAsync()
    {
        if (StartScene == null || StartScene.TitleLogo == null) return;

        StartScene.TitleLogo.alpha = 0f;

        Sequence seq = DOTween.Sequence();
        foreach ((float alpha, float duration) in k_TitleLogoIgnitionSteps)
        {
            float targetAlpha = alpha;
            _ = seq.Append(DOTween.To(
                () => StartScene.TitleLogo.alpha,
                x => StartScene.TitleLogo.alpha = x,
                targetAlpha, duration));
        }

        try
        {
            await seq.ToUniTask(cancellationToken: this.GetCancellationTokenOnDestroy());
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[PlayTitleLogoIgnitionAsync] 点灯演出中断: {e.Message}");
            seq.Kill();
            if (StartScene?.TitleLogo != null)
                StartScene.TitleLogo.alpha = 1f;
        }
    }
}
