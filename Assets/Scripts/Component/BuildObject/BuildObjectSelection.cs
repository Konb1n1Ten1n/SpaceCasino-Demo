using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 「カーソル下の建築オブジェクトはどれか」を決める共通処理。
///
/// ⚠️ 右クリック選択（UIcanvasCtrl）・デバッグパネルの計測・判定ボックスの可視化は、
///    必ずここを通すこと。別々に書くと可視化が「実際に選ばれる物」を説明できなくなる。
///
/// ⚠️ Physics.Raycast にレイヤー16マスクだけを渡すと、惑星（Layer 0）がマスクに入らないため
///    レイが惑星を貫通し、裏側 100m 超の設置物まで拾ってしまう（実測: 画面441点中12点）。
///    さらに QueryTriggerInteraction.Collide なので NPC 接近用の巨大トリガー（実測 3.56m）にも当たり、
///    手前の小さい設置物が選べなくなる。そこでコライダーには頼らず、
///      ① 惑星地表より奥のヒットを捨てる
///      ② 選択用ボックス（OBB）をレイが実際に貫いているか
///    の2条件で絞り込む。
/// </summary>
public static class BuildObjectSelection
{
    /// <summary>地表ヒットより奥を捨てるときの余裕（m）。地面に少し沈んだ設置物のため。</summary>
    public const float TerrainTolerance = 0.5f;

    /// <summary>
    /// 入射距離がこの差以内なら「手前」ではなく「小さい方」を選ぶ（m）。
    /// 重なった物のうち、より具体的に指している方（＝小さい方）を採るための遊び。
    /// 大きくしすぎると、奥に隠れている小物が手前の大きい物を差し置いて選ばれる。
    /// </summary>
    public const float DepthTieTolerance = 0.5f;

    /// <summary>選択判定のヒット1件。</summary>
    public struct Hit
    {
        /// <summary>ヒットした設置物のルート。</summary>
        public GameObject Object;
        /// <summary>実際に貫かれた選択用ボックス。</summary>
        public PlacementJudgeWorldBox Box;
        /// <summary>レイ原点からボックスへの入射距離（原点がボックス内なら 0）。</summary>
        public float Distance;
        /// <summary>ボックスの大きさ（対角長の2乗）。同じ奥行きなら小さい方を優先する。</summary>
        public float SizeSqr;
    }

    // 呼び出しは右クリック時か 10Hz のデバッグ計測なので、バッファは使い回す
    static readonly List<GameObject> s_Candidates = new List<GameObject>();
    static readonly List<PlacementJudgeWorldBox> s_Boxes = new List<PlacementJudgeWorldBox>();
    static readonly List<Hit> s_Hits = new List<Hit>();

    /// <summary>
    /// ドメインリロード無効設定だと static がプレイ跨ぎで残るため、起動時に捨てる。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetBuffers()
    {
        s_Candidates.Clear();
        s_Boxes.Clear();
        s_Hits.Clear();
    }

    /// <summary>
    /// レイの下にある設置物を1つ決める。
    /// </summary>
    /// <param name="terrainLayerMask">遮蔽判定に使う惑星地表のレイヤーマスク。</param>
    /// <param name="excludeRoot1">配置中プレビューなど、選択対象から外す階層（null 可）。</param>
    /// <param name="excludeRoot2">移動中の設置物など、選択対象から外す階層（null 可）。</param>
    /// <param name="lateralTolerance">
    /// レイの軸からこの距離より外れた設置物を、ボックスを作る前に捨てる（m）。0 以下なら間引かない。
    /// ⚠️ 10Hz 以上で呼ぶ場合は必ず正の値を渡すこと。GetSelectionWorldBoxes は
    ///    BuildObjectCtrl 側でボックスを恒久キャッシュするため、全設置物（草だけで数千個）へ
    ///    毎回撃つと重いうえ、コライダーが切れている瞬間の形を焼き付けてしまう恐れがある。
    /// </param>
    public static bool TryResolve(PlanetCtrl planetCtrl, Ray ray, int terrainLayerMask,
        Transform excludeRoot1, Transform excludeRoot2, float lateralTolerance, out Hit best)
    {
        best = default;
        if (planetCtrl == null) return false;
        var activityArea = SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetActivityArea.ForPlanet(planetCtrl);

        // 惑星地表より奥は画面に映っていないので選択させない
        float maxDistance = float.MaxValue;
        if (Physics.Raycast(ray, out RaycastHit terrainHit, Mathf.Infinity, terrainLayerMask, QueryTriggerInteraction.Ignore))
            maxDistance = terrainHit.distance + TerrainTolerance;

        planetCtrl.CollectPlacedObjects(s_Candidates);
        s_Hits.Clear();

        for (int i = 0; i < s_Candidates.Count; i++)
        {
            GameObject candidate = s_Candidates[i];
            if (candidate == null) continue;

            // 配置中／移動中のオブジェクト自身は選択対象にしない
            if (excludeRoot1 != null && candidate.transform.IsChildOf(excludeRoot1)) continue;
            if (excludeRoot2 != null && candidate.transform.IsChildOf(excludeRoot2)) continue;

            if (lateralTolerance > 0f && !IsNearRay(ray, candidate.transform.position, maxDistance, lateralTolerance))
                continue;

            if (!candidate.TryGetComponent<BuildObjectCtrl>(out BuildObjectCtrl buildObjectCtrl)) continue;

            s_Boxes.Clear();
            if (buildObjectCtrl.GetSelectionWorldBoxes(s_Boxes) == 0) continue;

            for (int b = 0; b < s_Boxes.Count; b++)
            {
                PlacementJudgeWorldBox box = s_Boxes[b];
                if (!BuildObjectCtrl.RayIntersectsBox(ray, box, out float distance)) continue;
                if (distance > maxDistance) continue;
                if (activityArea != null && !activityArea.CanPlace(candidate)) break;

                s_Hits.Add(new Hit
                {
                    Object = candidate,
                    Box = box,
                    Distance = distance,
                    SizeSqr = box.HalfExtents.sqrMagnitude,
                });
            }
        }

        if (s_Hits.Count == 0) return false;

        // 1. まず最短の入射距離を求める
        float nearest = float.MaxValue;
        for (int i = 0; i < s_Hits.Count; i++)
        {
            if (s_Hits[i].Distance < nearest)
                nearest = s_Hits[i].Distance;
        }

        // 2. 最短からの差が遊びの内に収まるヒットのうち、最も小さいボックスを採る。
        //    奥行きだけで決めると、巨大な物のボックスが手前へ張り出して小物を食ってしまう。
        bool found = false;
        for (int i = 0; i < s_Hits.Count; i++)
        {
            Hit hit = s_Hits[i];
            if (hit.Distance > nearest + DepthTieTolerance) continue;

            if (!found ||
                hit.SizeSqr < best.SizeSqr ||
                (Mathf.Approximately(hit.SizeSqr, best.SizeSqr) && hit.Distance < best.Distance))
            {
                best = hit;
                found = true;
            }
        }

        return found;
    }

    /// <summary>
    /// 設置物のピボットがレイの軸の近くにあるかどうかの粗い足切り。
    /// ⚠️ 比較に使うのはピボット（接地点）だが、判定ボックスはそこから大きく離れた位置にある。
    ///    ピボットからボックス最遠点までのワールド距離は実データで Drum 8.62m / 鳥居の梁 7.10m /
    ///    街灯の笠 5.12m。狙った物が落ちないよう、その最大値より十分大きい許容量を渡すこと。
    ///    手前側にも同じ余裕が要る。鳥居をくぐって梁を見上げる場合のように、
    ///    ボックスには当たるのにピボットがレイ原点より後ろに来ることがある。
    /// </summary>
    static bool IsNearRay(Ray ray, Vector3 position, float maxDistance, float lateralTolerance)
    {
        Vector3 toCandidate = position - ray.origin;
        float along = Vector3.Dot(toCandidate, ray.direction);

        if (along < -lateralTolerance) return false;
        if (maxDistance < float.MaxValue && along > maxDistance + lateralTolerance) return false;

        return Vector3.SqrMagnitude(toCandidate - (ray.direction * along)) <= lateralTolerance * lateralTolerance;
    }
}
