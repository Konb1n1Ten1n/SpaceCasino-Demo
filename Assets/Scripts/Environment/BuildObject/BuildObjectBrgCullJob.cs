using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace SpaceCasino.PlanetEnvironment
{
    /// <summary>ジョブで使う連続レンジ。</summary>
    internal struct BuildObjectBrgRange
    {
        public int Start;
        public int Count;
    }

    /// <summary>エントリ（プレハブ種別）ごとのジョブ用パラメータ。</summary>
    internal struct BuildObjectBrgEntryParam
    {
        /// <summary>平坦化した個体配列上の先頭。</summary>
        public int ObjectStart;

        public int ObjectCount;

        /// <summary>LOD 段数。</summary>
        public int LevelCount;

        /// <summary>BuildObjectBrgCatalog.LodMode の値。</summary>
        public int LodMode;

        /// <summary>LevelFactors 上のレンジ（Explicit のときだけ使う）。</summary>
        public int FactorStart;
        public int FactorCount;

        public float BoundingRadius;

        /// <summary>ルート原点基準の高さ（スケール適用前）。地平線由来の消滅距離に使う。</summary>
        public float BoundingHeight;

        /// <summary>MeshLod / Single の打ち切り距離。0 以下なら打ち切らない。</summary>
        public float CullDistance;
    }

    /// <summary>1個体のカリング結果。</summary>
    internal struct BuildObjectBrgVisibility
    {
        public int SplitMask;

        /// <summary>主に描く段。-1 なら描かない。</summary>
        public int LevelA;
        public int FadeA;

        /// <summary>クロスフェードの相手段。-1 なら無し。</summary>
        public int LevelB;
        public int FadeB;
    }

    /// <summary>
    /// 個体ごとに「視錐台のどのスプリットに入るか」と「どの LOD 段をどのフェード値で描くか」を決めるジョブ。
    /// 個体単位の並列なので書き込み衝突は起きない。
    /// </summary>
    [BurstCompile]
    internal struct BuildObjectBrgCullJob : IJobParallelFor
    {
        /// <summary>1エントリが持てる LOD 段数の上限。</summary>
        public const int MaxLodLevels = 8;

        /// <summary>完全表示のフェード値。0 にすると全クリップされるので使わないこと。</summary>
        public const int FullyVisibleFade = 127;

        // ⚠️ 属性は必ず完全修飾すること。
        // このプロジェクトは Assets/Scripts/Utility/ReadOnlyAttribute.cs で
        // **グローバル名前空間に** PropertyAttribute 派生の ReadOnlyAttribute を宣言している。
        // 素の [ReadOnly] と書くとグローバル側が優先され、NativeArray が ReadWrite 扱いになり、
        // IJobParallelFor の添字制限に引っかかって Editor で IndexOutOfRangeException になる。
        // コンパイルは通るので気付きにくい。
        [Unity.Collections.ReadOnly] public NativeArray<float3> Positions;
        [Unity.Collections.ReadOnly] public NativeArray<float> Scales;

        /// <summary>個体 → エントリ番号。</summary>
        [Unity.Collections.ReadOnly] public NativeArray<int> ObjectEntry;

        [Unity.Collections.ReadOnly] public NativeArray<BuildObjectBrgEntryParam> Entries;

        /// <summary>Explicit モードの段境界係数（= LODGroup.size / しきい値）。</summary>
        [Unity.Collections.ReadOnly] public NativeArray<float> LevelFactors;

        /// <summary>視錐台平面。xyz = 法線、w = 距離。</summary>
        [Unity.Collections.ReadOnly] public NativeArray<float4> Planes;

        /// <summary>スプリットごとの平面レンジ。Camera ビューなら1本、影なら分割数ぶん。</summary>
        [Unity.Collections.ReadOnly] public NativeArray<BuildObjectBrgRange> SplitPlanes;

        [Unity.Collections.WriteOnly] public NativeArray<BuildObjectBrgVisibility> Result;

        public float3 CameraPosition;

        /// <summary>lodBias ÷ (2 × tan(FOV/2))。Explicit の境界距離に掛ける。</summary>
        public float LodDistanceScale;

        /// <summary>MeshLod モードで段を落とし始める距離（m）。</summary>
        public float MeshLodStartDistance;

        /// <summary>MeshLod モードで1段落とすごとの距離（m）。</summary>
        public float MeshLodStepDistance;

        /// <summary>段境界の手前でクロスフェードする幅（m）。0 でパツン切替。</summary>
        public float LodTransitionWidth;

        /// <summary>惑星半径（m）。0 以下なら地平線間引きを行わない。</summary>
        public float PlanetRadius;

        /// <summary>カメラの地表からの高さ（m）。負にはしない。</summary>
        public float CameraHeight;

        /// <summary>地平線距離に掛ける余裕。1 より大きいと遠くまで描く。</summary>
        public float HorizonMargin;

        /// <summary>消滅距離のクランプ範囲（m）。</summary>
        public float MinDeathDistance;
        public float MaxDeathDistance;

        /// <summary>間引き4帯の比率（0〜1）。ThinBand0 &lt; ThinBand1 &lt; ThinBand2 &lt; 1。</summary>
        public float ThinBand0;
        public float ThinBand1;
        public float ThinBand2;
        public int ThinSparseStride;

        /// <summary>
        /// 添字ベースの帯間引きを掛ける高さの上限（m）。これ以上の高さの設置物は帯を使わず、
        /// 地平線由来の消滅距離だけで消す（置いた木や建物が手前で半減しないようにするため）。
        /// </summary>
        public float ThinSmallHeight;

        /// <summary>消える手前でディザフェードする幅（m）。</summary>
        public float ThinFadeWidth;

        /// <summary>
        /// 遠景ビュー（タイトル・概観）か。true なら打ち切りを一切行わない。
        /// 段そのものは通常どおり距離で決めるが、使う距離パラメータは
        /// BuildObjectBrgRenderer 側でプロファイルの値に差し替えられている。
        /// </summary>
        public bool IsFarView;

        /// <summary>遠景モードで小物だけを一律間引く間隔。1 なら間引かない。</summary>
        public int FarStride;

        /// <summary>遠景モードで FarStride の対象にする高さの上限（m）。これより高い物は間引かない。</summary>
        public float FarSmallHeight;

        public void Execute(int index)
        {
            BuildObjectBrgVisibility result = default;
            result.SplitMask = 0;
            result.LevelA = -1;
            result.FadeA = FullyVisibleFade;
            result.LevelB = -1;
            result.FadeB = FullyVisibleFade;

            BuildObjectBrgEntryParam entry = Entries[ObjectEntry[index]];
            float3 position = Positions[index];
            float scale = Scales[index];
            float radius = entry.BoundingRadius * scale;

            // スプリットごとに外接球を視錐台判定してビットを立てる
            int mask = 0;
            for (int s = 0; s < SplitPlanes.Length; s++)
            {
                BuildObjectBrgRange planeRange = SplitPlanes[s];
                bool inside = true;
                for (int p = 0; p < planeRange.Count; p++)
                {
                    float4 plane = Planes[planeRange.Start + p];
                    float distance = math.dot(plane.xyz, position) + plane.w;
                    if (distance + radius < 0f)
                    {
                        inside = false;
                        break;
                    }
                }

                if (inside)
                {
                    mask |= 1 << s;
                }
            }

            if (mask == 0)
            {
                Result[index] = result;
                return;
            }

            float cameraDistance = math.distance(position, CameraPosition);
            int levelCount = math.clamp(entry.LevelCount, 1, MaxLodLevels);

            // ── 遠景ビュー（タイトル・概観）──
            // 惑星から十分離れた俯瞰・周回視点。打ち切りを一切行わない。
            // ⚠️ ここで ResolveExplicit / ResolveMeshLod をそのまま呼んではいけない。
            //    どちらも最終段の境界や打ち切り距離を超えると level = -1 を返すので、
            //    「惑星外から建築物が丸ごと消える」現象が戻ってしまう。
            //    段の選び方は同じで、打ち切りだけを外した ResolveFarView を使う。
            if (IsFarView)
            {
                // 小物（高さ FarSmallHeight 未満）だけ一律に間引く
                if (FarStride > 1
                    && (entry.BoundingHeight * scale) < FarSmallHeight
                    && (index % FarStride) != 0)
                {
                    Result[index] = result;
                    return;
                }

                ResolveFarView(entry, cameraDistance, scale, levelCount, ref result);
                result.SplitMask = mask;
                Result[index] = result;
                return;
            }

            // ── 通常モード ──
            // まず地平線由来の消滅距離で間引く。残ったものだけ従来の段決定へ回す。
            if (IsThinnedOut(index, entry, scale, cameraDistance, out int thinFade))
            {
                Result[index] = result;
                return;
            }

            if (entry.LodMode == 0)
            {
                ResolveExplicit(entry, cameraDistance, scale, levelCount, ref result);
            }
            else if (entry.LodMode == 1)
            {
                ResolveMeshLod(entry, cameraDistance, levelCount, ref result);
            }
            else
            {
                ResolveSingle(entry, cameraDistance, ref result);
            }

            if (result.LevelA >= 0)
            {
                // 間引きフェードの最中は LOD クロスフェードを行わない。
                // 両方を同時に掛けると、消えかけの個体が次段のぶんだけ濃く出てしまうため。
                if (thinFade < FullyVisibleFade)
                {
                    result.LevelB = -1;
                    result.FadeB = FullyVisibleFade;
                    result.FadeA = math.clamp(math.min(result.FadeA, thinFade), 1, FullyVisibleFade);
                }

                result.SplitMask = mask;
            }

            Result[index] = result;
        }

        /// <summary>
        /// 惑星の曲率から「地平線に隠れる距離」を求め、その手前を添字ベースの4帯で間引く。
        ///
        ///   horizonEye = sqrt((R + camH)² − R²)
        ///   horizonObj = sqrt((R + objH)² − R²)
        ///   death      = (horizonEye + horizonObj) × HorizonMargin
        ///
        /// カメラが上昇すると horizonEye が伸びるので、俯瞰へ向かうほど自動的に描画範囲が広がる。
        /// </summary>
        /// <returns>間引きで消す個体なら true。</returns>
        private bool IsThinnedOut(
            int index, BuildObjectBrgEntryParam entry, float scale, float cameraDistance, out int fade)
        {
            fade = FullyVisibleFade;
            if (PlanetRadius <= 0f)
            {
                return false;
            }

            float camH = math.max(0f, CameraHeight);
            float objH = math.max(0.01f, entry.BoundingHeight * scale);
            float horizonEye = math.sqrt(math.max(0f,
                ((PlanetRadius + camH) * (PlanetRadius + camH)) - (PlanetRadius * PlanetRadius)));
            float horizonObj = math.sqrt(math.max(0f,
                ((PlanetRadius + objH) * (PlanetRadius + objH)) - (PlanetRadius * PlanetRadius)));
            float death = math.clamp((horizonEye + horizonObj) * HorizonMargin,
                                     MinDeathDistance, MaxDeathDistance);

            // 添字ごとの「消える距離」。EnvScatterRenderer.ResolveThinned と同じ4帯。
            //   i が奇数        → ThinBand0 で消える
            //   i%2==0, i%4!=0  → ThinBand1 で消える
            //   i%4==0, i%S!=0  → ThinBand2 で消える
            //   i%S==0          → death そのもので消える
            //
            // ⚠️ 帯を掛けるのは草・小物（高さ ThinSmallHeight 未満）だけに限ること。
            //    木や街灯のような大きい設置物にも掛けると、地平線のはるか手前で半数が消えて
            //    「置いた建築物が勝手に消える」不具合として扱われる。
            //    大きい物は帯を使わず、地平線由来の death そのもの（＝惑星の丸みに隠れる距離）で消す。
            float band = 1f;
            if (objH < ThinSmallHeight)
            {
                if ((index & 1) != 0)
                {
                    band = ThinBand0;
                }
                else if ((index & 3) != 0)
                {
                    band = ThinBand1;
                }
                else if (ThinSparseStride > 1 && (index % ThinSparseStride) != 0)
                {
                    band = ThinBand2;
                }
            }

            float deathForThis = death * band;
            if (cameraDistance >= deathForThis)
            {
                return true;
            }

            if (ThinFadeWidth > 0f)
            {
                float fadeStart = deathForThis - ThinFadeWidth;
                if (cameraDistance > fadeStart)
                {
                    float t = math.saturate((cameraDistance - fadeStart) / ThinFadeWidth);
                    fade = math.clamp((int)math.round((1f - t) * FullyVisibleFade), 1, FullyVisibleFade);
                }
            }

            return false;
        }

        /// <summary>
        /// LODGroup 由来の段。Unity の LODGroup と同じ画面占有率の式を距離に直して使う。
        ///   relativeHeight = size / (distance × 2 × tan(fov/2))
        ///   → 境界距離 = (size / しきい値) × lodBias / (2 × tan(fov/2))
        /// 最終段の境界より遠ければ LODGroup と同じく打ち切る。
        /// </summary>
        private void ResolveExplicit(
            BuildObjectBrgEntryParam entry, float distance, float scale, int levelCount,
            ref BuildObjectBrgVisibility result)
        {
            int level = -1;
            float boundary = 0f;
            for (int i = 0; i < entry.FactorCount && i < levelCount; i++)
            {
                float factor = LevelFactors[entry.FactorStart + i];
                if (factor <= 0f)
                {
                    level = i;
                    boundary = 0f;
                    break;
                }

                boundary = factor * scale * LodDistanceScale;
                if (distance < boundary)
                {
                    level = i;
                    break;
                }
            }

            if (level < 0)
            {
                return;
            }

            result.LevelA = level;

            if (boundary <= 0f || level >= levelCount - 1 || LodTransitionWidth <= 0f)
            {
                return;
            }

            ApplyCrossFade(distance, boundary, level, ref result);
        }

        /// <summary>
        /// 遠景ビューの段。通常と同じ式で距離から段を選ぶが、打ち切りは一切行わない。
        /// 最終段の境界より遠くても、打ち切り距離より遠くても、最下段で描き続ける。
        /// </summary>
        private void ResolveFarView(
            BuildObjectBrgEntryParam entry, float distance, float scale, int levelCount,
            ref BuildObjectBrgVisibility result)
        {
            int level;
            float boundary = 0f;

            if (entry.LodMode == 0)
            {
                // LODGroup 由来。最終段の境界を超えたら最下段のまま据え置く。
                level = levelCount - 1;
                for (int i = 0; i < entry.FactorCount && i < levelCount; i++)
                {
                    float factor = LevelFactors[entry.FactorStart + i];
                    if (factor <= 0f)
                    {
                        level = i;
                        boundary = 0f;
                        break;
                    }

                    boundary = factor * scale * LodDistanceScale;
                    if (distance < boundary)
                    {
                        level = i;
                        break;
                    }
                }
            }
            else if (entry.LodMode == 1)
            {
                float step = math.max(0.01f, MeshLodStepDistance);
                level = math.clamp(
                    (int)math.floor((distance - MeshLodStartDistance) / step), 0, levelCount - 1);
                boundary = MeshLodStartDistance + ((level + 1) * step);
            }
            else
            {
                level = 0;
                boundary = 0f;
            }

            result.LevelA = level;

            if (boundary <= 0f || level >= levelCount - 1 || LodTransitionWidth <= 0f)
            {
                return;
            }

            ApplyCrossFade(distance, boundary, level, ref result);
        }

        /// <summary>メッシュ自身の Mesh LOD。距離で段を選び、境界でクロスフェードする。</summary>
        private void ResolveMeshLod(
            BuildObjectBrgEntryParam entry, float distance, int levelCount,
            ref BuildObjectBrgVisibility result)
        {
            if (entry.CullDistance > 0f && distance >= entry.CullDistance)
            {
                return;
            }

            float step = math.max(0.01f, MeshLodStepDistance);
            int level = math.clamp(
                (int)math.floor((distance - MeshLodStartDistance) / step), 0, levelCount - 1);
            result.LevelA = level;

            if (level >= levelCount - 1 || LodTransitionWidth <= 0f)
            {
                return;
            }

            float boundary = MeshLodStartDistance + ((level + 1) * step);
            ApplyCrossFade(distance, boundary, level, ref result);
        }

        /// <summary>段が無いもの。打ち切り距離の手前でディザフェードアウトさせる。</summary>
        private void ResolveSingle(
            BuildObjectBrgEntryParam entry, float distance, ref BuildObjectBrgVisibility result)
        {
            if (entry.CullDistance > 0f && distance >= entry.CullDistance)
            {
                return;
            }

            result.LevelA = 0;

            if (entry.CullDistance <= 0f || LodTransitionWidth <= 0f)
            {
                return;
            }

            float fadeStart = entry.CullDistance - LodTransitionWidth;
            if (distance <= fadeStart)
            {
                return;
            }

            float t = math.saturate((distance - fadeStart) / LodTransitionWidth);
            result.FadeA = math.clamp(
                (int)math.round((1f - t) * FullyVisibleFade), 1, FullyVisibleFade);
        }

        /// <summary>
        /// 段境界の手前 LodTransitionWidth の区間で、同じ個体を LOD_n と LOD_n+1 の
        /// 両方へ逆符号のディザ値で出す。
        /// </summary>
        private void ApplyCrossFade(
            float distance, float boundary, int level, ref BuildObjectBrgVisibility result)
        {
            float toBoundary = boundary - distance;
            if (toBoundary >= LodTransitionWidth)
            {
                return;
            }

            float t = math.saturate(1f - (toBoundary / LodTransitionWidth));
            int magnitude = math.clamp(
                (int)math.round((1f - t) * FullyVisibleFade), 1, FullyVisibleFade);

            // 上限のままなら次段は1画素も残らないので出さない
            if (magnitude >= FullyVisibleFade)
            {
                return;
            }

            result.FadeA = magnitude;
            result.LevelB = level + 1;
            result.FadeB = -magnitude;
        }
    }

    /// <summary>
    /// (グループ × スプリット) ごとに、可視インスタンスの添字列を詰めるジョブ。
    ///
    /// グループ = (エントリのパーツ, 段) の組。出力先は組ごとに固定レンジなので衝突しない。
    /// </summary>
    [BurstCompile]
    internal struct BuildObjectBrgEmitJob : IJobParallelFor
    {
        [Unity.Collections.ReadOnly] public NativeArray<BuildObjectBrgVisibility> Visibility;
        [Unity.Collections.ReadOnly] public NativeArray<BuildObjectBrgEntryParam> Entries;

        /// <summary>グループ → エントリ番号。</summary>
        [Unity.Collections.ReadOnly] public NativeArray<int> GroupEntry;

        /// <summary>グループ → 対応する LOD 段。</summary>
        [Unity.Collections.ReadOnly] public NativeArray<int> GroupLevel;

        /// <summary>グループ → 行列スロットの先頭。</summary>
        [Unity.Collections.ReadOnly] public NativeArray<int> GroupSlotBase;

        /// <summary>グループ → 可視添字配列上の先頭（スプリット0のとき）。</summary>
        [Unity.Collections.ReadOnly] public NativeArray<int> GroupVisibleBase;

        [NativeDisableParallelForRestriction] public NativeArray<int> VisibleInstances;

        [Unity.Collections.WriteOnly] public NativeArray<int> GroupSplitCounts;

        /// <summary>スプリット1枚ぶんの可視添字配列の長さ。</summary>
        public int VisibleStride;

        public int SplitCount;

        public void Execute(int index)
        {
            int group = index / SplitCount;
            int split = index - (group * SplitCount);

            BuildObjectBrgEntryParam entry = Entries[GroupEntry[group]];
            int level = GroupLevel[group];
            int slotBase = GroupSlotBase[group];
            int write = (split * VisibleStride) + GroupVisibleBase[group];
            int splitBit = 1 << split;
            int count = 0;

            for (int k = 0; k < entry.ObjectCount; k++)
            {
                BuildObjectBrgVisibility v = Visibility[entry.ObjectStart + k];
                if ((v.SplitMask & splitBit) == 0)
                {
                    continue;
                }

                int fade;
                if (v.LevelA == level)
                {
                    fade = v.FadeA;
                }
                else if (v.LevelB == level)
                {
                    fade = v.FadeB;
                }
                else
                {
                    continue;
                }

                // 下位24bitが行列スロット添字、上位8bitが符号付きフェード係数。
                // 負の値は算術シフトで復元されるので、そのまま左シフトしてよい。
                VisibleInstances[write + count] = (fade << 24) | ((slotBase + k) & 0x00FFFFFF);
                count++;
            }

            GroupSplitCounts[index] = count;
        }
    }
}
