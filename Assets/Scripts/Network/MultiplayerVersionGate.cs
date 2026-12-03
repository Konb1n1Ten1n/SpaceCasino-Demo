using System;
using SpaceCasino.Notice;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>
    /// マルチプレイのバージョン判定を1箇所に集める。
    ///
    /// 配信された最新バージョン（<see cref="GameNoticeService"/>）が分かっているときは
    /// 「どちらが古いのか」まで見て文言を出し分ける。分からないときは従来どおり、
    /// ホストと自分のバージョンが一致するかどうかだけで判定する。
    /// </summary>
    public static class MultiplayerVersionGate
    {
        // 旧クライアントも GameVersion の比較で互換性のないロビーを拒否できる。
        const string LobbyProtocolSuffix = "+scwire1";

        public static string LobbyVersion => Application.version + LobbyProtocolSuffix;

        public const string MSG_HOST_OUTDATED = "ホストのゲームバージョンが古いので参加できません。";
        public const string MSG_SELF_OUTDATED = "ゲームバージョンが古いので参加できません。";
        public const string MSG_BOTH_OUTDATED = "ホストとあなたのゲームバージョンが古いので参加できません。";
        public const string MSG_VERSION_MISMATCH = "ホストとゲームバージョンが一致しません。双方とも最新版へ更新してください。";
        public const string MSG_HOST_BLOCKED = "ゲームバージョンが古いので、マルチプレイのホストはできません。最新版へ更新してください。";

        /// <summary>このビルドが古いためホストを禁止するか。最新バージョンが不明なら禁止しない。</summary>
        public static bool IsHostBlocked => GameNoticeService.IsUpdateAvailable;

        /// <summary>
        /// ホストを開始してよいか。開始できないときは理由の文言、開始してよいときは null を返す。
        /// </summary>
        public static string EvaluateHost() => IsHostBlocked ? MSG_HOST_BLOCKED : null;

        /// <summary>
        /// ロビーに載っているホストのバージョンを見て、参加してよいかを判定する。
        /// 参加できないときは理由の文言、参加してよいときは null を返す。
        /// </summary>
        /// <param name="hostVersion">ロビーメタデータの GameVersion（空文字もありうる）</param>
        public static string EvaluateJoin(string hostVersion)
        {
            if (hostVersion == null || !hostVersion.EndsWith(LobbyProtocolSuffix, StringComparison.Ordinal))
                return MSG_VERSION_MISMATCH;

            hostVersion = hostVersion.Substring(0, hostVersion.Length - LobbyProtocolSuffix.Length);
            string selfVersion = Application.version;

            if (GameNoticeService.IsLatestKnown)
            {
                bool hostOutdated = GameNoticeService.IsVersionOutdated(hostVersion);
                bool selfOutdated = GameNoticeService.IsVersionOutdated(selfVersion);

                // 双方が古いときは、たまたま同じ古いバージョン同士でも参加させない
                if (hostOutdated && selfOutdated) return MSG_BOTH_OUTDATED;
                if (hostOutdated) return MSG_HOST_OUTDATED;
                if (selfOutdated) return MSG_SELF_OUTDATED;
            }

            // バージョンを名乗らないロビーは、ここまで来たら（＝最新が不明なら）必ず拒否する。
            // ⚠️ CompareVersion に渡してはいけない。"" と "0.0.0" は「余りが全部ゼロ」の規則で
            //    同値になるため、バージョン情報を持たない異常なロビーを通してしまう。
            if (string.IsNullOrWhiteSpace(hostVersion)) return MSG_VERSION_MISMATCH;

            // 双方とも最新（または最新が不明）でバージョンが食い違う場合。
            // 配信の反映待ちなどでどちらかが最新より新しいときもここに来る。
            //
            // ⚠️ 文字列の完全一致で見ないこと。"v0.7.5" と "0.7.5"、"0.7.5" と "0.7.5.0" は
            //    同じ版なのに弾かれる。古い・新しいの判定と同じ物差し（CompareVersion）で揃える。
            return GameNoticeService.CompareVersion(hostVersion, selfVersion) == 0
                ? null
                : MSG_VERSION_MISMATCH;
        }
    }
}
