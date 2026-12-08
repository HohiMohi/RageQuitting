using System;
using Unity.Netcode;
using UnityEngine;

public class PlayerNicknamePreferences : MonoBehaviour
{
    private const string NameKey = "player_nickname.name";
    private const string RedKey = "player_nickname.red";
    private const string GreenKey = "player_nickname.green";
    private const string BlueKey = "player_nickname.blue";
    private const string ShowLabelsKey = "player_nickname.show_labels";
    private static bool showLabelsCached;
    private static bool hasLoadedShowLabels;
    private static NetworkManager pendingManager;
    private static PlayerNicknamePreferences pendingObserver;
    private static string pendingPersistentName;
    private static Color pendingPersistentColor;
    private static double pendingDeadline;

    public static event Action ShowNicknameVisibilityChanged;

    public event Action<bool> SaveConfirmed;

    public string SavedName => PlayerPrefs.GetString(NameKey, string.Empty);
    public static bool ShowPlayerNicknamesGlobally
    {
        get
        {
            if (!hasLoadedShowLabels)
            {
                showLabelsCached = PlayerPrefs.GetInt(ShowLabelsKey, 1) != 0;
                hasLoadedShowLabels = true;
            }
            return showLabelsCached;
        }
        set
        {
            PlayerPrefs.SetInt(ShowLabelsKey, value ? 1 : 0);
            PlayerPrefs.Save();
            showLabelsCached = value;
            hasLoadedShowLabels = true;
            ShowNicknameVisibilityChanged?.Invoke();
        }
    }
    public Color SavedColor => new Color(
        PlayerPrefs.GetFloat(RedKey, 1f),
        PlayerPrefs.GetFloat(GreenKey, 1f),
        PlayerPrefs.GetFloat(BlueKey, 1f), 1f);
    public bool ShowPlayerNicknames
    {
        get => PlayerPrefs.GetInt(ShowLabelsKey, 1) != 0;
        set => ShowPlayerNicknamesGlobally = value;
    }

    protected void OnDisable()
    {
        if (pendingObserver == this) pendingObserver = null;
    }

    public void SaveProfile(string name, Color color, NetworkManager networkManager = null)
    {
        PlayerNicknameRoster roster = FindRoster(networkManager);
        if (roster == null)
        {
            SaveConfirmed?.Invoke(false);
            return;
        }

        string normalized;
        if (!PlayerNicknameRoster.TryNormalizeName(name, out normalized))
        {
            SaveConfirmed?.Invoke(false);
            return;
        }

        if (HasPendingSave(roster.NetworkManager)) return;
        Color quantizedColor = Quantize(color);
        if (roster.NetworkManager != null && roster.NetworkManager.IsConnectedClient
            && roster.TryGetProfile(roster.NetworkManager.LocalClientId, out PlayerNicknameProfile accepted)
            && Matches(accepted, normalized, quantizedColor))
        {
            Persist(accepted);
            SaveConfirmed?.Invoke(true);
            return;
        }

        pendingManager = roster.NetworkManager;
        pendingObserver = this;
        pendingPersistentName = normalized;
        pendingPersistentColor = quantizedColor;
        pendingDeadline = Time.realtimeSinceStartupAsDouble + 20d;
        roster.SubmitLocalProfile(normalized, quantizedColor);
    }

    public static void PublishSavedProfile(PlayerNicknameRoster roster, NetworkManager networkManager)
    {
        if (roster == null || networkManager == null || !networkManager.IsClient)
        {
            return;
        }

        string name = PlayerPrefs.GetString(NameKey, string.Empty);
        Color color = new Color(PlayerPrefs.GetFloat(RedKey, 1f), PlayerPrefs.GetFloat(GreenKey, 1f), PlayerPrefs.GetFloat(BlueKey, 1f), 1f);
        roster.SubmitLocalProfile(name, color);
    }

    public static PlayerNicknameRoster FindRoster(NetworkManager networkManager = null)
    {
        if (networkManager == null) networkManager = NetworkManager.Singleton;
        if (networkManager == null || networkManager.SpawnManager == null)
        {
            return null;
        }

        foreach (NetworkObject networkObject in networkManager.SpawnManager.SpawnedObjectsList)
        {
            if (networkObject != null && networkObject.TryGetComponent(out PlayerNicknameRoster roster))
            {
                return roster;
            }
        }

        return null;
    }

    public static void NotifyAcceptedProfile(NetworkManager manager, PlayerNicknameProfile profile)
    {
        if (manager == null || pendingManager != manager || profile.ClientId != manager.LocalClientId
            || !Matches(profile, pendingPersistentName, pendingPersistentColor)) return;

        Persist(profile);
        PlayerNicknamePreferences observer = pendingObserver;
        ClearPending();
        if (observer != null) observer.SaveConfirmed?.Invoke(true);
    }

    public static void NotifyPendingProfileTimeoutOrDisconnect(NetworkManager manager, bool disconnected)
    {
        if (manager == null || pendingManager != manager) return;
        if (!disconnected && Time.realtimeSinceStartupAsDouble < pendingDeadline) return;
        PlayerNicknamePreferences observer = pendingObserver;
        ClearPending();
        if (observer != null) observer.SaveConfirmed?.Invoke(false);
    }

    public static bool HasPendingSave(NetworkManager manager) => manager != null && pendingManager == manager;

    private static bool Matches(PlayerNicknameProfile profile, string name, Color color) => profile.Name.ToString() == name
        && profile.Red == PlayerNicknameProfile.ToByte(color.r)
        && profile.Green == PlayerNicknameProfile.ToByte(color.g)
        && profile.Blue == PlayerNicknameProfile.ToByte(color.b);

    private static void Persist(PlayerNicknameProfile profile)
    {
        PlayerPrefs.SetString(NameKey, profile.Name.ToString());
        PlayerPrefs.SetFloat(RedKey, profile.Red / 255f);
        PlayerPrefs.SetFloat(GreenKey, profile.Green / 255f);
        PlayerPrefs.SetFloat(BlueKey, profile.Blue / 255f);
        PlayerPrefs.Save();
    }

    private static void ClearPending()
    {
        pendingManager = null;
        pendingObserver = null;
        pendingPersistentName = null;
        pendingPersistentColor = Color.white;
        pendingDeadline = 0d;
    }

    private static Color Quantize(Color color) => new(
        PlayerNicknameProfile.ToByte(color.r) / 255f,
        PlayerNicknameProfile.ToByte(color.g) / 255f,
        PlayerNicknameProfile.ToByte(color.b) / 255f,
        1f);
}
