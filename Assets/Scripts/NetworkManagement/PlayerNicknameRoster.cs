using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

public class PlayerNicknameRoster : NetworkBehaviour
{
    private readonly NetworkList<PlayerNicknameProfile> profiles = new();
    private readonly HashSet<ulong> submittedThisSession = new();
    private bool callbacksRegistered;
    private bool publishedLocalProfile;
    private double nextPendingCheck;

    public event Action ProfilesChanged;

    public override void OnNetworkSpawn()
    {
        profiles.OnListChanged += OnProfilesChanged;
        callbacksRegistered = true;
        if (NetworkManager != null)
        {
            NetworkManager.OnClientConnectedCallback += OnClientConnected;
            NetworkManager.OnClientDisconnectCallback += OnClientDisconnected;
            if (IsServer)
            {
                foreach (ulong clientId in NetworkManager.ConnectedClientsIds)
                {
                    EnsureProfile(clientId);
                }
            }

            TryPublishLocalProfile();
        }

        ProfilesChanged?.Invoke();
    }

    public override void OnNetworkDespawn()
    {
        if (callbacksRegistered)
        {
            profiles.OnListChanged -= OnProfilesChanged;
            callbacksRegistered = false;
        }

        if (NetworkManager != null)
        {
            NetworkManager.OnClientConnectedCallback -= OnClientConnected;
            NetworkManager.OnClientDisconnectCallback -= OnClientDisconnected;
        }

        submittedThisSession.Clear();
        publishedLocalProfile = false;
        if (NetworkManager != null && NetworkManager.IsClient)
            PlayerNicknamePreferences.NotifyPendingProfileTimeoutOrDisconnect(NetworkManager, true);
        ProfilesChanged = null;
        base.OnNetworkDespawn();
    }

    public bool TryGetProfile(ulong clientId, out PlayerNicknameProfile profile)
    {
        for (int i = 0; i < profiles.Count; i++)
        {
            if (profiles[i].ClientId == clientId)
            {
                profile = profiles[i];
                return true;
            }
        }

        profile = default;
        return false;
    }

    public string GetDisplayName(ulong clientId)
    {
        if (!TryGetProfile(clientId, out PlayerNicknameProfile profile) || string.IsNullOrWhiteSpace(profile.Name.ToString()))
        {
            return clientId == NetworkManager.ServerClientId ? "Host" : $"Player {clientId}";
        }

        return profile.Name.ToString();
    }

    public void SubmitLocalProfile(string name, Color color)
    {
        if (!IsSpawned || NetworkManager == null || !NetworkManager.IsListening || !NetworkManager.IsClient)
        {
            return;
        }

        string normalized;
        if (!TryNormalizeName(name, out normalized))
        {
            return;
        }

        byte red = PlayerNicknameProfile.ToByte(color.r);
        byte green = PlayerNicknameProfile.ToByte(color.g);
        byte blue = PlayerNicknameProfile.ToByte(color.b);
        SubmitProfileRpc(new FixedString64Bytes(normalized), red, green, blue);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void SubmitProfileRpc(FixedString64Bytes submittedName, byte red, byte green, byte blue, RpcParams rpcParams = default)
    {
        if (!IsServer || NetworkManager == null)
        {
            return;
        }

        ulong senderId = rpcParams.Receive.SenderClientId;
        if (!NetworkManager.ConnectedClients.ContainsKey(senderId)
            || (submittedThisSession.Contains(senderId) && !IsLobbyActive()))
        {
            return;
        }

        if (!TryNormalizeName(submittedName.ToString(), out string normalized) || !IsAllowedColor(red, green, blue))
        {
            return;
        }

        PlayerNicknameProfile profile = new(senderId, normalized, new Color32(red, green, blue, 255));
        int index = FindProfileIndex(senderId);
        if (index >= 0 && profiles[index] == profile)
        {
            submittedThisSession.Add(senderId);
            return;
        }

        if (index >= 0)
        {
            profiles[index] = profile;
        }
        else
        {
            profiles.Add(profile);
        }

        submittedThisSession.Add(senderId);
    }

    public static bool TryNormalizeName(string source, out string normalized)
    {
        normalized = (source ?? string.Empty).Trim();
        foreach (char character in normalized)
        {
            if (!char.IsLetterOrDigit(character) && character != ' ' && character != '-' && character != '_')
            {
                return false;
            }
        }

        return normalized.Length <= 20;
    }

    public static Color ColorFromHueSaturation(float hue, float saturation)
    {
        Color color = Color.HSVToRGB(Mathf.Repeat(hue, 1f), Mathf.Clamp(saturation, 0f, 0.8f), 1f);
        return new Color(
            PlayerNicknameProfile.ToByte(color.r) / 255f,
            PlayerNicknameProfile.ToByte(color.g) / 255f,
            PlayerNicknameProfile.ToByte(color.b) / 255f,
            1f);
    }

    private static bool IsAllowedColor(byte red, byte green, byte blue)
    {
        Color.RGBToHSV(new Color32(red, green, blue, 255), out _, out float saturation, out float value);
        return value >= 0.999f && saturation <= 0.805f;
    }

    private static bool IsLobbyActive() => SceneManager.GetActiveScene().name == "MultiplayerStartScene";

    private void EnsureProfile(ulong clientId)
    {
        if (FindProfileIndex(clientId) >= 0)
        {
            return;
        }

        profiles.Add(new PlayerNicknameProfile(clientId, string.Empty, Color.white));
    }

    private int FindProfileIndex(ulong clientId)
    {
        for (int i = 0; i < profiles.Count; i++)
        {
            if (profiles[i].ClientId == clientId)
            {
                return i;
            }
        }

        return -1;
    }

    private void OnClientDisconnected(ulong clientId)
    {
        if (!IsServer) return;
        int index = FindProfileIndex(clientId);
        if (index >= 0)
        {
            profiles.RemoveAt(index);
        }

        submittedThisSession.Remove(clientId);
        if (NetworkManager != null && clientId == NetworkManager.LocalClientId)
            PlayerNicknamePreferences.NotifyPendingProfileTimeoutOrDisconnect(NetworkManager, true);
    }

    private void OnClientConnected(ulong clientId)
    {
        if (IsServer)
        {
            EnsureProfile(clientId);
        }

        if (NetworkManager != null && NetworkManager.IsClient && clientId == NetworkManager.LocalClientId)
        {
            TryPublishLocalProfile();
        }
    }

    private void TryPublishLocalProfile()
    {
        if (publishedLocalProfile || NetworkManager == null || !NetworkManager.IsConnectedClient)
        {
            return;
        }

        publishedLocalProfile = true;
        PlayerNicknamePreferences.PublishSavedProfile(this, NetworkManager);
    }

    private void OnProfilesChanged(NetworkListEvent<PlayerNicknameProfile> changeEvent)
    {
        ProfilesChanged?.Invoke();
        if (NetworkManager != null && NetworkManager.IsClient
            && TryGetProfile(NetworkManager.LocalClientId, out PlayerNicknameProfile profile))
        {
            PlayerNicknamePreferences.NotifyAcceptedProfile(NetworkManager, profile);
        }
    }

    protected void Update()
    {
        if (NetworkManager == null || !NetworkManager.IsClient || Time.realtimeSinceStartupAsDouble < nextPendingCheck) return;
        nextPendingCheck = Time.realtimeSinceStartupAsDouble + 0.5d;
        PlayerNicknamePreferences.NotifyPendingProfileTimeoutOrDisconnect(NetworkManager, false);
    }
}
