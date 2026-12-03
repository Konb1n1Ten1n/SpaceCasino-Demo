using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.UI
{
    /// <summary>自分のカードの既存絵柄を中央下パネルへ表示し、決着後も手札を残す。</summary>
    public sealed class PokerLocalHandPresentation : MonoBehaviour
    {
        sealed class Card
        {
            public Transform Source;
            public Vector3 RestPosition;
            public Quaternion RestRotation;
            public RectTransform Rect;
            public CanvasGroup Alpha;
        }

        readonly List<Card> m_Cards = new List<Card>(2);
        readonly Dictionary<Renderer, bool> m_Renderers = new Dictionary<Renderer, bool>();
        RectTransform m_Root;
        Sequence m_DealSequence;
        internal bool IsBound => m_Cards.Count == 2;

        internal void Bind(Camera camera, UIcanvasCtrl ui, IReadOnlyList<GameObject> cards,
            Quaternion seatRotation, Func<bool> canHover, bool dealing = false,
            IReadOnlyList<Vector3> restPositions = null)
        {
            Clear(true);
            RectTransform host = ui != null ? ui.GamePokerHandRoot : null;
            if (host == null || cards == null || cards.Count != 2 ||
                dealing && (restPositions == null || restPositions.Count != cards.Count)) return;

            var textures = new Texture[cards.Count];
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i] == null) return;
                Transform inner = cards[i].transform.Find("Inner");
                if (inner == null || !inner.TryGetComponent(out Renderer renderer) || renderer.sharedMaterial == null) return;
                // 卓上の面が使用している絵柄を共有し、カードやマテリアルを複製しない。
                textures[i] = renderer.sharedMaterial.mainTexture;
                if (textures[i] == null) return;
            }

            m_Root = OasGameUiStyle.Rect(host, "自分の2D手札");
            OasGameUiStyle.Stretch(m_Root);
            for (int i = 0; i < cards.Count; i++)
            {
                Transform source = cards[i].transform;
                RectTransform rect = OasGameUiStyle.Rect(m_Root, "カード" + i);
                CasinoUiLayout.PlacePokerCard(rect, i);
                RectTransform face = OasGameUiStyle.Rect(rect, "絵柄");
                OasGameUiStyle.Stretch(face);
                RawImage image = face.gameObject.AddComponent<RawImage>();
                image.texture = textures[i]; image.raycastTarget = false;
                var fit = face.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = (float)textures[i].width / textures[i].height;
                CanvasGroup alpha = rect.gameObject.AddComponent<CanvasGroup>();
                alpha.alpha = dealing ? 0 : 1;
                alpha.blocksRaycasts = alpha.interactable = false;
                m_Cards.Add(new Card { Source = source, Rect = rect, Alpha = alpha,
                    RestPosition = dealing ? restPositions[i] : source.position,
                    RestRotation = dealing && source.parent != null ? source.parent.rotation : source.rotation });
                foreach (Renderer renderer in source.GetComponentsInChildren<Renderer>(true))
                {
                    m_Renderers[renderer] = renderer.forceRenderingOff;
                    renderer.forceRenderingOff = true;
                }
            }
        }

        internal Tween CreateDealTween(Transform source, float duration)
        {
            Card card = m_Cards.Find(c => c.Source == source);
            if (card == null) return null;
            Vector2 target = card.Rect.anchoredPosition;
            card.Rect.anchoredPosition = target + Vector2.down * 18;
            // 見えない卓上カードも通常の着地点へ配り、フォールド等の既存処理を保つ。
            return DOTween.Sequence().Append(source.DOMove(card.RestPosition, duration))
                .Join(source.DORotateQuaternion(card.RestRotation, duration))
                .Join(card.Alpha.DOFade(1, duration))
                .Join(card.Rect.DOAnchorPos(target, duration).SetEase(Ease.OutQuad))
                .SetLink(gameObject, LinkBehaviour.KillOnDisable);
        }

        internal void TrackDealSequence(Sequence sequence) => m_DealSequence = sequence;
        internal void CompleteDeal() { m_DealSequence = null; }

        internal void Clear(bool restorePose)
        {
            m_DealSequence?.Kill(); m_DealSequence = null;
            foreach (var pair in m_Renderers)
                if (pair.Key != null) pair.Key.forceRenderingOff = pair.Value;
            m_Renderers.Clear(); m_Cards.Clear();
            if (m_Root != null) { m_Root.gameObject.SetActive(false); Destroy(m_Root.gameObject); }
            m_Root = null;
        }
        void OnDisable() => Clear(true);
        void OnDestroy() => Clear(true);
    }
}
