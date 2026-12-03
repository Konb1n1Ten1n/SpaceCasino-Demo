using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.House
{
    /// <summary>解像度に依存しない紋章。中世の役職をUGUIの図形で描く。</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class DuelCrownEmblem : MaskableGraphic
    {
        public int Card;
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            switch (Card)
            {
                case 1: // 反逆の短剣
                    Poly(vh, new Vector2(-.09f, -.07f), new Vector2(.09f, -.07f), new Vector2(.09f, .19f), new Vector2(0, .43f), new Vector2(-.09f, .19f));
                    Box(vh, -.23f, -.14f, .46f, .065f); Box(vh, -.05f, -.37f, .10f, .23f);
                    Diamond(vh, 0, -.4f, .075f); break;
                case 2: // 平民の干草用フォーク
                    Box(vh, -.035f, -.43f, .07f, .77f); Box(vh, -.23f, .04f, .46f, .07f);
                    Box(vh, -.23f, .04f, .065f, .31f); Box(vh, .165f, .04f, .065f, .31f);
                    Line(vh, new Vector2(-.28f, -.4f), new Vector2(.27f, .25f), .045f); break;
                case 3: // 医師の薬研と薬草
                    Poly(vh, new Vector2(-.34f, -.03f), new Vector2(.34f, -.03f), new Vector2(.18f, -.27f), new Vector2(-.18f, -.27f));
                    Box(vh, -.19f, -.34f, .38f, .055f);
                    Line(vh, new Vector2(-.04f, .02f), new Vector2(.28f, .34f), .085f);
                    Line(vh, new Vector2(-.19f, .07f), new Vector2(-.19f, .37f), .025f);
                    Poly(vh, new Vector2(-.19f, .19f), new Vector2(-.36f, .28f), new Vector2(-.29f, .39f));
                    Poly(vh, new Vector2(-.19f, .27f), new Vector2(-.04f, .38f), new Vector2(-.06f, .22f)); break;
                case 4: // 商人の天秤
                    Box(vh, -.035f, -.35f, .07f, .73f); Box(vh, -.19f, -.4f, .38f, .055f);
                    Box(vh, -.37f, .22f, .74f, .05f); Diamond(vh, 0, .39f, .065f);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float x = side * .27f;
                        Line(vh, new Vector2(x, .23f), new Vector2(x - .13f, -.06f), .02f);
                        Line(vh, new Vector2(x, .23f), new Vector2(x + .13f, -.06f), .02f);
                        Poly(vh, new Vector2(x - .14f, -.06f), new Vector2(x + .14f, -.06f), new Vector2(x + .07f, -.15f), new Vector2(x - .07f, -.15f));
                    }
                    break;
                case 5: // 魔女の帽子
                    Poly(vh, new Vector2(-.25f, -.16f), new Vector2(.24f, -.16f), new Vector2(.06f, .3f), new Vector2(-.05f, .4f));
                    Box(vh, -.4f, -.27f, .8f, .07f);
                    Line(vh, new Vector2(-.35f, -.34f), new Vector2(.35f, -.34f), .025f);
                    Diamond(vh, .31f, .3f, .045f); break;
                case 6: // 開いた本
                    Poly(vh, new Vector2(-.37f, -.3f), new Vector2(-.37f, .32f), new Vector2(-.04f, .22f), new Vector2(-.04f, -.4f));
                    Poly(vh, new Vector2(.04f, -.4f), new Vector2(.04f, .22f), new Vector2(.37f, .32f), new Vector2(.37f, -.3f)); break;
                case 7: // 剣と盾
                    Poly(vh, new Vector2(-.38f, .15f), new Vector2(-.04f, .15f), new Vector2(-.04f, -.22f), new Vector2(-.21f, -.39f), new Vector2(-.38f, -.22f));
                    Box(vh, .14f, -.35f, .07f, .67f); Box(vh, .03f, -.17f, .3f, .055f);
                    Poly(vh, new Vector2(.1f, .28f), new Vector2(.25f, .28f), new Vector2(.175f, .43f)); break;
                case 8: // 貴族の百合紋章
                    Poly(vh, new Vector2(0, .43f), new Vector2(.13f, .17f), new Vector2(0, -.11f), new Vector2(-.13f, .17f));
                    Poly(vh, new Vector2(-.08f, -.08f), new Vector2(-.35f, .06f), new Vector2(-.31f, .26f), new Vector2(-.17f, .22f));
                    Poly(vh, new Vector2(.08f, -.08f), new Vector2(.17f, .22f), new Vector2(.31f, .26f), new Vector2(.35f, .06f));
                    Box(vh, -.19f, -.16f, .38f, .055f);
                    Poly(vh, new Vector2(0, -.15f), new Vector2(.15f, -.36f), new Vector2(-.15f, -.36f)); break;
                case 9: // 教皇の三重十字
                    Box(vh, -.04f, -.4f, .08f, .82f);
                    Box(vh, -.16f, .29f, .32f, .06f); Box(vh, -.24f, .08f, .48f, .06f);
                    Box(vh, -.32f, -.13f, .64f, .06f); break;
                default: // 王冠・裏面の紋章
                    // 谷を含む輪郭を三角形ファンにすると谷が埋まるため、台座と3つの頂点に分ける。
                    Poly(vh, new Vector2(-.3f, -.23f), new Vector2(.3f, -.23f), new Vector2(.35f, .05f), new Vector2(-.35f, .05f));
                    Poly(vh, new Vector2(-.38f, .22f), new Vector2(-.35f, .05f), new Vector2(-.18f, .05f));
                    Poly(vh, new Vector2(-.18f, .05f), new Vector2(0, .4f), new Vector2(.18f, .05f));
                    Poly(vh, new Vector2(.18f, .05f), new Vector2(.35f, .05f), new Vector2(.38f, .22f));
                    Box(vh, -.3f, -.35f, .6f, .07f);
                    if (Card == 11) Diamond(vh, 0, .49f, .06f);
                    break;
            }
        }

        private void Box(VertexHelper vh, float x, float y, float w, float h)
            => Poly(vh, new Vector2(x, y), new Vector2(x + w, y), new Vector2(x + w, y + h), new Vector2(x, y + h));
        private void Diamond(VertexHelper vh, float x, float y, float r)
            => Poly(vh, new Vector2(x, y + r), new Vector2(x + r, y), new Vector2(x, y - r), new Vector2(x - r, y));
        private void Line(VertexHelper vh, Vector2 a, Vector2 b, float width)
        {
            Vector2 d = (b - a).normalized;
            Vector2 n = new Vector2(-d.y, d.x) * width * .5f;
            Poly(vh, a - n, b - n, b + n, a + n);
        }
        private void Poly(VertexHelper vh, params Vector2[] points)
        {
            Rect r = rectTransform.rect;
            float size = Mathf.Min(r.width, r.height);
            int start = vh.currentVertCount;
            foreach (Vector2 p in points) vh.AddVert(r.center + p * size, color, Vector2.zero);
            for (int i = 1; i < points.Length - 1; i++) vh.AddTriangle(start, start + i, start + i + 1);
        }
    }
}
