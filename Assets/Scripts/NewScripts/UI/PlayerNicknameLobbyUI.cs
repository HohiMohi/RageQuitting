using System.Collections;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent, RequireComponent(typeof(RectTransform), typeof(CanvasGroup), typeof(PlayerNicknamePreferences))]
public sealed class PlayerNicknameLobbyUI : MonoBehaviour
{
    private const float NicknameRowWidth = 600f;
    private const float NicknameRowHeight = 92f;
    private const float NicknameRowGap = 14f;
    private TMP_InputField nameInput;
    private Image colorSwatch;
    private Button colorButton;
    private Button saveButton;
    private TMP_Text feedbackText;
    private RectTransform popupRoot;
    private RectTransform popupPanel;
    private NicknameColorWheel colorWheel;
    private Image draftSwatch;
    private PlayerNicknamePreferences preferences;
    private PlayerNicknameRoster roster;
    [SerializeField] private MultiplayerRoomManager roomManager;
    private CanvasGroup lobbyCanvasGroup;
    private bool previousInteractable;
    private bool popupOpen;
    private Color draftColor = Color.white;
    private Coroutine waitForConnection;

    protected void Awake()
    {
        preferences = GetComponent<PlayerNicknamePreferences>();
        if (roomManager == null && transform.root != null)
            roomManager = transform.root.GetComponentInChildren<MultiplayerRoomManager>(true);
        BuildLobbyRow();
        BuildPopup();
        feedbackText.text = string.Empty;
    }

    protected void OnEnable()
    {
        if (waitForConnection != null) StopCoroutine(waitForConnection);
        waitForConnection = StartCoroutine(WaitForLobbyConnection());
    }

    protected void OnDisable()
    {
        if (waitForConnection != null) StopCoroutine(waitForConnection);
        waitForConnection = null;
        if (preferences != null) preferences.SaveConfirmed -= OnSaveConfirmed;
        ClosePopup(false);
        BindRoster(null);
        if (popupRoot != null) popupRoot.gameObject.SetActive(false);
    }

    protected void OnDestroy()
    {
        if (colorWheel != null) colorWheel.ColorSelected -= OnDraftColorSelected;
        if (popupRoot != null) Destroy(popupRoot.gameObject);
    }

    protected void Update()
    {
        if (!popupOpen) return;
        if (Input.GetKeyDown(KeyCode.Escape)) ClosePopup(false);
    }

    private IEnumerator WaitForLobbyConnection()
    {
        var wait = new WaitForSecondsRealtime(0.2f);
        while (isActiveAndEnabled)
        {
            NetworkManager manager = NetworkManager.Singleton;
            PlayerNicknameRoster found = manager != null && manager.IsConnectedClient
                ? PlayerNicknamePreferences.FindRoster(manager) : null;
            if (found != null)
            {
                BindRoster(found);
                nameInput.interactable = true;
                colorButton.interactable = true;
                saveButton.interactable = !PlayerNicknamePreferences.HasPendingSave(manager);
                break;
            }

            nameInput.interactable = false;
            colorButton.interactable = false;
            saveButton.interactable = false;
            yield return wait;
        }
        waitForConnection = null;
    }

    private void BindRoster(PlayerNicknameRoster value)
    {
        if (roster == value) return;
        if (roster != null) roster.ProfilesChanged -= OnProfilesChanged;
        roster = value;
        if (roster != null) roster.ProfilesChanged += OnProfilesChanged;
        if (roomManager != null) roomManager.RefreshNicknameSlots();
    }

    private void BuildLobbyRow()
    {
        RectTransform panel = transform as RectTransform;
        RectTransform slots = panel != null ? panel.Find("PlayerSlotsContainer") as RectTransform : null;
        Canvas canvas = GetComponentInParent<Canvas>();
        if (panel == null || slots == null || canvas == null) return;
        lobbyCanvasGroup = GetComponent<CanvasGroup>();
        if (lobbyCanvasGroup == null) lobbyCanvasGroup = gameObject.AddComponent<CanvasGroup>();

        GameObject row = CreateRect("PlayerNicknameRow", panel);
        RectTransform rowRect = row.GetComponent<RectTransform>();
        rowRect.anchorMin = new Vector2(0.5f, 1f);
        rowRect.anchorMax = new Vector2(0.5f, 1f);
        rowRect.pivot = new Vector2(0.5f, 1f);
        Bounds slotBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(panel, slots);
        rowRect.anchorMin = rowRect.anchorMax = new Vector2(.5f, .5f);
        Rect rowLayout = CalculateNicknameRowRect(new Rect(slotBounds.min.x, slotBounds.min.y,
            slotBounds.size.x, slotBounds.size.y));
        rowRect.anchoredPosition = new Vector2(rowLayout.center.x, rowLayout.yMax);
        rowRect.sizeDelta = rowLayout.size;

        nameInput = CreateInputField(row.transform);
        RectTransform inputRect = nameInput.GetComponent<RectTransform>();
        inputRect.anchorMin = new Vector2(0f, 0.5f);
        inputRect.anchorMax = new Vector2(0f, 0.5f);
        inputRect.pivot = new Vector2(0f, 0.5f);
        inputRect.anchoredPosition = Vector2.zero;
        inputRect.anchoredPosition = new Vector2(0f, 22f);
        inputRect.sizeDelta = new Vector2(370f, 48f);
        nameInput.text = preferences.SavedName;

        colorSwatch = CreateImage(row.transform, new Color(.22f, .52f, .8f));
        RectTransform swatchRect = colorSwatch.rectTransform;
        swatchRect.anchorMin = new Vector2(0f, 0.5f);
        swatchRect.anchorMax = new Vector2(0f, 0.5f);
        swatchRect.pivot = new Vector2(0f, 0.5f);
        swatchRect.anchoredPosition = new Vector2(382f, 22f);
        swatchRect.sizeDelta = new Vector2(48f, 40f);
        colorButton = colorSwatch.gameObject.AddComponent<Button>();
        colorButton.targetGraphic = colorSwatch;
        colorButton.onClick.AddListener(OpenPopup);
        colorButton.interactable = false;
        draftColor = preferences.SavedColor;
        colorSwatch.color = draftColor;

        saveButton = CreateButton(row.transform, "Save", 112f, 48f);
        RectTransform saveRect = saveButton.GetComponent<RectTransform>();
        saveRect.anchorMin = new Vector2(0f, 0.5f);
        saveRect.anchorMax = new Vector2(0f, 0.5f);
        saveRect.pivot = new Vector2(0f, 0.5f);
        saveRect.anchoredPosition = new Vector2(438f, 22f);
        saveRect.sizeDelta = new Vector2(112f, 48f);
        saveButton.interactable = false;
        saveButton.onClick.AddListener(Save);

        feedbackText = CreateText(row.transform, "", 16f);
        RectTransform feedbackRect = feedbackText.rectTransform;
        feedbackRect.anchorMin = new Vector2(0f, 0f);
        feedbackRect.anchorMax = new Vector2(1f, 0f);
        feedbackRect.pivot = new Vector2(0.5f, 0f);
        feedbackRect.anchoredPosition = new Vector2(0f, 0f);
        feedbackRect.sizeDelta = new Vector2(-4f, 34f);
    }

    private void BuildPopup()
    {
        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas == null) return;
        GameObject root = CreateRect("PlayerNicknameModal", canvas.transform);
        popupRoot = root.GetComponent<RectTransform>();
        popupRoot.anchorMin = Vector2.zero;
        popupRoot.anchorMax = Vector2.one;
        popupRoot.offsetMin = Vector2.zero;
        popupRoot.offsetMax = Vector2.zero;
        Image scrim = root.AddComponent<Image>();
        scrim.color = new Color(0f, 0f, 0f, .72f);
        scrim.raycastTarget = true;
        root.AddComponent<CanvasGroup>().blocksRaycasts = true;
        popupRoot.SetAsLastSibling();

        GameObject panel = CreateRect("NicknameColorPopup", root.transform);
        popupPanel = panel.GetComponent<RectTransform>();
        popupPanel.anchorMin = popupPanel.anchorMax = new Vector2(.5f, .5f);
        popupPanel.pivot = new Vector2(.5f, .5f);
        popupPanel.sizeDelta = new Vector2(480f, 560f);
        Image panelImage = panel.AddComponent<Image>();
        panelImage.color = new Color(.055f, .065f, .075f, 1f);
        TextMeshProUGUI title = CreateText(panel.transform, "Choose player color", 28f);
        title.alignment = TextAlignmentOptions.Center;
        title.rectTransform.anchorMin = new Vector2(0f, 1f);
        title.rectTransform.anchorMax = new Vector2(1f, 1f);
        title.rectTransform.pivot = new Vector2(.5f, 1f);
        title.rectTransform.anchoredPosition = new Vector2(0f, -22f);
        title.rectTransform.sizeDelta = new Vector2(-32f, 42f);

        GameObject wheelObject = CreateRect("HSVColorWheel", panel.transform);
        RectTransform wheelRect = wheelObject.GetComponent<RectTransform>();
        wheelRect.anchorMin = wheelRect.anchorMax = new Vector2(.5f, .5f);
        wheelRect.pivot = new Vector2(.5f, .5f);
        wheelRect.anchoredPosition = new Vector2(0f, 12f);
        wheelRect.sizeDelta = new Vector2(320f, 320f);
        Image wheelImage = wheelObject.AddComponent<Image>();
        wheelImage.raycastTarget = true;
        colorWheel = wheelObject.AddComponent<NicknameColorWheel>();
        colorWheel.ColorSelected += OnDraftColorSelected;

        draftSwatch = CreateImage(panel.transform, Color.white);
        draftSwatch.rectTransform.anchorMin = draftSwatch.rectTransform.anchorMax = new Vector2(.5f, 0f);
        draftSwatch.rectTransform.pivot = new Vector2(.5f, 0f);
        draftSwatch.rectTransform.anchoredPosition = new Vector2(0f, 92f);
        draftSwatch.rectTransform.sizeDelta = new Vector2(82f, 42f);

        Button done = CreateButton(panel.transform, "Done", 150f, 48f);
        done.GetComponent<RectTransform>().anchorMin = done.GetComponent<RectTransform>().anchorMax = new Vector2(.5f, 0f);
        done.GetComponent<RectTransform>().pivot = new Vector2(.5f, 0f);
        done.GetComponent<RectTransform>().anchoredPosition = new Vector2(-82f, 24f);
        done.onClick.AddListener(() => ClosePopup(true));
        Button cancel = CreateButton(panel.transform, "Cancel", 150f, 48f);
        cancel.GetComponent<RectTransform>().anchorMin = cancel.GetComponent<RectTransform>().anchorMax = new Vector2(.5f, 0f);
        cancel.GetComponent<RectTransform>().pivot = new Vector2(.5f, 0f);
        cancel.GetComponent<RectTransform>().anchoredPosition = new Vector2(82f, 24f);
        cancel.onClick.AddListener(() => ClosePopup(false));
        Navigation doneNavigation = new() { mode = Navigation.Mode.Explicit, selectOnRight = cancel, selectOnDown = cancel };
        Navigation cancelNavigation = new() { mode = Navigation.Mode.Explicit, selectOnLeft = done, selectOnUp = done };
        done.navigation = doneNavigation;
        cancel.navigation = cancelNavigation;
        popupRoot.gameObject.SetActive(false);
    }

    private void OpenPopup()
    {
        if (popupOpen || roster == null) return;
        popupOpen = true;
        previousInteractable = lobbyCanvasGroup.interactable;
        lobbyCanvasGroup.interactable = false;
        popupRoot.gameObject.SetActive(true);
        colorWheel.SetColor(draftColor);
        draftSwatch.color = draftColor;
        Button[] buttons = popupRoot.GetComponentsInChildren<Button>(true);
        if (buttons.Length > 0 && EventSystem.current != null) EventSystem.current.SetSelectedGameObject(buttons[0].gameObject);
    }

    private void ClosePopup(bool acceptDraft)
    {
        if (!popupOpen) return;
        popupOpen = false;
        if (acceptDraft)
        {
            draftColor = colorWheel.SelectedColor;
            colorSwatch.color = draftColor;
        }
        else
        {
            draftColor = colorSwatch.color;
            colorWheel.SetColor(draftColor);
        }

        if (popupRoot != null) popupRoot.gameObject.SetActive(false);
        if (lobbyCanvasGroup != null) lobbyCanvasGroup.interactable = previousInteractable;
        if (EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(colorButton.gameObject);
        }
    }

    private void Save()
    {
        if (NetworkManager.Singleton != null && PlayerNicknamePreferences.HasPendingSave(NetworkManager.Singleton))
            return;

        string normalized;
        if (!PlayerNicknameRoster.TryNormalizeName(nameInput.text, out normalized))
        {
            feedbackText.text = "Use up to 20 letters, numbers, spaces, - or _.";
            return;
        }

        if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsConnectedClient || roster == null)
        {
            feedbackText.text = "Waiting for the room connection.";
            return;
        }

        feedbackText.text = "Saving...";
        preferences.SaveConfirmed -= OnSaveConfirmed;
        preferences.SaveConfirmed += OnSaveConfirmed;
        preferences.SaveProfile(normalized, draftColor, NetworkManager.Singleton);
        if (PlayerNicknamePreferences.HasPendingSave(NetworkManager.Singleton))
        {
            nameInput.interactable = false;
            colorButton.interactable = false;
            saveButton.interactable = false;
        }
    }

    private void OnSaveConfirmed(bool accepted)
    {
        feedbackText.text = accepted ? "Saved." : "Could not save your profile.";
        bool connected = NetworkManager.Singleton != null && NetworkManager.Singleton.IsConnectedClient && roster != null;
        nameInput.interactable = connected;
        colorButton.interactable = connected;
        saveButton.interactable = connected;
    }

    private void OnDraftColorSelected(Color color)
    {
        draftColor = color;
        draftSwatch.color = color;
    }

    private void OnProfilesChanged()
    {
        if (roomManager != null) roomManager.RefreshNicknameSlots();
    }

    private TMP_InputField CreateInputField(Transform parent)
    {
        GameObject root = CreateRect("PlayerNicknameInput", parent);
        Image background = root.AddComponent<Image>();
        background.color = new Color(.075f, .09f, .105f, 1f);
        TMP_InputField input = root.AddComponent<TMP_InputField>();
        GameObject textArea = CreateRect("Text Area", root.transform);
        RectTransform areaRect = textArea.GetComponent<RectTransform>();
        areaRect.anchorMin = Vector2.zero;
        areaRect.anchorMax = Vector2.one;
        areaRect.offsetMin = new Vector2(10f, 5f);
        areaRect.offsetMax = new Vector2(-10f, -5f);
        textArea.AddComponent<RectMask2D>();
        TextMeshProUGUI text = CreateText(textArea.transform, string.Empty, 20f);
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = Vector2.zero;
        text.rectTransform.offsetMax = Vector2.zero;
        TextMeshProUGUI placeholder = CreateText(textArea.transform, "Player name", 20f);
        placeholder.color = new Color(.55f, .58f, .62f, 1f);
        placeholder.fontStyle = FontStyles.Italic;
        placeholder.rectTransform.anchorMin = Vector2.zero;
        placeholder.rectTransform.anchorMax = Vector2.one;
        placeholder.rectTransform.offsetMin = Vector2.zero;
        placeholder.rectTransform.offsetMax = Vector2.zero;
        input.textViewport = areaRect;
        input.textComponent = text;
        input.placeholder = placeholder;
        input.characterLimit = 20;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.contentType = TMP_InputField.ContentType.Custom;
        input.onValidateInput += ValidateNameCharacter;
        input.onSubmit.AddListener(_ => Save());
        return input;
    }

    private static char ValidateNameCharacter(string text, int index, char added) =>
        char.IsLetterOrDigit(added) || added == ' ' || added == '-' || added == '_' ? added : '\0';

    private Button CreateButton(Transform parent, string label, float width, float height)
    {
        GameObject buttonObject = CreateRect(label + "Button", parent);
        Image image = buttonObject.AddComponent<Image>();
        image.color = new Color(.15f, .36f, .5f, 1f);
        Button button = buttonObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        RectTransform rect = buttonObject.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(width, height);
        TextMeshProUGUI text = CreateText(buttonObject.transform, label, 19f);
        text.alignment = TextAlignmentOptions.Center;
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = Vector2.zero;
        text.rectTransform.offsetMax = Vector2.zero;
        return button;
    }

    private Image CreateImage(Transform parent, Color color)
    {
        GameObject imageObject = CreateRect("ColorSwatch", parent);
        Image image = imageObject.AddComponent<Image>();
        image.color = color;
        return image;
    }

    private TextMeshProUGUI CreateText(Transform parent, string value, float fontSize)
    {
        GameObject textObject = CreateRect("Text", parent);
        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        text.text = value;
        text.fontSize = fontSize;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    private GameObject CreateRect(string name, Transform parent)
    {
        GameObject child = new GameObject(name, typeof(RectTransform));
        child.transform.SetParent(parent, false);
        return child;
    }

    public static Rect CalculateNicknameRowRect(Rect playerSlotsBounds) =>
        new Rect(-NicknameRowWidth * .5f, playerSlotsBounds.min.y - NicknameRowGap - NicknameRowHeight,
            NicknameRowWidth, NicknameRowHeight);
}
