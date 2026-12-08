using TMPro;
using Unity.Netcode;
using UnityEngine;

[DisallowMultipleComponent]
public class PlayerNicknameLabel : MonoBehaviour
{
    [SerializeField] private TMP_FontAsset fontAsset;
    [SerializeField] private Material outlineMaterial;
    [SerializeField] private float worldHeightOffset = 0.25f;
    [SerializeField] private float hideDistance = 25f;

    private TMP_Text label;
    private Transform anchor;
    private PlayerNetworkSetup playerSetup;
    private PlayerNicknameRoster roster;
    private NetworkManager boundNetworkManager;
    private float resolvedHeightOffset;
    private bool anchorResolved;
    private bool networkPlayerSpawned;
    private bool isNetworkClient;
    private bool isLocalOwner;

    protected void Awake()
    {
        playerSetup = GetComponentInParent<PlayerNetworkSetup>();
        if (playerSetup == null)
        {
            enabled = false;
            return;
        }

        resolvedHeightOffset = worldHeightOffset;
    }

    public void OnPlayerNetworkSpawn(PlayerNetworkSetup setup, bool isClient, bool isOwner)
    {
        playerSetup = setup;
        networkPlayerSpawned = true;
        isNetworkClient = isClient;
        isLocalOwner = isOwner;
        if (!isNetworkClient || isLocalOwner)
        {
            return;
        }

        ResolveAnchor();
        CreateLabel();
        PlayerNicknamePreferences.ShowNicknameVisibilityChanged += OnVisibilityPreferenceChanged;
        TryBindRoster();
    }

    public void OnPlayerNetworkDespawn()
    {
        networkPlayerSpawned = false;
        UnbindRoster();
        PlayerNicknamePreferences.ShowNicknameVisibilityChanged -= OnVisibilityPreferenceChanged;
        if (label != null) label.enabled = false;
    }

    protected void OnDisable()
    {
        UnbindRoster();
    }

    protected void LateUpdate()
    {
        if (!networkPlayerSpawned || !isNetworkClient || isLocalOwner)
        {
            if (label != null) label.enabled = false;
            return;
        }

        Camera camera = Camera.main;
        if (camera == null || label == null || anchor == null)
        {
            if (label != null) label.enabled = false;
            if (anchor == null && networkPlayerSpawned && isNetworkClient && !isLocalOwner) ResolveAnchor();
            return;
        }

        if (roster == null || boundNetworkManager == null)
        {
            TryBindRoster();
        }

        label.transform.position = anchor.position + Vector3.up * resolvedHeightOffset;
        LookAtCamera.FaceCamera(label.transform, camera, LookAtCamera.FacingMode.LookAtInverted);
        float distanceSquared = (camera.transform.position - label.transform.position).sqrMagnitude;
        label.enabled = networkPlayerSpawned && isNetworkClient && !isLocalOwner && PlayerNicknamePreferences.ShowPlayerNicknamesGlobally
            && distanceSquared <= hideDistance * hideDistance;
    }

    private void CreateLabel()
    {
        if (label != null) return;

        GameObject textObject = new GameObject("Player Nickname", typeof(TextMeshPro));
        textObject.transform.SetParent(transform, false);
        label = textObject.GetComponent<TextMeshPro>();
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = 3f;
        label.text = string.Empty;
        label.richText = false;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        if (fontAsset != null) label.font = fontAsset;
        if (outlineMaterial != null) label.fontMaterial = outlineMaterial;
        label.enabled = false;
    }

    private void ResolveAnchor()
    {
        if (anchorResolved || playerSetup == null) return;
        Animator animator = playerSetup.PlayerBodyVisual != null
            ? playerSetup.PlayerBodyVisual.GetComponentInChildren<Animator>(true) : null;
        if (animator != null && animator.isHuman)
        {
            anchor = animator.GetBoneTransform(HumanBodyBones.Head);
        }

        if (anchor != null)
        {
            resolvedHeightOffset = worldHeightOffset;
            anchorResolved = true;
            return;
        }

        CharacterController controller = playerSetup.GetComponent<CharacterController>();
        anchor = playerSetup.PlayerBodyVisual != null ? playerSetup.PlayerBodyVisual.transform : playerSetup.transform;
        resolvedHeightOffset = worldHeightOffset + (controller != null
            ? controller.center.y + controller.height * 0.5f : 1.8f);
        anchorResolved = true;
    }

    private void TryBindRoster()
    {
        if (playerSetup == null || !networkPlayerSpawned || !isNetworkClient || isLocalOwner)
        {
            return;
        }

        NetworkManager candidateManager = playerSetup.NetworkManager;
        PlayerNicknameRoster candidateRoster = PlayerNicknamePreferences.FindRoster(candidateManager);
        if (candidateRoster == roster && candidateManager == boundNetworkManager)
        {
            RefreshText();
            return;
        }

        UnbindRoster();
        boundNetworkManager = candidateManager;
        roster = candidateRoster;
        if (roster != null)
        {
            roster.ProfilesChanged += RefreshText;
            RefreshText();
        }
    }

    private void UnbindRoster()
    {
        if (roster != null) roster.ProfilesChanged -= RefreshText;
        roster = null;
        boundNetworkManager = null;
    }

    private void RefreshText()
    {
        if (roster == null || label == null || playerSetup == null) return;
        label.text = roster.GetDisplayName(playerSetup.OwnerClientId);
        if (roster.TryGetProfile(playerSetup.OwnerClientId, out PlayerNicknameProfile profile))
        {
            label.color = profile.Color;
        }
    }

    private void OnVisibilityPreferenceChanged()
    {
        if (label != null && !PlayerNicknamePreferences.ShowPlayerNicknamesGlobally) label.enabled = false;
    }
}
