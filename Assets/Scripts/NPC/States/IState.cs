namespace SpaceCasino.NPC
{
    /// <summary>
    /// NPCステートパターンの基底インターフェース
    /// </summary>
    public interface IState
    {
        /// <summary>ステート開始時に一度だけ呼ばれる</summary>
        void Enter();

        /// <summary>毎フレーム呼ばれる更新処理（MonoBehaviour.Update に相当）</summary>
        void Tick();

        /// <summary>物理フレームごとに呼ばれる更新処理（MonoBehaviour.FixedUpdate に相当）</summary>
        void FixedTick();

        /// <summary>ステート終了時に一度だけ呼ばれる</summary>
        void Exit();
    }
}
