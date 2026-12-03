using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using DiscordRPC;
using DiscordRPC.Logging;
using TextImport;

[DisallowMultipleComponent]
public class DiscordRpcManager : GameManager<DiscordRpcManager>
{
    [Header("Discord App ID")]
    [SerializeField] private string applicationId = "1510090165102837880"; // 取得したアプリIDを入力

    // コールバック処理（client.Invoke）の実行間隔。
    // ステータス反映にリアルタイム性は不要なため毎フレーム実行しない
    const int InvokeIntervalMs = 1000;

    // 言語確定を待つ上限。これを過ぎたら既定言語で表示だけは出す（下記 FallbackPresenceAsync）
    const int PresenceFallbackDelayMs = 10000;

    private DiscordRpcClient client;
    private CancellationTokenSource invokeLoopCts;

    // 表示中の言語。UIcanvasCtrl.ApplyLanguage から追従させる。
    // Discord側からプレイヤーの言語は取得できない（DiscordRPCのUserにlocaleが無い）ため、
    // ゲーム内の言語設定を使う。初回起動時はOSのシステム言語が既定になるので実質同じ。
    private LocalizationLanguage currentLanguage = LocalizationLanguage.EN;

    // 言語がセーブデータから確定したかどうか。
    // UIcanvasCtrl が言語を確定させるのはセーブのロード完了後（SetInit の await のあと）で、
    // DiscordRpcManager.Start() はそれより前に走る。確定前に presence を送ると
    // プレイヤーの設定と無関係な言語の文言が一瞬表示されてしまうため、確定するまで送らない。
    private bool languageResolved;

    // プレイ開始時刻。言語変更で presence を再送するたびに作り直すと
    // Discord上の経過時間が0に戻ってしまうため、最初の1回だけ生成して使い回す。
    private Timestamps sessionTimestamps;

    void Start()
    {
        if (!IsDiscordRpcEnabled()) return;

        // 1. クライアントのインスタンスを作成
        // 既存のInvokeループだけで配送し、SDK既定の自動イベント配送と重複させない。
        client = new DiscordRpcClient(applicationId, autoEvents: false);

        // 2. ログ設定（Unityのコンソールに警告やエラーを出す）
        client.Logger = new ConsoleLogger() { Level = LogLevel.Warning };

        // 3. 接続成功時のイベントを設定
        // 注意: ハンドラはワーカースレッド上で呼ばれる（Debug.Logはスレッドセーフ）。
        // Unity API（GameObject操作等）を使うハンドラを追加する場合は
        // UniTask.SwitchToMainThread() でメインスレッドへ戻すこと
        client.OnReady += (sender, e) =>
        {
            Debug.Log($"Discord RPC 接続成功: {e.User.Username}");
        };

        // 4. クライアントを初期化してDiscordと接続開始
        client.Initialize();

        // 5. リッチプレゼンスの初期設定。
        // 言語が未確定ならここでは送らない（UIcanvasCtrl.ApplyLanguage が確定後に送る）。
        // 逆にこちらが後発で、既に ApplyLanguage が呼ばれていた場合は
        // その時点では client が null で送れていないため、ここで送る。
        if (languageResolved) RefreshPresence();

        // 6. コールバック処理ループを開始（メインスレッドをブロックしない）
        invokeLoopCts = new CancellationTokenSource();
        InvokeLoopAsync(invokeLoopCts.Token).Forget();
        FallbackPresenceAsync(invokeLoopCts.Token).Forget();
    }

    /// <summary>
    /// 言語がいつまでも確定しない場合の保険。
    /// 言語の確定は UIcanvasCtrl.SetInit() が最後まで進むことに依存しており、
    /// そこが途中で失敗すると ApplyLanguage が一度も呼ばれない。
    /// その場合でもDiscordの表示が完全に出ないままにはせず、既定言語で出しておく。
    /// （languageResolved は立てないので、後から確定すれば正しい言語で上書きされる）
    /// </summary>
    async UniTaskVoid FallbackPresenceAsync(CancellationToken token)
    {
        try
        {
            await UniTask.Delay(PresenceFallbackDelayMs, DelayType.Realtime, PlayerLoopTiming.Update, token);
            if (!languageResolved)
            {
                Debug.LogWarning("[DiscordRpcManager] 言語が確定しないため既定言語でリッチプレゼンスを表示します");
                RefreshPresence();
            }
        }
        catch (OperationCanceledException)
        {
            // 終了時のキャンセルは正常系のため何もしない
        }
    }

    /// <summary>
    /// 表示言語を切り替えて、リッチプレゼンスを出し直す。
    /// UIcanvasCtrl.ApplyLanguage（起動時の復元・設定画面での変更の共通経路）から呼ばれる。
    /// </summary>
    public void ApplyLanguage(LocalizationLanguage lang)
    {
        // 同じ言語で呼び直されたとき（タイトルへ戻ってHomeSceneが再ロードされた等）は送り直さない
        bool changed = !languageResolved || currentLanguage != lang;
        currentLanguage = lang;
        languageResolved = true;
        if (changed) RefreshPresence();
    }

    /// <summary>現在のビルド種別と言語でリッチプレゼンスを組み立てて送る。</summary>
    void RefreshPresence()
    {
        UpdatePresence(GetActivityText(currentLanguage), GetBuildLabel(currentLanguage));
    }

    // ステータスを更新するためのメソッド
    public void UpdatePresence(string state, string details)
    {
        if (!IsDiscordRpcEnabled()) return;
        if (client == null) return;

        // 経過時間の起点は初回のみ確定させる（言語変更のたびに0へ戻さない）
        sessionTimestamps ??= Timestamps.Now;

        client.SetPresence(new RichPresence()
        {
            State = state,
            // 空文字は送らない。null にすると Discord 側でその行自体が表示されなくなる
            Details = string.IsNullOrEmpty(details) ? null : details,
            Timestamps = sessionTimestamps,
            Assets = new Assets()
            {
                // Discord Developer Portalに登録した画像キー（必要なければ削除可）
                LargeImageKey = "icon_large",
                LargeImageText = "SpaceCasino",
            }
        });
    }

    /// <summary>
    /// 2行目（Details）＝ビルド種別。製品版は null を返して行ごと出さない。
    /// </summary>
    static string GetBuildLabel(LocalizationLanguage lang)
    {
        if (DemoBuild.IsPlaytest)
        {
            return lang switch
            {
                LocalizationLanguage.JP => "プレイテスト版",
                LocalizationLanguage.CN => "试玩版",
                LocalizationLanguage.RU => "Плейтест",
                LocalizationLanguage.KO => "플레이테스트",
                _ => "Playtest",
            };
        }

        if (DemoBuild.IsDemo)
        {
            return lang switch
            {
                LocalizationLanguage.JP => "体験版",
                LocalizationLanguage.CN => "体验版",
                LocalizationLanguage.RU => "Демоверсия",
                LocalizationLanguage.KO => "체험판",
                _ => "Demo",
            };
        }

        return null; // 製品版は種別を表示しない
    }

    /// <summary>
    /// 3行目（State）＝ゲーム内容を表す固定のフレーバー文。
    /// プレイ状況（滞在中の惑星・遊んでいる卓など）には追従しない。
    /// 追従させたい場合は、場面ごとに ApplyLanguage と同様の更新経路を足すことになる。
    /// </summary>
    static string GetActivityText(LocalizationLanguage lang)
    {
        return lang switch
        {
            LocalizationLanguage.JP => "自分だけの惑星をつくっている",
            LocalizationLanguage.CN => "正在建造专属星球",
            LocalizationLanguage.RU => "Строит свою планету",
            LocalizationLanguage.KO => "자신만의 행성을 만드는 중",
            _ => "Building their own planet",
        };
    }

    /// <summary>
    /// Discord RPCのコールバック処理を一定間隔でワーカースレッド上で実行する。
    /// 従来はUpdate()で毎フレームメインスレッド実行しており、接続確立時の
    /// イベントバーストで最大354msのヒッチが発生していた（ビルドプロファイル実測）。
    /// </summary>
    async UniTaskVoid InvokeLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await UniTask.Delay(InvokeIntervalMs, DelayType.Realtime, PlayerLoopTiming.Update, token);

                // コールバック処理はワーカースレッドで実行し、メインスレッドのヒッチを防ぐ
                await UniTask.SwitchToThreadPool();

                DiscordRpcClient currentClient = client;
                if (currentClient != null)
                {
                    try
                    {
                        currentClient.Invoke();
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[DiscordRpcManager] コールバック処理に失敗: {e.Message}");
                    }
                }

                // 次のDelayをプレイヤーループ上で待つためメインスレッドへ戻る
                await UniTask.SwitchToMainThread(token);
            }
        }
        catch (OperationCanceledException)
        {
            // 終了時のキャンセルは正常系のため何もしない
        }
    }

    protected override void OnApplicationQuit()
    {
        // 先にInvokeループを停止してからDisposeする
        // （ワーカースレッド上のInvokeとDisposeの競合を防ぐ。万一競合しても
        //   InvokeLoopAsync側のtry-catchが例外を握りつぶすため安全）
        invokeLoopCts?.Cancel();
        invokeLoopCts?.Dispose();
        invokeLoopCts = null;

        // アプリ終了時・Playモード終了時に適切に接続を解除する
        if (client != null)
        {
            client.Dispose();
        }

        // 基底クラスのクリーンアップ処理を呼び出す
        base.OnApplicationQuit();
    }

    private static bool IsDiscordRpcEnabled()
    {
#if UNITY_EDITOR || PORTFOLIO_DEMO
        return false;
#else
        return true;
#endif
    }
}
