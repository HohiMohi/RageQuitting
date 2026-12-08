using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent, RequireComponent(typeof(Image))]
public sealed class NicknameColorWheel : MonoBehaviour, IPointerDownHandler, IDragHandler
{
    private static Sprite cachedWheelSprite;
    private static Texture2D cachedWheelTexture;
    private Image image;
    private RectTransform rectTransform;

    public event Action<Color> ColorSelected;
    public Color SelectedColor { get; private set; } = Color.white;

    protected void Awake()
    {
        image = GetComponent<Image>();
        rectTransform = transform as RectTransform;
        image.sprite = GetWheelSprite();
    }

    public void SetColor(Color color, bool notify = false)
    {
        Color.RGBToHSV(color, out float hue, out float saturation, out _);
        SelectedColor = PlayerNicknameRoster.ColorFromHueSaturation(hue, saturation);
        if (notify) ColorSelected?.Invoke(SelectedColor);
    }

    public void OnPointerDown(PointerEventData eventData) => UpdateSelection(eventData);
    public void OnDrag(PointerEventData eventData) => UpdateSelection(eventData);

    private void UpdateSelection(PointerEventData eventData)
    {
        if (rectTransform == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                rectTransform, eventData.position, eventData.pressEventCamera, out Vector2 local)) return;
        float radius = Mathf.Min(rectTransform.rect.width, rectTransform.rect.height) * 0.5f;
        if (radius <= 0f) return;
        Vector2 normalized = local / radius;
        if (normalized.sqrMagnitude > 1f) normalized.Normalize();
        float saturation = Mathf.Clamp01(normalized.magnitude) * 0.8f;
        float hue = Mathf.Repeat(Mathf.Atan2(normalized.y, normalized.x) / (Mathf.PI * 2f), 1f);
        SelectedColor = PlayerNicknameRoster.ColorFromHueSaturation(hue, saturation);
        ColorSelected?.Invoke(SelectedColor);
    }

    private static Sprite GetWheelSprite()
    {
        if (cachedWheelSprite != null) return cachedWheelSprite;
        const int size = 256;
        cachedWheelTexture = new Texture2D(size, size, TextureFormat.RGBA32, false, false)
        {
            name = "PlayerNickname_HSVWheel",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        Color32[] pixels = new Color32[size * size];
        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.5f - 1f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            Vector2 point = (new Vector2(x, y) - center) / radius;
            float distance = point.magnitude;
            int index = y * size + x;
            if (distance > 1f)
            {
                pixels[index] = new Color32(0, 0, 0, 0);
                continue;
            }

            float hue = Mathf.Repeat(Mathf.Atan2(point.y, point.x) / (Mathf.PI * 2f), 1f);
            Color color = PlayerNicknameRoster.ColorFromHueSaturation(hue, distance * 0.8f);
            pixels[index] = color;
        }

        cachedWheelTexture.SetPixels32(pixels);
        cachedWheelTexture.Apply(false, true);
        cachedWheelSprite = Sprite.Create(cachedWheelTexture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        cachedWheelSprite.name = "PlayerNickname_HSVWheel";
        return cachedWheelSprite;
    }
}
