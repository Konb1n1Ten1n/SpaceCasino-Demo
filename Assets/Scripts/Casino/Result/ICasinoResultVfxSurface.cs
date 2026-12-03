namespace SpaceCasino.Casino.Result
{
    /// <summary>
    /// リザルトVFXの RenderTexture を画面に出すための表示面。
    /// UGUI（RawImage）と ModelCamera 世界（クアッド）の差を吸収する。
    /// </summary>
    public interface ICasinoResultVfxSurface
    {
        /// <summary>表示面が使用可能かどうか。参照未設定なら false を返す。</summary>
        bool IsValid { get; }

        /// <summary>表示面に RenderTexture を割り当てる。</summary>
        void Bind(UnityEngine.RenderTexture renderTexture);

        /// <summary>表示面の不透明度を設定する。0 で完全に見えなくなること。</summary>
        void SetAlpha(float alpha);

        /// <summary>表示面の表示・非表示を切り替える。</summary>
        void SetVisible(bool visible);
    }
}
