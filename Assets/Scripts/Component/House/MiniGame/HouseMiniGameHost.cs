using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;

namespace SpaceCasino.House
{
    /// <summary>
    /// 家のミニゲーム筐体の共通の枠。開いている筐体は常に 1 台だけで、
    /// カメラ操作の停止と復帰・カーソル・レティクル・二重起動の防止をここに集約する。
    ///
    /// 筐体（<see cref="HouseArcadeCabinet"/>）を開くと、まずゲーム選択メニュー
    /// （<see cref="HouseArcadeMenuUI"/>）が映る。メニューでゲームを選ぶと <see cref="StartGame"/> で
    /// そのゲーム（<see cref="HouseMiniGameBase"/>）の画面に切り替わり、ゲームの ESC／「やめる」で
    /// <see cref="ReturnToMenu"/> がメニューへ戻す。メニューで ESC を押すと筐体を閉じる。
    /// カメラ寄せと復帰は「筐体を開く／閉じる」のときだけで、メニューとゲームの行き来では動かさない。
    ///
    /// ⚠️ ここが唯一の出入口である。個々のゲーム（<see cref="HouseMiniGameBase"/> の派生）は
    ///    自前でカメラやカーソルを触らないこと。復帰の抜けは、ゲームを足すたびに増える種類の
    ///    バグで、実際に <see cref="PaintableCanvas"/> は同じ後始末を自分で持っている。
    ///
    /// ⚠️ <c>DisableDomainReload</c> 環境では static が Play をまたいで残る。
    ///    破棄済み（fake-null）を掴んだままにならないよう、判定は必ず Unity の <c>==</c> で行う。
    /// </summary>
    public static class HouseMiniGameHost
    {
        private static HouseArcadeCabinet s_ActiveCabinet;
        private static HouseMiniGameBase s_ActiveGame;
        private static HouseArcadeMenuUI s_Menu;

        /// <summary>いま開いている筐体。無ければ null。</summary>
        public static HouseArcadeCabinet ActiveCabinet
        {
            get
            {
                // 破棄済みを掴んでいたら「開いていない」に倒す
                if (s_ActiveCabinet == null) s_ActiveCabinet = null;
                return s_ActiveCabinet;
            }
        }

        /// <summary>いま画面に出ているゲーム。メニューを見ている（何も選んでいない）あいだは null。</summary>
        public static HouseMiniGameBase ActiveGame
        {
            get
            {
                if (s_ActiveGame == null) s_ActiveGame = null;
                return s_ActiveGame;
            }
        }

        /// <summary>筐体を開いている最中か（メニューかゲームのどちらかが映っている）。各所の入力ガードはこれを見る。</summary>
        public static bool IsAnyPlaying => ActiveCabinet != null;

        /// <summary>開いたときのカーソルの状態。閉じるときにここへ戻す。</summary>
        private static CursorLockMode s_PreviousCursorLock;
        private static bool s_PreviousCursorVisible;

        private static UIcanvasCtrl s_UIcanvasCtrl;
        private static Home_CameraMoveCtrl s_HomeCameraCtrl;

        // ---- カメラ寄せ ----
        // 開く前のカメラ姿勢。閉じるときにここへ戻す。
        private static Camera s_Camera;
        private static Transform s_Rig;
        private static Vector3 s_CachedRigPos;
        private static Vector3 s_CachedCamLocalPos;
        private static Quaternion s_CachedCamLocalRot;

        /// <summary>カメラを動かしたか。動かしていないなら戻す必要も無い。</summary>
        private static bool s_CameraMoved;

        /// <summary>
        /// カメラが寄り切るまでの間、画面の操作を止めている最中か。
        /// この間に出た画面（メニューでもゲームでも）は作った直後に操作不可にする。
        /// </summary>
        private static bool s_ApproachBlocking;

        /// <summary>
        /// 寄せの世代。開くたび・閉じるたびに進める。
        ///
        /// ⚠️ 「同じ筐体を素早く閉じて開き直す」を <see cref="ActiveCabinet"/> の比較では弾けない。
        ///    筐体は閉じても破棄されないので、1 回目の待機が生き残ったまま
        ///    <c>ActiveCabinet == cabinet</c> が真になり、2 回目の寄せが終わる前に入力を解除してしまう。
        /// </summary>
        private static int s_ApproachGeneration;

        // ------------------------------------------------------------------
        // 開く・閉じる
        // ------------------------------------------------------------------

        /// <summary>
        /// 筐体を開く（ゲーム選択メニューが映る）。すでに何か開いていれば何もしない。
        /// </summary>
        public static void Open(HouseArcadeCabinet cabinet)
        {
            if (cabinet == null) return;
            if (IsAnyPlaying) return;

            s_UIcanvasCtrl = Object.FindFirstObjectByType<UIcanvasCtrl>();
            s_HomeCameraCtrl = Object.FindFirstObjectByType<Home_CameraMoveCtrl>();

            s_PreviousCursorLock = Cursor.lockState;
            s_PreviousCursorVisible = Cursor.visible;

            // ⚠️ 先にフラグを立てること。カメラ操作の停止やレティクル抑制が
            //    IsAnyPlaying を見る経路（UIcanvasCtrl.IsCameraControlBlockedByUi）に
            //    先回りされると、同じフレームのうちに復帰処理が走る。
            s_ActiveCabinet = cabinet;
            s_ActiveGame = null;

            // カーソルの表示はゲームパッドかどうかで分ける（既存の呼び出しと同じ扱い）
            bool showCursor = s_UIcanvasCtrl == null || !s_UIcanvasCtrl.IsGamepadActive;
            s_HomeCameraCtrl?.DisableCameraControlForGameplayUi(showCursor);

            // 全画面 UI の上にレティクルが重なるので隠す
            s_UIcanvasCtrl?.SetCrosshairSuppressed(true);

            // ⚠️ 筐体のディスプレイに映す場合は常設HUDも隠す。全画面UIだった頃は暗幕と
            //    sortingOrder が覆っていたが、World Space へ移すと HUD が画面の上に残る。
            //    全画面へ倒す経路では従来どおり覆えるので触らない。
            if (cabinet.ScreenSurface != null) s_UIcanvasCtrl?.SetGlobalUiHiddenForHouseMiniGame(true);

            try
            {
                // 配布アイコンは常設HUDの退避に乗らない（自前の Canvas）ので、ここで畳む。
                // ⚠️ s_ActiveCabinet を立てた後に呼ぶこと。表示条件が IsAnyPlaying を見ている。
                // ⚠️ try の中に置くこと。ここで例外が抜けると s_ActiveCabinet が立ったまま Close が
                //    一度も呼ばれず、下の注記にある「睨んだまま操作不能」になる。
                s_UIcanvasCtrl?.RefreshGiftHudIcon();

                // ⚠️ 画面を作る前に寄せ始めること。メニューの生成で例外が出ても Close へ落ちるので、
                //    そこで姿勢を戻すには、寄せる前の姿勢が控えられていなければならない。
                // ⚠️ ここも try の中に入れること。s_ActiveCabinet とカメラ操作の停止が既に効いている
                //    状態で例外が外へ抜けると、Close が一度も呼ばれず、筐体を睨んだまま
                //    視点操作も歩行も戻らなくなる。
                ApproachScreen(cabinet);
                BeginApproachInputBlock(cabinet);
                ShowMenu();
            }
            catch (System.Exception e)
            {
                // 画面を作れなかったのに「遊んでいる」状態で固まるのが最悪なので、必ず畳む
                Debug.LogError($"[HouseMiniGameHost] {cabinet.name} の起動に失敗しました: {e}", cabinet);
                Close();
            }
        }

        /// <summary>
        /// メニューで選ばれたゲームを、開いている筐体の画面に出す。
        /// ⚠️ カメラは動かさない（筐体を開いたときに寄せてある）。
        /// </summary>
        public static void StartGame(HouseMiniGameBase game)
        {
            if (game == null) return;

            HouseArcadeCabinet cabinet = ActiveCabinet;
            if (cabinet == null)
            {
                Debug.LogWarning($"[HouseMiniGameHost] 筐体が開いていないのに {game.name} を始めようとしました。", game);
                return;
            }

            // 二重起動（同じフレームに 2 回押された・別の経路から呼ばれた）
            if (ActiveGame != null) return;

            if (game.Cabinet != cabinet)
            {
                Debug.LogWarning(
                    $"[HouseMiniGameHost] {game.name} は開いている筐体（{cabinet.name}）のゲームではありません。", game);
                return;
            }

            DisposeMenu();

            // ⚠️ 先に立てること。OnOpened の中で IsOpen を見るゲームがある。
            s_ActiveGame = game;

            try
            {
                game.OnOpened();
                if (s_ApproachBlocking) game.SetInteractable(false);
            }
            catch (System.Exception e)
            {
                // 画面を作れなかったゲームを「出ている」ことにしない。メニューへ戻して選び直せるようにする
                Debug.LogError($"[HouseMiniGameHost] {game.name} の起動に失敗しました: {e}", game);
                ReturnToMenu();
            }
        }

        /// <summary>
        /// 出ているゲームを畳んでメニューへ戻る。ゲームが出ていなければメニューを出し直す
        /// （ハイスコアの表示も更新される）。筐体を開いていなければ何もしない。
        /// </summary>
        public static void ReturnToMenu()
        {
            HouseArcadeCabinet cabinet = ActiveCabinet;
            if (cabinet == null) return;

            HouseMiniGameBase game = ActiveGame;
            if (game != null)
            {
                // ⚠️ 先に降ろすこと。OnClosed の中から Close や ReturnToMenu が再入しても無限に潜らない。
                s_ActiveGame = null;

                try
                {
                    game.OnClosed();
                }
                catch (System.Exception e)
                {
                    Debug.LogError($"[HouseMiniGameHost] {game.name} の終了処理で例外: {e}", game);
                }

                // OnClosed の中で筐体ごと閉じられた（セッション切断など）ならメニューは出さない
                if (ActiveCabinet != cabinet) return;
            }

            // ⚠️ Open と同じく保護する。メニューを作れなかったのに筐体が「開いたまま・中身なし」で
            //    固まると、ESC 以外に抜ける手段が無い。作れないなら筐体ごと畳む。
            try
            {
                ShowMenu();
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[HouseMiniGameHost] {cabinet.name} のメニューを出せませんでした: {e}", cabinet);
                Close();
            }
        }

        /// <summary>
        /// 開いている筐体を閉じる。出ているゲームも畳み、カメラ操作とカーソルを元に戻す。
        /// </summary>
        public static void Close()
        {
            CloseActive(restoreCameraControl: true);
        }

        /// <summary>
        /// 開いている筐体があれば閉じる。タイトル復帰のように
        /// <see cref="Close"/> を通らずに画面が切り替わる経路から呼ぶ。
        /// </summary>
        /// <param name="restoreCameraControl">
        /// 歩行・視点操作とカーソルを戻すか。遷移側がカメラとカーソルを管理する経路では
        /// false を渡す（<see cref="PaintableCanvas.ExitActivePaintMode"/> と同じ考え方）。
        /// </param>
        public static void CloseActive(bool restoreCameraControl = true)
        {
            HouseArcadeCabinet cabinet = ActiveCabinet;
            HouseMiniGameBase game = ActiveGame;

            if (cabinet == null && game == null)
            {
                // 開いていないなら参照だけ落として終わる
                s_ActiveCabinet = null;
                s_ActiveGame = null;
                DisposeMenu();
                return;
            }

            // ⚠️ 先に降ろすこと。OnClosed の中から Close が再入しても無限に潜らない。
            s_ActiveCabinet = null;
            s_ActiveGame = null;
            s_ApproachBlocking = false;

            if (game != null)
            {
                try
                {
                    game.OnClosed();
                }
                catch (System.Exception e)
                {
                    // 画面の後始末で落ちても、カメラとカーソルの復帰は必ず通す
                    Debug.LogError($"[HouseMiniGameHost] {game.name} の終了処理で例外: {e}", game);
                }
            }

            DisposeMenu();

            s_UIcanvasCtrl?.SetCrosshairSuppressed(false);
            // 自分が隠したときだけ戻る（F11 で消していた場合は触らない）ので無条件に呼んでよい
            s_UIcanvasCtrl?.SetGlobalUiHiddenForHouseMiniGame(false);

            // 配布アイコンを戻す（s_ActiveCabinet は既に降りているので表示条件を通る）。
            // ⚠️ ここは表示条件が揃えばアイコンの生成まで走る。例外が出ても下のカメラと
            //    カーソルの復帰は必ず通すこと（OnClosed と同じ扱い）。
            try
            {
                s_UIcanvasCtrl?.RefreshGiftHudIcon();
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[HouseMiniGameHost] 配布アイコンの復帰で例外: {e}", cabinet);
            }

            // ⚠️ restoreCameraControl が false の経路（タイトル復帰など）でも姿勢は必ず戻す。
            //    戻さないと、遷移側がカメラを組み直すまで筐体を睨んだままになる。
            //    EnableCameraControlForGameplay はフラグとカーソルを戻すだけで
            //    カメラを置き直さないので、ここで戻さないと誰も戻さない。
            RestoreCameraPose();

            if (restoreCameraControl)
            {
                // ⚠️ この 2 行は、直後の EnableCameraControlForGameplay が効く限り上書きされる
                //    （あちらが必ず Locked / 非表示にする）。残してあるのは
                //    <see cref="s_HomeCameraCtrl"/> が途中で破棄された場合の受け皿で、
                //    そのときだけ「開く前のカーソル」を戻す唯一の経路になる。
                //    消すと、カメラ制御が消えた瞬間にカーソルが出しっぱなしで固定される。
                Cursor.lockState = s_PreviousCursorLock;
                Cursor.visible = s_PreviousCursorVisible;
                s_HomeCameraCtrl?.EnableCameraControlForGameplay();
            }

            s_UIcanvasCtrl = null;
            s_HomeCameraCtrl = null;

            if (cabinet != null)
            {
                try
                {
                    cabinet.ReleaseEvent?.Invoke();
                }
                catch (System.Exception e)
                {
                    Debug.LogError($"[HouseMiniGameHost] {cabinet.name} の ReleaseEvent で例外: {e}", cabinet);
                }
            }
        }

        /// <summary>
        /// ESC の要求。ゲームが出ていればメニューへ戻し、メニューなら筐体を閉じる。
        /// <see cref="Close"/> を直接呼ばずここを通す。
        /// </summary>
        public static void RequestExit()
        {
            if (!IsAnyPlaying) return;

            if (ActiveGame != null)
            {
                ReturnToMenu();
                return;
            }

            Close();
        }

        // ------------------------------------------------------------------
        // メニュー
        // ------------------------------------------------------------------

        /// <summary>メニューを（作り直して）出す。筐体を開いていなければ何もしない。</summary>
        private static void ShowMenu()
        {
            DisposeMenu();

            HouseArcadeCabinet cabinet = ActiveCabinet;
            if (cabinet == null) return;

            s_Menu = HouseArcadeMenuUI.Create(cabinet);
            if (s_ApproachBlocking) s_Menu?.SetInteractable(false);
        }

        private static void DisposeMenu()
        {
            if (s_Menu != null) s_Menu.Dispose();
            s_Menu = null;
        }

        /// <summary>いま画面に出ているもの（ゲームかメニュー）の操作を切り替える。</summary>
        private static void SetOccupantInteractable(bool interactable)
        {
            HouseMiniGameBase game = ActiveGame;
            if (game != null)
            {
                game.SetInteractable(interactable);
                return;
            }

            if (s_Menu != null) s_Menu.SetInteractable(interactable);
        }

        // ------------------------------------------------------------------
        // カメラ寄せ
        //
        // ⚠️ ここは <see cref="PaintableCanvas.EnterPaintMode"/> と同じ作りにしてある。
        //    面の法線と中心からカメラ姿勢を決め、実寸と画角から距離を逆算する。
        //    固定距離にすると、画面の大きさを変えたときに寄りすぎ／引きすぎになる。
        // ------------------------------------------------------------------

        /// <summary>
        /// 筐体のディスプレイの正面へカメラを寄せる。画面が無ければ何もしない。
        /// </summary>
        private static void ApproachScreen(HouseArcadeCabinet cabinet)
        {
            s_ApproachGeneration++;
            s_CameraMoved = false;
            s_Camera = null;
            s_Rig = null;

            HouseMiniGameScreen screen = cabinet.ScreenSurface;
            if (screen == null) return;
            if (s_HomeCameraCtrl == null) return;

            Camera cam = s_HomeCameraCtrl.MainCamera;
            if (cam == null) return;

            Vector3 normal = screen.Normal;
            Vector3 up = screen.Up;
            // 退化ガード（通常 up は法線と直交するため起きない）
            if (Mathf.Abs(Vector3.Dot(normal, up)) > 0.99f) up = Vector3.up;

            Quaternion camRot = Quaternion.LookRotation(-normal, up);
            float distance = ComputeViewDistance(cam, screen);
            Vector3 camPos = screen.Center + normal * distance;

            Transform camT = cam.transform;
            s_CachedCamLocalPos = camT.localPosition;
            s_CachedCamLocalRot = camT.localRotation;

            // ⚠️ 位置は「リグ（Main Camera Parent）」を動かす。子カメラの localPosition は
            //    Home_CameraMoveCtrl の浮遊アニメが管理しているので、子カメラを DOMove しても
            //    毎フレーム上書きされて効かない。回転だけは子カメラのワールド回転で与える。
            s_Camera = cam;
            s_Rig = s_HomeCameraCtrl.transform;
            s_CachedRigPos = s_Rig.position;
            if (s_Rig != camT) camT.localPosition = Vector3.zero; // 浮遊オフセットを消して正確に置く

            float seconds = Mathf.Max(0.01f, screen.ApproachSeconds);
            s_Rig.DOMove(camPos, seconds).SetEase(Ease.OutCubic).SetLink(cabinet.gameObject);
            camT.DORotateQuaternion(camRot, seconds).SetEase(Ease.OutCubic).SetLink(cabinet.gameObject);
            s_CameraMoved = true;
        }

        /// <summary>
        /// 画面が余白ぶんの余裕を持って収まるカメラ距離を、実寸・画角・アスペクト比から求める。
        /// カメラは画面の真正面に立つので、実寸の半分をそのまま画角に当てればよい。
        /// </summary>
        private static float ComputeViewDistance(Camera cam, HouseMiniGameScreen screen)
        {
            Vector2 size = screen.SizeMeters;
            // cam.fieldOfView は HorizontalFOVFitter が書き込む垂直画角
            float tanHalfV = Mathf.Max(0.0001f, Mathf.Tan(Mathf.Deg2Rad * cam.fieldOfView * 0.5f));
            float tanHalfH = tanHalfV * Mathf.Max(0.0001f, cam.aspect);
            float distance = Mathf.Max(size.y * 0.5f / tanHalfV, size.x * 0.5f / tanHalfH);
            return Mathf.Max(0.05f, distance * Mathf.Max(1f, screen.ViewMargin));
        }

        /// <summary>開く前のカメラ姿勢へ戻す。動かしていなければ何もしない。</summary>
        private static void RestoreCameraPose()
        {
            // 閉じた時点で、走っている待機は全部無効にする
            s_ApproachGeneration++;

            if (!s_CameraMoved)
            {
                s_Camera = null;
                s_Rig = null;
                return;
            }
            s_CameraMoved = false;

            if (s_Camera != null)
            {
                Transform camT = s_Camera.transform;
                camT.DOKill();
                camT.localPosition = s_CachedCamLocalPos;
                camT.localRotation = s_CachedCamLocalRot;

                if (s_Rig != null && s_Rig != camT)
                {
                    s_Rig.DOKill();
                    s_Rig.position = s_CachedRigPos;
                }
            }
            else if (s_Rig != null)
            {
                // カメラだけ破棄された場合でも、リグは元に戻しておく
                s_Rig.DOKill();
                s_Rig.position = s_CachedRigPos;
            }

            s_Camera = null;
            s_Rig = null;
        }

        /// <summary>
        /// カメラが寄り切るまでの間、画面の操作を止める。
        ///
        /// ⚠️ これが無いと、筐体を叩いた左クリックがそのままメニューの決定に化ける。
        ///    寄せていないとき（画面が未設定）は止める理由が無いので何もしない。
        /// ⚠️ <see cref="ShowMenu"/> より前に呼ぶこと。止めている最中に出た画面は
        ///    <see cref="s_ApproachBlocking"/> を見て自分で操作不可になる。
        /// </summary>
        private static void BeginApproachInputBlock(HouseArcadeCabinet cabinet)
        {
            s_ApproachBlocking = false;
            if (!s_CameraMoved) return;

            HouseMiniGameScreen screen = cabinet.ScreenSurface;
            float seconds = screen != null ? screen.ApproachSeconds : 0f;
            if (seconds <= 0f) return;

            s_ApproachBlocking = true;
            SetOccupantInteractable(false);
            UnlockAfterApproachAsync(cabinet, seconds, s_ApproachGeneration).Forget();
        }

        private static async UniTaskVoid UnlockAfterApproachAsync(
            HouseArcadeCabinet cabinet, float seconds, int generation)
        {
            bool canceled = await UniTask
                .Delay(System.TimeSpan.FromSeconds(seconds), DelayType.DeltaTime,
                       PlayerLoopTiming.Update, cabinet.GetCancellationTokenOnDestroy())
                .SuppressCancellationThrow();
            if (canceled) return;

            // ⚠️ 待っている間に閉じられている／別の筐体が開かれていることがある。
            //    破棄済みを Unity の == で弾いてから、同じ筐体であることまで確かめる。
            // ⚠️ さらに世代も見ること。同じ筐体を閉じて開き直された場合、筐体は破棄されず
            //    ActiveCabinet == cabinet も真になるので、この 2 つだけでは自分が見張っていた寄せかどうかを
            //    区別できず、2 回目の寄せが終わる前に入力を解除してしまう。
            if (generation != s_ApproachGeneration) return;

            HouseArcadeCabinet active = ActiveCabinet;
            if (active == null || active != cabinet) return;

            s_ApproachBlocking = false;
            SetOccupantInteractable(true);
        }
    }
}
