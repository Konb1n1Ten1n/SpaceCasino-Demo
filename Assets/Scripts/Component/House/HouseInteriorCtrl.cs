using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>
/// ドローンステーション（プレイヤーの家）の屋内。
///
/// 屋内はワールド上の別の場所に常設された「屋内専用の惑星」で、入口をインタラクトすると
/// 暗転のあいだにプレイヤーとカメラだけがそちらへ移る。シーン遷移もロードも行わない。
///
/// ⚠️ 屋内の惑星は <c>PlanetCtrl._isStaticPlanet = true</c> にすること。false のままだと
///    Start で <c>SaveManager.SetPlanetCtrl</c> を呼び、ホーム惑星の登録を奪って
///    屋外の建築物が丸ごとセーブされなくなる。
/// ⚠️ 屋内の床・ドーム・惑星コライダーは専用レイヤー（HouseInterior）に置くこと。
///    建築配置のレイは距離無限なので、Default に置くと屋外から数千 m 先の床に当たる。
/// </summary>
[DisallowMultipleComponent]
public class HouseInteriorCtrl : MonoBehaviour
{
    /// <summary>シーンにある屋内。1 つしか置かない前提。</summary>
    public static HouseInteriorCtrl Current { get; private set; }

    [Header("屋内の惑星")]
    [Tooltip("屋内の床が張られている惑星。_isStaticPlanet = true にしておくこと")]
    [SerializeField] private PlanetCtrl m_InteriorPlanet;

    [Tooltip("入室したときに立つ位置。屋内の惑星の子に置く（惑星中心からの方向だけを使う）")]
    [SerializeField] private Transform m_SpawnAnchor;

    [Header("部屋の広さ")]
    [Tooltip("床の半径（m）。ドームの半径と揃えること")]
    [SerializeField, Min(1f)] private float m_RoomRadius = 14f;

    [Tooltip("壁の手前に空ける余白（m）。プレイヤーはこのぶん内側までしか歩けない")]
    [SerializeField, Min(0f)] private float m_WallMargin = 1.2f;

    [Header("出入りの暗転")]
    [Tooltip("暗転の片道の秒数")]
    [SerializeField, Min(0.05f)] private float m_FadeDuration = 0.25f;

    /// <summary>いま屋内にいるか。</summary>
    public bool IsInside { get; private set; }

    /// <summary>
    /// いま自分が入室に使った入口の UniqueId。屋外にいるあいだは null。
    ///
    /// ⚠️ 屋内は1部屋しかなく、どの家の入口からも同じ部屋に入る。そのため
    ///    「誰かが屋内にいる」だけでは、惑星上のどの家をロックすべきか決まらない。
    ///    入室に使った入口を覚えておき、その家だけをロックする。
    /// </summary>
    public string CurrentEntranceUniqueId { get; private set; }

    /// <summary>
    /// その家（入口の UniqueId）に、いま中にいる人がいるか。
    /// 「中に人がいるあいだは家を掴めない・動かせない・回収できない」判定に使う。
    ///
    /// ⚠️ 自分の <see cref="IsInside"/> だけで判定しないこと。ホストが屋外から
    ///    自分の家を回収しようとしている、まさにその瞬間にゲストが中にいる場合を取り逃す。
    /// ⚠️ 入口が分からない在室者（UniqueId が空）は、どの家か特定できない以上
    ///    「全部の家に居る」ものとして扱う。判断基準は「取り違えたとき、
    ///    余計にロックするのと、人が中に居る家を消してしまうのと、どちらがましか」。
    /// </summary>
    public static bool IsHouseOccupied(string entranceUniqueId)
    {
        // どの家を訊かれているのか分からない場合も、誰か1人でも屋内にいればロックする
        bool unknownHouse = string.IsNullOrEmpty(entranceUniqueId);

        if (Current != null && Current.IsInside)
        {
            if (unknownHouse ||
                string.IsNullOrEmpty(Current.CurrentEntranceUniqueId) ||
                Current.CurrentEntranceUniqueId == entranceUniqueId)
            {
                return true;
            }
        }

        return SpaceCasino.Network.MultiplayerSession.IsActive &&
               SpaceCasino.Network.NetworkPlayerAvatar.IsAnyPlayerInsideHouse(entranceUniqueId);
    }

    /// <summary>出入りの処理中か。二重に走らせないためのガード。</summary>
    public bool IsTransitioning { get; private set; }

    /// <summary>屋内の惑星。未設定なら null。</summary>
    public PlanetCtrl InteriorPlanet => m_InteriorPlanet;

    /// <summary>
    /// 部屋の中心（惑星ローカルの +Y）から歩ける最大角度（度）。
    /// カメラ制御が屋内の移動範囲を丸めるのに使う。惑星が未設定なら 0（＝制限しない）。
    /// </summary>
    public float WalkableAngleLimitDegrees
    {
        get
        {
            if (m_InteriorPlanet == null) return 0f;

            float radius = m_InteriorPlanet.PlanetRadius;
            if (radius <= 0f) return 0f;

            float walkable = Mathf.Max(0f, m_RoomRadius - m_WallMargin);
            return walkable / radius * Mathf.Rad2Deg;
        }
    }

    /// <summary>入室前に立っていた屋外の位置。退室でここへ戻す。</summary>
    private Home_CameraMoveCtrl.PlanetStandpoint m_OutdoorStandpoint;

    /// <summary>屋内の配置物をセーブから復元し終えたか。</summary>
    private bool m_Restored;

    /// <summary>
    /// いま部屋に出ているのが、ホストから配られた内容か（＝自分のセーブの内容ではない）。
    ///
    /// ⚠️ これが立っているあいだ <see cref="CollectPlacedObjectsData"/> は null を返し、
    ///    セーブへの書き出しを止める。立てないと、ゲストとして参加しただけで
    ///    自分のセーブの屋内がホストの家具で恒久的に上書きされる
    ///    （切断でゲスト判定が外れた瞬間から SaveManager のセーブ抑止が解けるため、
    ///     切断ダイアログを開いているあいだのオートセーブが書き込んでしまう）。
    /// </summary>
    public bool IsShowingRemoteContent { get; private set; }

    /// <summary>
    /// これから部屋にホストの内容を出すことを記録する。ゲスト側の同期が書き込む直前に呼ぶ。
    /// </summary>
    public void MarkShowingRemoteContent()
    {
        IsShowingRemoteContent = true;
    }

    private Home_CameraMoveCtrl m_CameraCtrl;
    private UIcanvasCtrl m_UIcanvasCtrl;

    private void Awake()
    {
        if (Current != null && Current != this)
        {
            Debug.LogWarning($"[HouseInteriorCtrl] 屋内が複数あります。{name} は無視されます。", this);
            enabled = false;
            return;
        }

        Current = this;
    }

    private void OnDestroy()
    {
        if (Current == this) Current = null;
    }

    private void Start()
    {
        // ⚠️ SaveManager への登録はここでしか行われない。屋内の惑星は静的惑星なので
        //    PlanetCtrl.Start の SetPlanetCtrl 経路を通らず、登録しなければ屋内の家具が
        //    一度もセーブに書かれない。
        RegisterToSaveManagerAsync().Forget();
    }

    private async UniTaskVoid RegisterToSaveManagerAsync()
    {
        try
        {
            await UniTask.WaitUntil(() => SaveManager.Instance != null,
                cancellationToken: this.GetCancellationTokenOnDestroy());
        }
        catch (OperationCanceledException)
        {
            return;
        }

        SaveManager.Instance.SetHouseInterior(this);

        // ⚠️ 登録が間に合わなかった場合の保険。ロードの復元呼び出しは SaveManager 側から
        //    来るが、その呼び出しより後にこの登録が済むと一生届かない。
        //    「ロードが終わるまで待って、まだ復元していなければ自分で復元する」で
        //    どの順序（登録が先／ロードが先／ロードの最中）でも 1 回だけ復元される。
        //    ⚠️ IsLoadCompleted が既に true でも待機は素通りするので分岐は要らない。
        try
        {
            await UniTask.WaitUntil(() => SaveManager.Instance == null || SaveManager.Instance.IsLoadCompleted,
                cancellationToken: this.GetCancellationTokenOnDestroy());
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!m_Restored && SaveManager.Instance != null)
        {
            RestorePlacedObjectsFromSave(SaveManager.Instance.GetIndoorPlacedObjects(),
                SaveManager.Instance.BuildInventory);
        }
    }

    /// <summary>
    /// 屋内に置かれている建築物を集める。まだ復元していない場合は null を返し、
    /// 呼び出し側（SaveManager）にセーブの書き換えを見送らせる。
    ///
    /// ⚠️ 復元前に空リストを返してはいけない。ロードが終わる前にオートセーブが走ると、
    ///    屋内の家具が 0 件で上書きされて消える。
    /// </summary>
    public List<PlacedObjectSaveData> CollectPlacedObjectsData()
    {
        if (!m_Restored) return null;

        // ⚠️ ホストから配られた内容が出ているあいだも書き出さないこと。復元済みフラグは
        //    参加前の自分のロードで既に立っているため、ここを見ないと他人の部屋が
        //    そのまま自分のセーブへ書き込まれる（IsShowingRemoteContent の注意書きを読むこと）。
        if (IsShowingRemoteContent) return null;

        if (m_InteriorPlanet == null) return null;

        return m_InteriorPlanet.GetPlacedObjectsData();
    }

    /// <summary>
    /// セーブから屋内の建築物を復元する。SaveManager のロード完了時に呼ばれる。
    /// </summary>
    public void RestorePlacedObjectsFromSave(List<PlacedObjectSaveData> dataList, BuildObjectInventory inventory)
    {
        if (m_InteriorPlanet == null)
        {
            Debug.LogWarning("[HouseInteriorCtrl] 屋内の惑星が未設定のため、屋内の建築物を復元できません。", this);
            return;
        }

        // dataList が null（キーを持たない古いセーブ）でも RestorePlacedObjects は
        // 「既存を全部消して 0 件にする」正しい動作をする。空の部屋として復元される。
        m_InteriorPlanet.RestorePlacedObjects(dataList, inventory);
        m_Restored = true;

        // 自分のセーブの内容に戻ったので、書き出しの停止を解く
        IsShowingRemoteContent = false;
    }

    /// <summary>
    /// 屋内へ入る。<paramref name="entrance"/> は戻ってくる位置の基準に使う。
    ///
    /// <paramref name="entranceUniqueId"/> には、入口の建築物の UniqueId を
    /// <b>確認ダイアログを出すより前に</b> 解決したものを渡す。
    /// ⚠️ ここで解決し直さないこと。確認を待っているあいだにホストがその家を回収すると
    ///    実体が破棄され、UniqueId を取れないまま「どの家か不明」で入室してしまう。
    ///    そうなると在室のあいだ惑星上の全ての家がロックされる（IsHouseOccupied の安全側の倒し方）。
    /// </summary>
    public async UniTask EnterAsync(HouseEntrance entrance, string entranceUniqueId)
    {
        if (IsInside || IsTransitioning) return;
        if (!TryResolveDependencies())
        {
            WarnMissingDependencies("入室できません");
            return;
        }

        if (m_InteriorPlanet == null)
        {
            Debug.LogWarning("[HouseInteriorCtrl] 屋内の惑星が未設定のため入室できません。", this);
            return;
        }

        IsTransitioning = true;
        try
        {
            // ⚠️ 控えるのは暗転より前。暗転中にカメラを動かすので、動かしたあとに控えると
            //    「屋内の位置」を屋外の帰還先として保存してしまう。
            m_OutdoorStandpoint = m_CameraCtrl.CaptureStandpoint();

            Vector3 spawnPoint = ResolveSpawnPoint();

            // どの家から入ったかを控える。ロックするのはこの家だけになる。
            // ⚠️ 印は入口そのものではなく、その建築物の UniqueId で持つ。
            //    HouseEntrance は建築オブジェクトのプレハブのルートに付くので、
            //    同じルートの PlacedObjectMarker が惑星・ネットワーク・セーブで共通の識別子になる。
            //    渡されていなければ（呼び出し側が解決できなかった場合）ここで取り直す。
            if (string.IsNullOrEmpty(entranceUniqueId))
                entranceUniqueId = ResolveEntranceUniqueId(entrance);

            // 暗転中に ForceExitOutdoor が割り込んだら入室そのものを取り消す。
            // ⚠️ 世代番号で見分けること。暗転は 1 フレームでは終わらないので、
            //    そのあいだにタイトル復帰などが屋外へ引き戻した場合、この続きが
            //    「もう屋内ではない」状態の上から屋内へ入れ直してしまう。
            int generation = ++m_TransitionGeneration;

            await m_UIcanvasCtrl.PlayHouseFadeAsync(m_FadeDuration, () =>
            {
                if (m_TransitionGeneration != generation) return;

                IsInside = true;

                // ⚠️ ApplyHouseInteriorState より前に入れること。あちらが滞在場所と
                //    入口の UniqueId をまとめてネットワークへ送るので、後から入れると
                //    「屋内にいるが入口は不明」として全部の家がロックされる。
                CurrentEntranceUniqueId = entranceUniqueId;

                m_CameraCtrl.SetInsideHouse(true);
                m_CameraCtrl.TeleportToPlanetSurface(
                    m_InteriorPlanet, spawnPoint, m_CameraCtrl.IndoorCameraHeight);
                m_UIcanvasCtrl.ApplyHouseInteriorState(true);
            });
        }
        finally
        {
            IsTransitioning = false;
        }
    }

    /// <summary>
    /// 屋内から出る。入室前に立っていた場所へ戻す。
    /// </summary>
    public async UniTask ExitAsync()
    {
        if (!IsInside || IsTransitioning) return;
        if (!TryResolveDependencies())
        {
            WarnMissingDependencies("退室できません");
            return;
        }

        IsTransitioning = true;
        try
        {
            // ⚠️ 入室と同じく世代番号で見張ること。暗転のあいだに ForceExitOutdoor が
            //    先に屋外へ引き戻していた場合、ここが二度目の RestoreStandpoint を撃ち、
            //    タイトルへの上昇演出の途中でカメラが古い立ち位置へ飛ぶ。
            int generation = ++m_TransitionGeneration;

            await m_UIcanvasCtrl.PlayHouseFadeAsync(m_FadeDuration, () =>
            {
                if (m_TransitionGeneration != generation) return;

                IsInside = false;
                CurrentEntranceUniqueId = null;

                // ⚠️ 屋内フラグを先に下ろすこと。RestoreStandpoint の距離クランプは
                //    このフラグで屋内用と屋外用を切り替えるため、立てたままだと
                //    屋外の距離（55〜75）が屋内の範囲へ丸められて地面にめり込む。
                m_CameraCtrl.SetInsideHouse(false);
                m_CameraCtrl.RestoreStandpoint(m_OutdoorStandpoint);
                m_UIcanvasCtrl.ApplyHouseInteriorState(false);
            });
        }
        finally
        {
            IsTransitioning = false;
        }
    }

    /// <summary>
    /// 演出を挟まずにその場で屋外へ戻す。タイトル復帰など、屋内にいるまま
    /// 別の遷移が始まる経路から呼ぶ。
    ///
    /// ⚠️ 屋内フラグを立てたまま別の遷移へ進ませないこと。カメラのズーム範囲は
    ///    このフラグで屋内用（惑星半径＋5〜13m）へ切り替わるため、立ったまま
    ///    屋外へ出ると以後どの惑星でも地表すれすれに固定され、戻す手段
    ///    （屋内の出口）にも到達できなくなる。
    /// </summary>
    public void ForceExitOutdoor()
    {
        // 暗転中の入退室があれば取り消す（世代番号を進めると EnterAsync / ExitAsync が自分で降りる）
        m_TransitionGeneration++;

        if (!IsInside) return;

        IsInside = false;
        IsTransitioning = false;
        CurrentEntranceUniqueId = null;

        // ⚠️ ここは EnterAsync / ExitAsync と違い、依存が揃わなくても打ち切らないこと。
        //    「どちらか片方だけ取れなかったので何もしない」で抜けると、
        //    HouseInteriorCtrl 側は屋外・カメラ側は屋内という、まさにこの関数が
        //    潰そうとしている半端な状態が残る。取れたものから順に必ず下ろす。
        if (!TryResolveDependencies())
            WarnMissingDependencies("屋外へ戻す途中で依存が欠けています（取れた分だけ状態を下ろします）");

        if (m_CameraCtrl != null)
        {
            // ⚠️ 屋内フラグを先に下ろすこと（ExitAsync と同じ理由）。
            m_CameraCtrl.SetInsideHouse(false);
            m_CameraCtrl.RestoreStandpoint(m_OutdoorStandpoint);
        }

        // ⚠️ ここを飛ばすとサーバーからは「まだその家の中にいる」ままになり、その家が
        //    誰にも動かせなくなる。FindFirstObjectByType は非アクティブを拾わないので、
        //    取り逃したときは CameraManager の控えからも引く。
        // ⚠️ この保険は退室側だけに置くこと。TryResolveDependencies に入れると
        //    EnterAsync / ExitAsync の可否判定まで緩み、UI が畳まれている瞬間に
        //    暗転の出ない入退室が通ってしまう。
        // ⚠️ 代わりに NetworkPlayerAvatar.PushLocalLocation を直接呼んで済ませないこと。
        //    あちらが送る滞在場所は UIcanvasCtrl.IsInsideHouse から決まるので、
        //    ApplyHouseInteriorState を飛ばしたまま送ると「屋内・入口は不明」が流れ、
        //    惑星上の全部の家がロックされる。
        UIcanvasCtrl ui = m_UIcanvasCtrl != null
            ? m_UIcanvasCtrl
            : (CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null);
        ui?.ApplyHouseInteriorState(false);
    }

    /// <summary>入退室の世代番号。暗転中に割り込まれた入室を取り消すために使う。</summary>
    private int m_TransitionGeneration;

    /// <summary>
    /// 入口の建築オブジェクトの UniqueId を取る。取れなければ null。
    /// null は「どの家か分からない」＝全部の家をロックする側に倒れる（IsHouseOccupied 参照）。
    /// </summary>
    private static string ResolveEntranceUniqueId(HouseEntrance entrance)
    {
        if (entrance == null) return null;
        if (!entrance.TryGetComponent(out PlacedObjectMarker marker)) return null;

        return string.IsNullOrEmpty(marker.UniqueId) ? null : marker.UniqueId;
    }

    /// <summary>入室位置のワールド座標。アンカー未設定なら部屋の中心。</summary>
    private Vector3 ResolveSpawnPoint()
    {
        if (m_SpawnAnchor != null) return m_SpawnAnchor.position;

        Transform planet = m_InteriorPlanet.transform;
        return planet.position + planet.up * Mathf.Max(1f, m_InteriorPlanet.PlanetRadius);
    }

    /// <summary>
    /// カメラ制御と UI を解決する。両方そろったら true。
    ///
    /// ⚠️ 警告文をここで出さないこと。<see cref="ForceExitOutdoor"/> は戻り値を無視して
    ///    取れたものだけ処理を続けるため、「出入りできません」と出すと嘘になる。
    ///    足りないものの報告は呼び出し側の文脈で行う。
    /// </summary>
    private bool TryResolveDependencies()
    {
        if (m_CameraCtrl == null) m_CameraCtrl = FindFirstObjectByType<Home_CameraMoveCtrl>();
        if (m_UIcanvasCtrl == null) m_UIcanvasCtrl = FindFirstObjectByType<UIcanvasCtrl>();

        return m_CameraCtrl != null && m_UIcanvasCtrl != null;
    }

    /// <summary>依存が解決できなかったことを、呼び出し側の文脈つきで知らせる。</summary>
    private void WarnMissingDependencies(string context)
    {
        Debug.LogWarning(
            $"[HouseInteriorCtrl] {context}: カメラ制御={(m_CameraCtrl != null ? "あり" : "なし")} " +
            $"UI={(m_UIcanvasCtrl != null ? "あり" : "なし")}", this);
    }
}
