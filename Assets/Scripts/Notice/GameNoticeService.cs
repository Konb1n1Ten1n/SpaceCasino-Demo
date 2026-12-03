using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.Feedback;
using TextImport;
using UnityEngine;
using UnityEngine.Networking;

namespace SpaceCasino.Notice
{
    /// <summary>配信されたお知らせ1件分。</summary>
    public readonly struct GameNoticeEntry
    {
        public readonly string Id;
        public readonly string Title;
        public readonly string Body;
        public readonly string Date;

        public GameNoticeEntry(string id, string title, string body, string date)
        {
            Id = id ?? string.Empty;
            Title = title ?? string.Empty;
            Body = body ?? string.Empty;
            Date = date ?? string.Empty;
        }

        /// <summary>表示に足る中身があるか。</summary>
        public bool HasContent =>
            !string.IsNullOrWhiteSpace(Title) || !string.IsNullOrWhiteSpace(Body);
    }

    /// <summary>
    /// 最新バージョンとゲーム内ニュースを配信元（フィードバックと同じ Cloudflare Worker の /notice）
    /// から取得する。
    ///
    /// ⚠️ 取得に失敗したときは「最新バージョンは不明」のまま据え置く。
    ///    不明のあいだはアップデート通知を出さず、マルチプレイの参加判定も
    ///    従来どおり「ホストと自分のバージョンが一致するか」だけで行う
    ///    （オフラインや配信先の障害でマルチプレイが遊べなくならないようにするため）。
    /// </summary>
    public static class GameNoticeService
    {
        /// <summary>フィードバック用エンドポイントに対する、お知らせ配信のパス。</summary>
        const string NOTICE_PATH = "/notice";

        /// <summary>取得のタイムアウト（秒）。起動を待たせないので短くてよい。</summary>
        const int TIMEOUT_SECONDS = 8;

        /// <summary>
        /// 読み込むニュース記事の上限。配信側が壊れた JSON を大量に返しても
        /// タイトル画面の生成を無制限に増やさないための保険。
        /// </summary>
        const int MAX_NEWS_ITEMS = 30;

        static bool s_Started;
        static UniTask s_FetchTask = UniTask.CompletedTask;

        static readonly List<GameNewsEntry> s_News = new List<GameNewsEntry>();

        /// <summary>配信された最新バージョン。取得できていないあいだは null。</summary>
        public static string LatestVersion { get; private set; }

        /// <summary>最新バージョンが分かっているか。false のあいだは古い・新しいの判定を一切しない。</summary>
        public static bool IsLatestKnown => !string.IsNullOrEmpty(LatestVersion);

        /// <summary>配信されたお知らせ。未取得・お知らせ無しなら中身が空。</summary>
        public static GameNoticeEntry Notice { get; private set; }

        /// <summary>表示できるお知らせがあるか。</summary>
        public static bool HasNotice => Notice.HasContent;

        /// <summary>
        /// 配信されたゲーム内ニュース。新しい順（配信側の並びをそのまま使う）。
        /// 未取得・記事無しなら空。
        /// </summary>
        public static IReadOnlyList<GameNewsEntry> News => s_News;

        /// <summary>表示できるニュースがあるか。</summary>
        public static bool HasNews => s_News.Count > 0;

        /// <summary>このビルドが最新より古いか（＝アップデートがあるか）。</summary>
        public static bool IsUpdateAvailable => IsVersionOutdated(Application.version);

        /// <summary>取得が終わった（成否は問わない）ときに1度だけ発火する。</summary>
        public static event Action OnUpdated;

        /// <summary>アップデート通知の見出し。取得できていないときは空文字。</summary>
        public static string UpdateHeadline =>
            IsUpdateAvailable ? $"アップデート v{LatestVersion} が配信されています" : string.Empty;

        /// <summary>
        /// 取得を開始する。プロセス中1度だけ実際に走り、2度目以降は何もしない。
        /// シーン再ロード（ゲスト参加・スロット選び直し）を跨いでも取り直さない。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        public static void BeginFetch()
        {
            if (s_Started) return;
            s_Started = true;

            // ⚠️ Preserve() を外さないこと。着地時のトーストとタイトルのパネルが
            //    同じタスクを別々に待つため、複数回 await できる必要がある。
            s_FetchTask = FetchAsync(CancellationToken.None).Preserve();
            s_FetchTask.Forget();
        }

        /// <summary>取得の完了を待つ。未開始・完了済みなら即座に返る（例外は投げない）。</summary>
        public static UniTask WaitForFetchAsync()
        {
            if (!s_Started) return UniTask.CompletedTask;
            return s_FetchTask;
        }

#if UNITY_EDITOR
        /// <summary>
        /// Domain Reload を切っていると static が Play をまたいで残るため、毎回の再生で戻す。
        /// これが無いと、1回目の Play で取得に失敗した状態（最新が不明）がその後の Play にも
        /// 居座り、通信を直しても取り直さない。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStateOnPlay()
        {
            s_Started = false;
            s_FetchTask = UniTask.CompletedTask;
            LatestVersion = null;
            Notice = default;
            s_News.Clear();
            OnUpdated = null;
        }
#endif

        /// <summary>
        /// 指定のバージョンが最新より古いか。
        /// 最新が不明なあいだは常に false（＝古いとは断定しない）。
        /// </summary>
        public static bool IsVersionOutdated(string version)
        {
            if (!IsLatestKnown) return false;

            // バージョンを名乗らない相手（旧ビルド・壊れたロビー）は最新ではありえない
            if (string.IsNullOrWhiteSpace(version)) return true;

            return CompareVersion(version, LatestVersion) < 0;
        }

        /// <summary>
        /// "0.7.5" / "v0.7.5a" 形式のバージョンを比較する。
        /// 数字の並びは数値として、末尾の英字は辞書順として扱う（0.7.5 &lt; 0.7.5a &lt; 0.7.5b）。
        /// 桁数が違うだけの "0.7.5" と "0.7.5.0" は等しいとみなす。
        /// </summary>
        public static int CompareVersion(string a, string b)
        {
            List<string> ta = Tokenize(a);
            List<string> tb = Tokenize(b);
            int length = Mathf.Max(ta.Count, tb.Count);

            for (int i = 0; i < length; i++)
            {
                string sa = i < ta.Count ? ta[i] : null;
                string sb = i < tb.Count ? tb[i] : null;

                // 片方が尽きた: 余りが全部 0 なら等しい（0.7.5 と 0.7.5.0）。
                // ⚠️ 先頭の1つだけを見てはいけない。"" と "0.7.5" が等しいと判定される。
                if (sa == null) return AllZeroNumbers(tb, i) ? 0 : -1;
                if (sb == null) return AllZeroNumbers(ta, i) ? 0 : 1;

                bool na = char.IsDigit(sa[0]);
                bool nb = char.IsDigit(sb[0]);

                if (na && nb)
                {
                    // 桁あふれで負数にならないよう long で持つ
                    if (!long.TryParse(sa, out long va)) va = 0;
                    if (!long.TryParse(sb, out long vb)) vb = 0;
                    if (va != vb) return va < vb ? -1 : 1;
                    continue;
                }

                // 数値と英字が並んだときは数値側を新しいとみなす（"0.7.5" と "0.7.b" のような異常系）
                if (na != nb) return na ? 1 : -1;

                int cmp = string.Compare(sa, sb, StringComparison.OrdinalIgnoreCase);
                if (cmp != 0) return cmp < 0 ? -1 : 1;
            }

            return 0;
        }

        /// <summary>
        /// 数字の並びと英字の並びに分解する（区切り文字は捨てる）。
        /// 先頭の "v" は表記ゆれとして落とす。落とさないと "v0.7.6" と "0.7.5" の比較で
        /// 英字と数字が並び、判定が静かに無効化される。
        /// </summary>
        static List<string> Tokenize(string version)
        {
            var tokens = new List<string>();
            if (string.IsNullOrEmpty(version)) return tokens;

            version = version.Trim();
            if (version.Length >= 2 && (version[0] == 'v' || version[0] == 'V') && char.IsDigit(version[1]))
                version = version.Substring(1);

            int index = 0;
            while (index < version.Length)
            {
                char c = version[index];
                if (!char.IsLetterOrDigit(c)) { index++; continue; }

                bool digit = char.IsDigit(c);
                int start = index;
                while (index < version.Length &&
                       char.IsLetterOrDigit(version[index]) &&
                       char.IsDigit(version[index]) == digit)
                {
                    index++;
                }

                tokens.Add(version.Substring(start, index - start));
            }

            return tokens;
        }

        /// <summary>start 以降の残りが全部「数値の 0」か（0.7.5 と 0.7.5.0 を等しく扱うため）。</summary>
        static bool AllZeroNumbers(List<string> tokens, int start)
        {
            for (int i = start; i < tokens.Count; i++)
            {
                if (!IsZeroNumber(tokens[i])) return false;
            }

            return true;
        }

        static bool IsZeroNumber(string token) =>
            !string.IsNullOrEmpty(token) && char.IsDigit(token[0]) &&
            long.TryParse(token, out long value) && value == 0;

        // ---------------- 取得 ----------------

        static async UniTask FetchAsync(CancellationToken cancellationToken)
        {
            try
            {
                FeedbackConfigSO config = FeedbackConfigSO.Load();
                if (config == null || string.IsNullOrWhiteSpace(config.EndpointUrl))
                {
                    Debug.LogWarning("[Notice] 配信元が未設定のため、アップデート通知とお知らせは無効です。");
                    return;
                }

                string url = config.EndpointUrl.TrimEnd('/') + NOTICE_PATH;

                using (UnityWebRequest request = UnityWebRequest.Get(url))
                {
                    if (!string.IsNullOrWhiteSpace(config.ClientToken))
                        request.SetRequestHeader("X-SC-Client", config.ClientToken);
                    request.timeout = TIMEOUT_SECONDS;

                    try
                    {
                        await request.SendWebRequest().ToUniTask(cancellationToken: cancellationToken);
                    }
                    catch (UnityWebRequestException e)
                    {
                        // 未デプロイ（404/405）・オフライン・障害。いずれも「不明」のまま従来動作へ落とす
                        Debug.LogWarning($"[Notice] お知らせを取得できませんでした: status={e.ResponseCode}");
                        return;
                    }

                    Apply(request.downloadHandler != null ? request.downloadHandler.text : null);
                }
            }
            catch (OperationCanceledException)
            {
                // 取得の中断。通知を出さないだけで害は無い
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Notice] お知らせの取得で例外が発生しました: {e.Message}");
            }
            finally
            {
                try
                {
                    OnUpdated?.Invoke();
                }
                catch (Exception e)
                {
                    // 購読側の例外でこのタスクを失敗させない（待っている側が永久に待つのを防ぐ）
                    Debug.LogError($"[Notice] お知らせ更新の通知で例外が発生しました: {e}");
                }
            }
        }

        static void Apply(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                Debug.LogWarning("[Notice] 応答が空でした。");
                return;
            }

            NoticeResponse response;
            try
            {
                response = JsonUtility.FromJson<NoticeResponse>(json);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Notice] 応答を解釈できませんでした: {e.Message}");
                return;
            }

            if (response == null) return;

            LatestVersion = SelectLatestVersion(response);

            if (response.notice != null)
            {
                Notice = new GameNoticeEntry(
                    response.notice.id, response.notice.title, response.notice.body, response.notice.date);
            }

            BuildNews(response);

            Debug.Log(
                $"[Notice] 取得しました: 最新={(IsLatestKnown ? LatestVersion : "不明")} " +
                $"自分={Application.version} ニュース={s_News.Count}件");
        }

        /// <summary>
        /// 配信された記事一覧を組み立てる。
        ///
        /// 記事が1件も無いときのフォールバックが2段ある。どちらも「配信側がまだ items に
        /// 移行していない」場合に、タイトル画面からお知らせが消えてしまうのを防ぐためのもの。
        ///   1. 旧形式の単体お知らせ（notice）を1件の記事として扱う
        ///   2. それも無く、アップデートだけがあるなら合成の1件を作る
        /// </summary>
        static void BuildNews(NoticeResponse response)
        {
            s_News.Clear();

            if (response.items != null)
            {
                // ⚠️ ID の検証はサーバー任せにしないこと。IDは既読の主キーであり、
                //    空・重複を通すと「永久に未読」「1件開くと別記事まで既読」になる。
                //    配信側が古い・壊れていても、ここで必ず弾く。
                var seenIds = new HashSet<string>(StringComparer.Ordinal);

                for (int i = 0; i < response.items.Length && s_News.Count < MAX_NEWS_ITEMS; i++)
                {
                    GameNewsEntry entry = ToNewsEntry(response.items[i]);
                    if (entry == null) continue;

                    if (string.IsNullOrEmpty(entry.Id))
                    {
                        Debug.LogWarning($"[Notice] id の無い記事を捨てました（{i}件目）。");
                        continue;
                    }

                    if (!seenIds.Add(entry.Id))
                    {
                        Debug.LogWarning($"[Notice] id が重複した記事を捨てました: {entry.Id}");
                        continue;
                    }

                    s_News.Add(entry);
                }
            }

            if (s_News.Count > 0) return;

            if (HasNotice)
            {
                var legacy = new GameNewsEntry(
                    string.IsNullOrWhiteSpace(Notice.Id) ? "notice" : Notice.Id, Notice.Date);
                legacy.SetText(LocalizationLanguage.JP, Notice.Title, Notice.Body);
                s_News.Add(legacy);
                return;
            }

            if (!IsUpdateAvailable) return;

            // 記事が1件も無いのにアップデートだけある状態。従来はタイトルのパネルが
            // この行を出していたので、記事化して同じ情報が届くようにする。
            var update = new GameNewsEntry($"update-{LatestVersion}", string.Empty);
            update.SetText(LocalizationLanguage.JP, UpdateHeadline, "Steamでアップデートしてください。");
            update.SetText(LocalizationLanguage.EN,
                $"Update v{LatestVersion} is available", "Please update via Steam.");
            s_News.Add(update);
        }

        /// <summary>
        /// 配信JSONの1件を記事へ変換する。表示できる中身が無ければ null。
        /// item 直下の title / body は日本語の既定値として扱い、text.ja があればそちらを優先する。
        /// </summary>
        static GameNewsEntry ToNewsEntry(NewsItemJson item)
        {
            if (item == null) return null;

            var entry = new GameNewsEntry(item.id, item.date);

            // 言語別が無い簡易な記事のための既定値
            entry.SetText(LocalizationLanguage.JP, item.title, item.body);

            NewsTextSetJson text = item.text;
            if (text != null)
            {
                // "ja" を正とし、書き間違えやすい "jp" も受ける
                ApplyText(entry, LocalizationLanguage.JP, text.ja ?? text.jp);
                ApplyText(entry, LocalizationLanguage.EN, text.en);
                ApplyText(entry, LocalizationLanguage.CN, text.cn);
                ApplyText(entry, LocalizationLanguage.RU, text.ru);
                ApplyText(entry, LocalizationLanguage.KO, text.ko);
            }

            return entry.HasContent ? entry : null;
        }

        static void ApplyText(GameNewsEntry entry, LocalizationLanguage language, NewsTextJson text)
        {
            if (text == null) return;
            if (string.IsNullOrWhiteSpace(text.title) && string.IsNullOrWhiteSpace(text.body)) return;

            entry.SetText(language, text.title, text.body);
        }

        /// <summary>
        /// このビルド種別に対応する最新バージョンを選ぶ。
        /// ⚠️ 体験版・プレイテスト版で製品版の値へフォールバックしてはいけない。
        ///    製品版だけが更新された時に、体験版が「古い」と誤判定されてマルチプレイを塞いでしまう。
        /// </summary>
        static string SelectLatestVersion(NoticeResponse response)
        {
            if (DemoBuild.IsPlaytest)
                return Normalize(response.versions?.playtest);

            if (DemoBuild.IsDemo)
                return Normalize(response.versions?.demo);

            string product = Normalize(response.versions?.product);
            return product ?? Normalize(response.latest_version);
        }

        static string Normalize(string value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        // ---------------- 応答の形（JsonUtility 用にフィールド名は配信JSONと一致させる） ----------------

        [Serializable]
        class NoticeResponse
        {
            public string latest_version;
            public BuildVersions versions;
            public NoticeJson notice;
            public NewsItemJson[] items;
        }

        [Serializable]
        class NewsItemJson
        {
            public string id;
            public string date;
            public string title;
            public string body;
            public NewsTextSetJson text;
        }

        /// <summary>
        /// 言語別の文面。JsonUtility は辞書を読めないので、言語コードをフィールド名として並べる。
        /// <see cref="LocalizationLanguage"/> に言語を足したらここにも足すこと。
        /// </summary>
        [Serializable]
        class NewsTextSetJson
        {
            public NewsTextJson ja;
            public NewsTextJson jp;   // "ja" の書き間違え対策
            public NewsTextJson en;
            public NewsTextJson cn;
            public NewsTextJson ru;
            public NewsTextJson ko;
        }

        [Serializable]
        class NewsTextJson
        {
            public string title;
            public string body;
        }

        [Serializable]
        class BuildVersions
        {
            public string product;
            public string demo;
            public string playtest;
        }

        [Serializable]
        class NoticeJson
        {
            public string id;
            public string title;
            public string body;
            public string date;
        }
    }
}
