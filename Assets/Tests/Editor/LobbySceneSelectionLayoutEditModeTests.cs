using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class LobbySceneSelectionLayoutEditModeTests
{
    private const string LobbyScenePath = "Assets/Scenes/MultiplayerStartScene.unity";
    private const string ActionGroupName = "SceneSelectionButtonStack";
    private const string LobbyFontPath = "Assets/Art/UI/MultiplayerLobby/Fonts/Ribeye SDF.asset";
    private static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);
    private static readonly Vector2[] ScreenSizes =
    {
        new Vector2(1920f, 1080f), new Vector2(2560f, 1080f), new Vector2(1280f, 1024f)
    };

    private Scene previewScene;

    [SetUp]
    public void SetUp()
    {
        previewScene = EditorSceneManager.OpenPreviewScene(LobbyScenePath);
        Assert.That(previewScene.IsValid() && previewScene.isLoaded, Is.True,
            "The saved lobby scene must load into an isolated preview scene.");
    }

    [TearDown]
    public void TearDown()
    {
        if (previewScene.IsValid() && previewScene.isLoaded)
            EditorSceneManager.ClosePreviewScene(previewScene);
    }

    [Test]
    public void SceneButtonsUseOneVerticalNonOverlappingStackInsideLobbyPanel()
    {
        Transform panel = Find(previewScene, "LobbyPanel");
        Transform stack = panel.Find(ActionGroupName);
        Assert.That(stack, Is.Not.Null, "The scene selection controls must share a dedicated layout group.");

        Type verticalLayoutGroupType = RequireType("UnityEngine.UI.VerticalLayoutGroup, UnityEngine.UI");
        Component layout = stack.GetComponent(verticalLayoutGroupType);
        Assert.That(layout, Is.Not.Null);
        Assert.That(ReadProperty<float>(layout, "spacing"), Is.EqualTo(12f));
        Assert.That(ReadProperty<bool>(layout, "childControlWidth"), Is.True);
        Assert.That(ReadProperty<bool>(layout, "childControlHeight"), Is.True);
        Assert.That(ReadProperty<bool>(layout, "childForceExpandWidth"), Is.False);
        Assert.That(ReadProperty<bool>(layout, "childForceExpandHeight"), Is.False);

        string[] expectedNames =
        {
            "StartFppSceneButton",
            "StartTutorialSceneButton",
            "StartDeckAreaSceneButton"
        };
        Transform[] buttons = stack.Cast<Transform>().ToArray();
        Assert.That(buttons.Select(button => button.name), Is.EqualTo(expectedNames));

        Type layoutElementType = RequireType("UnityEngine.UI.LayoutElement, UnityEngine.UI");
        var panelRect = (RectTransform)panel;
        var stackRect = (RectTransform)stack;
        Assert.That(panelRect.anchorMin.y, Is.EqualTo(0f));
        Assert.That(panelRect.anchorMax.y, Is.EqualTo(1f));
        Assert.That(panelRect.sizeDelta.y, Is.EqualTo(0f),
            "LobbyPanel must follow the Canvas height as the aspect ratio changes.");

        Transform canvas = panel.parent;
        RectTransform canvasRect = PrepareControlledCanvas(canvas);

        foreach (Vector2 aspect in ScreenSizes)
        {
            Vector2 logicalSize = ExpandedLogicalSize(aspect);
            float logicalHeight = logicalSize.y;
            canvasRect.sizeDelta = logicalSize;
            RebuildLayout(stackRect);
            Assert.That(canvasRect.rect.height, Is.EqualTo(logicalHeight).Within(0.01f));
            Assert.That(panelRect.rect.height, Is.EqualTo(logicalHeight).Within(0.01f),
                "The stretched LobbyPanel must match the controlled Canvas height.");

            Rect stackBounds = GetRectInLocalSpace(panelRect, stackRect);
            AssertRectContained(panelRect.rect, stackBounds,
                $"The complete section must fit LobbyPanel at {aspect.x:0}×{aspect.y:0}.");
            AssertRectContained(canvasRect.rect, stackBounds,
                $"The complete section must fit Canvas at {aspect.x:0}×{aspect.y:0}.");

            foreach (string lobbyContentName in new[]
            {
                "PlayerSlotsContainer", "LobbyTitleText", "LobbyCodeText", "CopyCodeButton",
                "LeaveRoomButton", "LobbyBackButton"
            })
            {
                Rect lobbyContent = GetRectInLocalSpace(panelRect,
                    (RectTransform)Find(previewScene, lobbyContentName));
                Assert.That(stackBounds.Overlaps(lobbyContent), Is.False,
                    $"The scene selection stack must not overlap {lobbyContentName} at {aspect.x:0}×{aspect.y:0}.");
            }

            var localRects = new Rect[buttons.Length];
            for (int i = 0; i < buttons.Length; i++)
            {
                var buttonRect = (RectTransform)buttons[i];
                Component element = buttonRect.GetComponent(layoutElementType);
                Assert.That(element, Is.Not.Null, $"{buttons[i].name} needs a LayoutElement.");
                Assert.That(ReadProperty<float>(element, "preferredWidth"), Is.EqualTo(340f));
                Assert.That(ReadProperty<float>(element, "preferredHeight"), Is.EqualTo(110f));
                localRects[i] = GetRectInLocalSpace(panelRect, buttonRect);
                AssertRectContained(panelRect.rect, localRects[i],
                    $"{buttons[i].name} must fit LobbyPanel at {aspect.x:0}×{aspect.y:0}.");
                AssertRectContained(canvasRect.rect, localRects[i],
                    $"{buttons[i].name} must fit Canvas at {aspect.x:0}×{aspect.y:0}.");
                AssertRectContained(stackBounds, localRects[i],
                    $"{buttons[i].name} must fit the layout stack at {aspect.x:0}×{aspect.y:0}.");
            }

            for (int i = 0; i < localRects.Length; i++)
            for (int j = i + 1; j < localRects.Length; j++)
                Assert.That(localRects[i].Overlaps(localRects[j]), Is.False,
                    $"{buttons[i].name} and {buttons[j].name} must not overlap at {aspect.x:0}×{aspect.y:0}.");
        }

    }

    [Test]
    public void SavedLobbySceneKeepsSeparateSceneReferencesAndLabels()
    {
        Transform panel = Find(previewScene, "LobbyPanel");
        Transform tutorialButton = panel.Find(ActionGroupName + "/StartTutorialSceneButton");
        Transform deckButton = panel.Find(ActionGroupName + "/StartDeckAreaSceneButton");
        Assert.That(tutorialButton, Is.Not.Null);
        Assert.That(deckButton, Is.Not.Null);
        Assert.That(tutorialButton, Is.Not.SameAs(deckButton));

        Component roomManager = Find(previewScene, "MultiplayerRoomManager").GetComponent(
            RequireType("MultiplayerRoomManager, Assembly-CSharp"));
        Assert.That(roomManager, Is.Not.Null);
        var roomSerialized = new SerializedObject(roomManager);
        Type buttonType = RequireType("UnityEngine.UI.Button, UnityEngine.UI");
        Component tutorialComponent = tutorialButton.GetComponent(buttonType);
        Component deckComponent = deckButton.GetComponent(buttonType);
        Assert.That(tutorialComponent, Is.Not.Null);
        Assert.That(deckComponent, Is.Not.Null);
        Assert.That(roomSerialized.FindProperty("startTutorialSceneButton").objectReferenceValue,
            Is.SameAs(tutorialComponent));
        Assert.That(roomSerialized.FindProperty("startDeckAreaSceneButton").objectReferenceValue,
            Is.SameAs(deckComponent));

        Assert.That(ReadLabel(tutorialButton), Is.EqualTo("Tutorial"));
        Assert.That(ReadLabel(deckButton), Is.EqualTo("Tutorial — cięcie płyt"));
        UnityEngine.Object font = ReadProperty<UnityEngine.Object>(FindText(deckButton), "font");
        Assert.That(AssetDatabase.GetAssetPath(font), Is.EqualTo(LobbyFontPath));
        MethodInfo hasCharacters = font.GetType().GetMethod("HasCharacters", new[] { typeof(string) });
        Assert.That(hasCharacters, Is.Not.Null);
        Assert.That((bool)hasCharacters.Invoke(font, new object[] { "ąćęłńóśźżĄĆĘŁŃÓŚŹŻ" }), Is.True,
            "The lobby font must bake Polish glyphs for scene labels and nicknames.");
    }

    [Test]
    public void LobbyCanvasKeepsTheFullFigmaFrameVisibleAndEveryScreenIsWired()
    {
        Transform panel = Find(previewScene, "LobbyPanel");
        Component canvasScaler = panel.parent.GetComponent(RequireType("UnityEngine.UI.CanvasScaler, UnityEngine.UI"));
        Assert.That(ReadProperty<Vector2>(canvasScaler, "referenceResolution"), Is.EqualTo(ReferenceResolution));
        Assert.That(ReadProperty<object>(canvasScaler, "screenMatchMode").ToString(), Is.EqualTo("Expand"),
            "The 1920×1080 Figma frame must stay fully visible on every aspect ratio.");

        var roomSerialized = new SerializedObject(Find(previewScene, "MultiplayerRoomManager")
            .GetComponent(RequireType("MultiplayerRoomManager, Assembly-CSharp")));
        Assert.That(roomSerialized.FindProperty("enterCodePanel").objectReferenceValue,
            Is.SameAs(Find(previewScene, "EnterCodePanel").gameObject));
        foreach (string property in new[]
        {
            "mainPanel", "lobbyPanel", "statusText", "createRoomButton", "enterCodeButton", "mainBackButton",
            "joinCodeInputField", "joinRoomButton", "enterCodeBackButton", "lobbyTitleText", "lobbyCodeText",
            "leaveRoomButton", "lobbyBackButton", "copyCodeButton"
        })
        {
            Assert.That(roomSerialized.FindProperty(property).objectReferenceValue, Is.Not.Null,
                $"MultiplayerRoomManager.{property} must be assigned.");
        }

        Transform enterCodePanel = Find(previewScene, "EnterCodePanel");
        Assert.That(Find(previewScene, "JoinCodeInputField").IsChildOf(enterCodePanel), Is.True);
        Assert.That(Find(previewScene, "JoinRoomButton").IsChildOf(enterCodePanel), Is.True);
        Assert.That(enterCodePanel.gameObject.activeSelf, Is.False, "The enter-code screen opens from the main screen.");
    }

    [Test]
    public void NicknameRosterIsRegisteredAndLobbyWiringTargetsPersistentNetworkRoots()
    {
        Transform lobbyPanel = Find(previewScene, "LobbyPanel");
        Component lobbyUi = lobbyPanel.GetComponent(RequireType("PlayerNicknameLobbyUI, Assembly-CSharp"));
        Assert.That(lobbyUi, Is.Not.Null, "The nickname input and modal controller must be attached to the saved lobby panel.");
        Component roomManager = Find(previewScene, "MultiplayerRoomManager").GetComponent(
            RequireType("MultiplayerRoomManager, Assembly-CSharp"));
        Assert.That(new SerializedObject(lobbyUi).FindProperty("roomManager").objectReferenceValue, Is.SameAs(roomManager),
            "The lobby UI refreshes player rows through the scene's separate MultiplayerRoomManager root.");

        Component spawnManager = Find(previewScene, "NetworkManager").GetComponent(
            RequireType("PlayerSpawnManager, Assembly-CSharp"));
        UnityEngine.Object rosterPrefab = new SerializedObject(spawnManager)
            .FindProperty("playerNicknameRosterPrefab").objectReferenceValue;
        Assert.That(AssetDatabase.GetAssetPath(rosterPrefab), Is.EqualTo("Assets/Prefabs/PlayerNicknameRoster.prefab"));

        Type networkPrefabListType = RequireType("Unity.Netcode.NetworkPrefabsList, Unity.Netcode.Runtime");
        UnityEngine.Object networkPrefabList = AssetDatabase.LoadAssetAtPath("Assets/DefaultNetworkPrefabs.asset", networkPrefabListType);
        Assert.That(networkPrefabList, Is.Not.Null);
        SerializedProperty prefabEntries = new SerializedObject(networkPrefabList).FindProperty("List");
        bool rosterRegistered = false;
        for (int i = 0; i < prefabEntries.arraySize; i++)
            rosterRegistered |= prefabEntries.GetArrayElementAtIndex(i).FindPropertyRelative("Prefab").objectReferenceValue == rosterPrefab;
        Assert.That(rosterRegistered, Is.True,
            "Every peer must have the roster prefab registered before the server spawns it.");

        GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/PlayerNew.prefab");
        Component label = playerPrefab.GetComponent(RequireType("PlayerNicknameLabel, Assembly-CSharp"));
        Assert.That(label, Is.Not.Null, "Remote spawned players need their presentation-only nickname label.");
        var labelSerialized = new SerializedObject(label);
        Assert.That(AssetDatabase.GetAssetPath(labelSerialized.FindProperty("fontAsset").objectReferenceValue),
            Is.EqualTo("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset"));
        Assert.That(AssetDatabase.GetAssetPath(labelSerialized.FindProperty("outlineMaterial").objectReferenceValue),
            Is.EqualTo("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF - Outline.mat"));
    }

    [Test]
    public void NicknameEntryRowFitsBelowPlayerSlotsWithoutCoveringSceneButtons()
    {
        Transform panel = Find(previewScene, "LobbyPanel");
        RectTransform panelRect = (RectTransform)panel;
        RectTransform slots = (RectTransform)panel.Find("PlayerSlotsContainer");
        RectTransform stack = (RectTransform)panel.Find(ActionGroupName);
        RectTransform leaveButton = (RectTransform)panel.Find("LeaveRoomButton");
        Assert.That(leaveButton, Is.Not.Null);
        RectTransform canvasRect = PrepareControlledCanvas(panel.parent);

        Type lobbyUiType = RequireType("PlayerNicknameLobbyUI, Assembly-CSharp");
        MethodInfo calculate = lobbyUiType.GetMethod("CalculateNicknameRowRect", BindingFlags.Public | BindingFlags.Static);
        Assert.That(calculate, Is.Not.Null);

        foreach (Vector2 aspect in ScreenSizes)
        {
            canvasRect.sizeDelta = ExpandedLogicalSize(aspect);
            RebuildLayout(panelRect);
            Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(panelRect, slots);
            Rect slotsBounds = new Rect(bounds.min.x, bounds.min.y, bounds.size.x, bounds.size.y);
            Rect row = (Rect)calculate.Invoke(null, new object[] { slotsBounds });
            Rect buttonStack = GetRectInLocalSpace(panelRect, stack);
            Rect leave = GetRectInLocalSpace(panelRect, leaveButton);
            AssertRectContained(panelRect.rect, row, $"The 600×92 nickname row must fit at {aspect.x:0}×{aspect.y:0}.");
            AssertRectContained(panelRect.rect, leave, $"Leave Room must fit at {aspect.x:0}×{aspect.y:0}.");
            Assert.That(row.Overlaps(slotsBounds), Is.False, "Nickname entry must sit below the connected-player slots.");
            Assert.That(row.Overlaps(buttonStack), Is.False, "Nickname entry must not cover the scene-selection buttons.");
            Assert.That(row.Overlaps(leave), Is.False, "Nickname entry must not cover the Leave Room button.");
        }
    }

    // Disables the CanvasScaler and drives the Canvas size directly, the way CanvasScaler's Expand mode would.
    private static RectTransform PrepareControlledCanvas(Transform canvas)
    {
        Component scaler = canvas.GetComponent(RequireType("UnityEngine.UI.CanvasScaler, UnityEngine.UI"));
        Assert.That(scaler, Is.Not.Null);
        Assert.That(ReadProperty<Vector2>(scaler, "referenceResolution"), Is.EqualTo(ReferenceResolution));
        Canvas canvasComponent = canvas.GetComponent<Canvas>();
        Assert.That(canvasComponent, Is.Not.Null);
        ((Behaviour)scaler).enabled = false;
        canvasComponent.renderMode = RenderMode.WorldSpace;
        var canvasRect = (RectTransform)canvasComponent.transform;
        canvasRect.anchorMin = canvasRect.anchorMax = new Vector2(.5f, .5f);
        canvasRect.pivot = new Vector2(.5f, .5f);
        canvasRect.anchoredPosition = Vector2.zero;
        canvasRect.localScale = Vector3.one;
        return canvasRect;
    }

    private static Vector2 ExpandedLogicalSize(Vector2 screen)
    {
        float scale = Mathf.Min(screen.x / ReferenceResolution.x, screen.y / ReferenceResolution.y);
        return screen / scale;
    }

    private static Rect GetRectInLocalSpace(RectTransform localSpace, RectTransform target)
    {
        Matrix4x4 relativeMatrix = Matrix4x4.identity;
        Transform current = target;
        while (current != localSpace)
        {
            Assert.That(current.parent, Is.Not.Null,
                $"{target.name} must remain a descendant of {localSpace.name}.");
            relativeMatrix = Matrix4x4.TRS(current.localPosition, current.localRotation, current.localScale)
                * relativeMatrix;
            current = current.parent;
        }

        Rect rect = target.rect;
        Vector3[] corners =
        {
            new Vector3(rect.xMin, rect.yMin), new Vector3(rect.xMin, rect.yMax),
            new Vector3(rect.xMax, rect.yMin), new Vector3(rect.xMax, rect.yMax)
        };
        Vector3 first = relativeMatrix.MultiplyPoint3x4(corners[0]);
        Vector2 min = first;
        Vector2 max = first;
        foreach (Vector3 corner in corners.Skip(1))
        {
            Vector3 point = relativeMatrix.MultiplyPoint3x4(corner);
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    private static void AssertRectContained(Rect container, Rect candidate, string message)
    {
        Assert.That(candidate.min.x, Is.GreaterThanOrEqualTo(container.min.x), message);
        Assert.That(candidate.min.y, Is.GreaterThanOrEqualTo(container.min.y), message);
        Assert.That(candidate.max.x, Is.LessThanOrEqualTo(container.max.x), message);
        Assert.That(candidate.max.y, Is.LessThanOrEqualTo(container.max.y), message);
    }

    private static void RebuildLayout(RectTransform rect)
    {
        Type layoutRebuilderType = RequireType("UnityEngine.UI.LayoutRebuilder, UnityEngine.UI");
        MethodInfo forceRebuild = layoutRebuilderType.GetMethod("ForceRebuildLayoutImmediate",
            BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(RectTransform) }, null);
        Assert.That(forceRebuild, Is.Not.Null);
        forceRebuild.Invoke(null, new object[] { rect });
        Canvas.ForceUpdateCanvases();
    }

    private static Transform Find(Scene scene, string name)
    {
        return scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
            .Single(transform => transform.name == name);
    }

    private static string ReadLabel(Transform button)
    {
        return ReadProperty<string>(FindText(button), "text");
    }

    private static Component FindText(Transform button)
    {
        Type textType = RequireType("TMPro.TMP_Text, Unity.TextMeshPro");
        return button.GetComponentInChildren(textType, true);
    }

    private static T ReadProperty<T>(object target, string propertyName)
    {
        PropertyInfo property = target.GetType().GetProperty(propertyName,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.That(property, Is.Not.Null, $"Missing property {propertyName} on {target.GetType().Name}.");
        return (T)property.GetValue(target);
    }

    private static Type RequireType(string assemblyQualifiedName)
    {
        Type type = Type.GetType(assemblyQualifiedName);
        Assert.That(type, Is.Not.Null, $"Could not resolve {assemblyQualifiedName}.");
        return type;
    }
}

