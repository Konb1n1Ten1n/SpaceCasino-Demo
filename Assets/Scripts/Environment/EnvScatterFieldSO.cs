using System;
using System.Collections.Generic;
using UnityEngine;

// 名前空間を SpaceCasino.Environment にすると、SpaceCasino 配下のコードで
// System.Environment が隠れて GetCommandLineArgs などが解決できなくなるため PlanetEnvironment とする。
namespace SpaceCasino.PlanetEnvironment
{
    /// <summary>
    /// 惑星表面へ散布した環境装飾のインスタンス情報を保持する。
    /// GameObject を作らず、EnvScatterRenderer が GPU インスタンシングで描画する。
    /// </summary>
    [CreateAssetMenu(
        fileName = "EnvScatterField",
        menuName = "SpaceCasino/Environment/Env Scatter Field")]
    public sealed class EnvScatterFieldSO : ScriptableObject
    {
        /// <summary>散布した1個ぶんの姿勢。Matrix4x4 より軽く、インスペクタでも読める。</summary>
        [Serializable]
        public struct Instance
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public float Scale;
        }

        /// <summary>同じメッシュを共有するインスタンスのまとまり。</summary>
        [Serializable]
        public sealed class Group
        {
            [Tooltip("元になったプレハブ名（例: SM_Plant_Ground_A）。デバッグ表示用。")]
            public string SourceName;

            public Mesh Mesh;

            [Tooltip("サブメッシュ数と同じ長さ。要素順がサブメッシュ番号に対応する。")]
            public Material[] Materials;

            [Tooltip("影を落とすか。低い草は false にしてシャドウパスの負荷を避ける。")]
            public bool CastShadows;

            public List<Instance> Instances = new List<Instance>();
        }

        [Tooltip("このフィールドが属する惑星の中心（ワールド座標）。描画の worldBounds に使う。")]
        [SerializeField] private Vector3 m_Center = new Vector3(250f, 0f, 0f);

        [Tooltip("描画の worldBounds に使う半径。惑星半径＋余裕を取ること。")]
        [SerializeField] private float m_BoundsRadius = 130f;

        [SerializeField] private List<Group> m_Groups = new List<Group>();

        public Vector3 Center => m_Center;

        public float BoundsRadius => m_BoundsRadius;

        public IReadOnlyList<Group> Groups => m_Groups;

        /// <summary>インスタンスの総数を返す（デバッグ・検証用）。</summary>
        public int TotalInstanceCount
        {
            get
            {
                int total = 0;
                for (int i = 0; i < m_Groups.Count; i++)
                {
                    if (m_Groups[i] != null && m_Groups[i].Instances != null)
                    {
                        total += m_Groups[i].Instances.Count;
                    }
                }

                return total;
            }
        }

        /// <summary>
        /// ランタイムに中身を差し替える。ホーム惑星のように地形が手続き生成される惑星では、
        /// 散布位置を起動時に計算するためディスク上のアセットではなく
        /// ScriptableObject.CreateInstance で作った一時インスタンスに対して呼ぶこと。
        /// ディスク上のアセットに対して呼ぶとプロジェクトのデータが壊れる。
        /// </summary>
        public void RuntimeSetContent(Vector3 center, float boundsRadius, List<Group> groups)
        {
            m_Center = center;
            m_BoundsRadius = boundsRadius;
            m_Groups = groups ?? new List<Group>();
        }

#if UNITY_EDITOR
        /// <summary>エディタツールから中身を差し替える。</summary>
        public void EditorSetContent(
            Vector3 center, float boundsRadius, List<Group> groups)
        {
            m_Center = center;
            m_BoundsRadius = boundsRadius;
            m_Groups = groups ?? new List<Group>();
        }

        /// <summary>エディタツールからグループを1つ足す（既存は保持する）。</summary>
        public void EditorAddGroup(Group group)
        {
            if (group == null)
            {
                return;
            }

            m_Groups.Add(group);
        }

        /// <summary>エディタツールから指定した名前のグループを取り除く。</summary>
        public void EditorRemoveGroups(Predicate<Group> match)
        {
            if (match == null)
            {
                return;
            }

            m_Groups.RemoveAll(match);
        }
#endif
    }
}
