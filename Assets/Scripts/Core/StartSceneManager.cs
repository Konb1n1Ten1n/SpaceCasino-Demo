using UnityEngine;

public class StartSceneManager : GameManager<StartSceneManager>
{
    [ReadOnly] public bool LandingOnMyPlanet;
    [ReadOnly] public bool ReturnedFromCasino;

    /// <summary>
    /// スロット選択で選ばれ、シーン再ロード後に読むスロット番号。0 なら指定なし。
    ///
    /// ⚠️ 消費したら必ず 0 に戻すこと（<c>UIcanvasCtrl.SetInit</c>）。残したままだと、
    ///    以後のシーン再ロード（マルチ参加・切断復帰）が全部この番号に引きずられる。
    /// </summary>
    [ReadOnly] public int PendingSaveSlot;

    /// <summary>
    /// シーン再ロード後、タイトルを出さずにそのまま降下させるか。
    /// スロット選択を済ませてから作り直した場合に立てる（選び直させないため）。
    /// </summary>
    [ReadOnly] public bool PendingAutoLanding;

    /// <summary>
    /// シーン再ロード後、タイトルの「友達と遊ぶ」ダイアログを開くか。
    /// マルチプレイでスロットを選び直した場合に立てる。
    /// </summary>
    [ReadOnly] public bool PendingOpenFriendDialogue;

    /// <summary>
    /// 「友達と降り立つ」で選択済みのスロット。Friend ダイアログを閉じたとき、
    /// セッション開始時、参加予約のキャンセル時に 0 へ戻す。
    /// </summary>
    [ReadOnly] public int PreparedFriendSaveSlot;

    /// <summary>
    /// <see cref="PreparedFriendSaveSlot"/> を使用する招待ロビー。0 はまだ招待を受けていない汎用選択。
    /// </summary>
    [System.NonSerialized, ReadOnly] public ulong PreparedFriendLobbyId;

    /// <summary>「友達と降り立つ」で選んだスロットを、最初の招待が利用できる状態で保持する。</summary>
    public void SetPreparedFriendSaveSlot(int slot)
    {
        PreparedFriendSaveSlot = Mathf.Max(0, slot);
        PreparedFriendLobbyId = 0;
    }

    /// <summary>
    /// 選択済みスロットを指定ロビーへ結び付ける。
    /// 最初の招待または同じ招待だけが再利用でき、別ロビーへ置き換わった場合は破棄する。
    /// </summary>
    public bool TryClaimPreparedFriendSaveSlot(ulong lobbyId, out int slot)
    {
        slot = 0;
        if (lobbyId == 0 || PreparedFriendSaveSlot <= 0)
            return false;

        if (PreparedFriendLobbyId != 0 && PreparedFriendLobbyId != lobbyId)
        {
            ClearPreparedFriendSaveSlot();
            return false;
        }

        PreparedFriendLobbyId = lobbyId;
        slot = PreparedFriendSaveSlot;
        return true;
    }

    /// <summary>選択済みスロットと招待ロビーの関連付けを破棄する。</summary>
    public void ClearPreparedFriendSaveSlot()
    {
        PreparedFriendSaveSlot = 0;
        PreparedFriendLobbyId = 0;
    }

    [ReadOnly] public Vector3 SavedCameraPosition;
    [ReadOnly] public Quaternion SavedCameraCurrentRotation;
    [ReadOnly] public float SavedCameraPitch;
    [ReadOnly] public float SavedCameraDistance;
    // Vector3(0, 43.5183296f, -11.4522133f)
    public Vector3 InitialStartPlayerPos = new Vector3(-25.6f, 22.7f, -43.7f);
    public Vector3 InitialPlanetPlayerPos = new Vector3(-25.6f, 22.7f, -43.7f);
    // Vector3(60.6567459f, 358.451202f, 1.56266713f)
    public Vector3 InitialStartPlayerRot = new Vector3(0.0f, -7.643f, 0.0f);
    public Vector3 InitialPlanetPlayerRot = new Vector3(60.6567459f, 358.451202f, 1.56266713f);
}
