using FairyGUI;
using UnityEngine;

namespace CinderiaWalletTransfer
{
    internal sealed class ButtonHitArea : IHitTest
    {
        private static NTexture cachedTexture;
        private static ButtonHitArea cachedArea;
        private readonly Rect artwork;
        private readonly Rect slices;
        private readonly Vector2 size;

        private ButtonHitArea(GImage surface)
        {
            var texture = surface.texture;
            size = new Vector2(texture.width, texture.height);
            var full = new Rect(0f, 0f, size.x, size.y);
            slices = ((Image)surface.displayObject).scale9Grid.GetValueOrDefault(full);
            artwork = ReadOpaqueBounds(texture, full);
        }

        internal static ButtonHitArea For(GImage surface)
        {
            if (cachedArea == null || cachedTexture != surface.texture)
            {
                cachedArea = new ButtonHitArea(surface);
                cachedTexture = surface.texture;
            }
            return cachedArea;
        }

        public bool HitTest(Rect contentRect, Vector2 localPoint)
        {
            return Rect.MinMaxRect(
                contentRect.x + ScaleEdge(artwork.xMin, size.x, slices.xMin, slices.xMax, contentRect.width),
                contentRect.y + ScaleEdge(artwork.yMin, size.y, slices.yMin, slices.yMax, contentRect.height),
                contentRect.x + ScaleEdge(artwork.xMax, size.x, slices.xMin, slices.xMax, contentRect.width),
                contentRect.y + ScaleEdge(artwork.yMax, size.y, slices.yMin, slices.yMax, contentRect.height)).Contains(localPoint);
        }

        private static float ScaleEdge(float edge, float source, float start, float end, float width)
        {
            // Match FairyGUI's nine-slice sizing when the center collapses on a small button.
            float borders = start + source - end;
            float fixedScale = borders > 0f ? Mathf.Min(1f, width / borders) : 1f;
            if (edge <= start)
                return edge * fixedScale;
            if (edge >= end)
                return width - (source - edge) * fixedScale;
            return start * fixedScale + (edge - start) * (width - borders * fixedScale) / (end - start);
        }

        private static Rect ReadOpaqueBounds(NTexture texture, Rect full)
        {
            var alphaAtlas = texture.alphaTexture;
            var atlas = alphaAtlas ?? texture.nativeTexture;
            if (atlas == null || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return full;
            var uv = texture.uvRect;
            int width = Mathf.RoundToInt(uv.width * atlas.width);
            int height = Mathf.RoundToInt(uv.height * atlas.height);
            var sample = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(atlas, target, uv.size, uv.position);
                RenderTexture.active = target;
                sample.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                var pixels = sample.GetPixels32();
                int left = width, top = height, right = -1, bottom = -1;
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    var pixel = pixels[y * width + x];
                    if ((alphaAtlas == null ? pixel.a : pixel.r) < 128)
                        continue;
                    left = Mathf.Min(left, x);
                    right = Mathf.Max(right, x);
                    top = Mathf.Min(top, height - y - 1);
                    bottom = Mathf.Max(bottom, height - y - 1);
                }
                if (right < left)
                    return full;
                return texture.rotated
                    ? Rect.MinMaxRect(top, width - right - 1, bottom + 1, width - left)
                    : Rect.MinMaxRect(left, top, right + 1, bottom + 1);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(sample);
            }
        }
    }
}
