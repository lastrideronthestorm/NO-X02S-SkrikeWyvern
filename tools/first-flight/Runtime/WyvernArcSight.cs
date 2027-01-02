using UnityEngine;
using UnityEngine.UI;

namespace Wyvern
{
    internal sealed class WyvernArcSight : Graphic
    {
        private float progress, pulse, envelope;
        private bool dashed, empty;

        internal static WyvernArcSight Create()
        {
            var canvas = new GameObject("Wyvern EML sight overlay", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            var sight = new GameObject("Wyvern Arc Light sight", typeof(RectTransform), typeof(CanvasRenderer))
                .AddComponent<WyvernArcSight>();
            sight.rectTransform.SetParent(canvas.transform, false);
            sight.raycastTarget = false;
            return sight;
        }

        internal static float ProjectRadius(Camera camera, Vector3 aimPoint)
        {
            var center = camera.WorldToScreenPoint(aimPoint);
            if (center.z <= 0f) return 0f;
            var edge = camera.WorldToScreenPoint(aimPoint + camera.transform.up * WyvernArcWave.Radius);
            return Mathf.Abs(edge.y - center.y);
        }

        internal void Show(Vector2 point, Color tint, float fill, bool deploying, bool depleted, float elapsed, float radius)
        {
            rectTransform.anchoredPosition = point - new Vector2(Screen.width, Screen.height) * .5f;
            var size = Vector2.one * (Screen.height * .12f);
            var flash = Mathf.Clamp01(1f - elapsed / .22f);
            if (size == rectTransform.sizeDelta && color == tint && progress == fill && dashed == deploying &&
                empty == depleted && flash == pulse && Mathf.Abs(radius - envelope) < .05f) return;
            envelope = radius;
            rectTransform.sizeDelta = size;
            color = tint;
            progress = fill;
            dashed = deploying;
            empty = depleted;
            pulse = flash;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var r = rectTransform.rect.width * .5f;
            float fine = Mathf.Max(1.6f, r * .023f);
            float width = fine * 1.6f;
            if (progress < 1f) Arc(vh, r, width, 1f, .19f, false);
            Arc(vh, r, width, progress, empty ? .32f : .9f, dashed);
            // Never clamp the scale to fit. Hide the cue if it merges with the dot or outer ticks.
            if (!empty && !dashed && envelope > fine * 1.7f && envelope < r * .88f)
                Arc(vh, envelope, Mathf.Max(.8f, fine * .65f), 1f, .8f, false);
            // Keep the four cardinal ticks legible even while the charge arc is incomplete.
            var tickColor = color;
            tickColor.a *= empty ? .32f : .96f;
            for (int i = 0; i < 4; i++)
            {
                var axis = i == 0 ? Vector3.up : i == 1 ? Vector3.right : i == 2 ? Vector3.down : Vector3.left;
                var side = new Vector3(axis.y, -axis.x) * width * .57f;
                var from = axis * (r - Mathf.Max(3f, r * .062f));
                var to = axis * (r + Mathf.Max(4f, r * .095f));
                int k = vh.currentVertCount;
                vh.AddVert(from - side, tickColor, Vector2.zero);
                vh.AddVert(to - side, tickColor, Vector2.zero);
                vh.AddVert(to + side, tickColor, Vector2.zero);
                vh.AddVert(from + side, tickColor, Vector2.zero);
                vh.AddTriangle(k, k+1, k+2);
                vh.AddTriangle(k, k+2, k+3);
            }
            if (pulse > 0f) Arc(vh, r * (1.35f - .35f*pulse), fine * 1.5f, 1f, pulse, false);
            if (!empty) Arc(vh, fine * .68f, fine * 1.36f, 1f, .98f, false);
        }

        private void Arc(VertexHelper vh, float radius, float width, float fill, float alpha, bool dashes)
        {
            const int steps = 192;
            var ink = color;
            ink.a *= alpha;
            var edge = ink;
            edge.a = 0f;
            float inner = radius - width * .5f, outer = radius + width * .5f;
            for (int i = 0; i <= Mathf.CeilToInt(fill * steps); i++)
            {
                var a = Mathf.Min(fill, i / (float)steps) * 2f * Mathf.PI;
                var v = new Vector3(Mathf.Sin(a), Mathf.Cos(a));
                int k = vh.currentVertCount;
                vh.AddVert(v * Mathf.Max(0, inner - 1), edge, Vector2.zero);
                vh.AddVert(v * inner, ink, Vector2.zero);
                vh.AddVert(v * outer, ink, Vector2.zero);
                vh.AddVert(v * (outer + 1), edge, Vector2.zero);
                if (i == 0 || (dashes && (i - 1) % 8 >= 5)) continue;
                for (int j = k; j < k + 3; j++)
                {
                    vh.AddTriangle(j-4, j-3, j);
                    vh.AddTriangle(j, j-3, j+1);
                }
            }
        }
    }
}
