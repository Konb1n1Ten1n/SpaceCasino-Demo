using TMPro;
using UnityEngine;

namespace DG.Tweening
{
    public static class PortfolioTextTween
    {
        public static Tweener DOFade(this TMP_Text text, float opacity, float duration)
        {
            return DOTween.To(() => text.color.a, alpha =>
            {
                Color color = text.color;
                color.a = alpha;
                text.color = color;
            }, opacity, duration).SetTarget(text);
        }
    }
}
