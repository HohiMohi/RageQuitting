using Unity.Netcode;
using UnityEngine;

public partial class PlayerActionController
{
    private uint submittedPilotWhooshSequence;
    private uint lastServerPilotWhooshSequence;
    private double nextPilotWhooshTime;
    private double nextPilotContactTime;
    private const float PilotContactRange = 12f;
    internal void ResetPilotAudioNetworkState()
    {
        submittedPilotWhooshSequence = 0;
        lastServerPilotWhooshSequence = 0;
        nextPilotWhooshTime = 0d;
        nextPilotContactTime = 0d;
    }
    private static bool IsPilotTool(EquippableItemType type) =>
        type == EquippableItemType.Axe || type == EquippableItemType.IndustrialHammer
        || type == EquippableItemType.Pickaxe || type == EquippableItemType.Shovel
        || type == EquippableItemType.Wrench || type == EquippableItemType.Crowbar;
    internal bool HasConfiguredPilotAudio(EquippableItemSO item) =>
        _toolActionAudioPilot != null && _toolActionAudioPilot.IsConfiguredFor(item);

    internal bool TryAcceptPilotContact(ulong sender, int requestedItemType, ActionImpactSurfaceType surface,
        Vector3 position, out EquippableItemType acceptedItemType)
    {
        acceptedItemType = EquippableItemType.None;
        NetworkManager manager = NetworkManager;
        if (manager == null || !manager.IsServer || !IsSpawned || sender != OwnerClientId
            || IsWorldActionBlocked(sender) || !IsFinite(position)
            || surface == ActionImpactSurfaceType.Flesh || (int)surface < 0 || (int)surface > (int)ActionImpactSurfaceType.Flesh
            || _inventory == null || _toolActionAudioPilot == null) return false;
        EquippableItemSO item = _inventory.GetSelectedItemForServerValidation();
        if (item == null || (int)item.itemType != requestedItemType || !IsPilotTool(item.itemType)
            || !_toolActionAudioPilot.IsConfiguredFor(item)) return false;
        float range = Mathf.Min(PilotContactRange, item.actionRange + serverActionRangeTolerance + 2f);
        if ((position - transform.position).sqrMagnitude > range * range
            || manager.ServerTime.Time < nextPilotContactTime) return false;
        nextPilotContactTime = manager.ServerTime.Time + 0.04d;
        acceptedItemType = item.itemType;
        return true;
    }

    private void PlayPilotWhooshAtStrike(EquippableItemSO item)
    {
        if (item == null || _toolActionAudioPilot == null) return;
        NetworkManager manager = NetworkManager;
        if (manager == null || !manager.IsListening)
        {
            _toolActionAudioPilot.PlayWhoosh(item);
            return;
        }
        if (!IsOwner) return;
        uint sequence = unchecked(++submittedPilotWhooshSequence);
        if (sequence == 0) sequence = unchecked(++submittedPilotWhooshSequence);
        _toolActionAudioPilot.PlayWhoosh(item);
        if (IsServer)
            AcceptPilotWhoosh(OwnerClientId, (int)item.itemType, sequence);
        else
            RequestPilotWhooshServerRpc((int)item.itemType, sequence);
    }

    private bool PlayPilotContact(EquippableItemSO item, ActionImpactSurfaceType surface, Vector3 position,
        bool progressed)
    {
        if (item == null || _toolActionAudioPilot == null
            || surface == ActionImpactSurfaceType.Flesh || (int)surface < 0 || (int)surface > (int)ActionImpactSurfaceType.Flesh) return false;
        NetworkManager manager = NetworkManager;
        if (manager == null || !manager.IsListening)
        {
            return _toolActionAudioPilot.PlayContact(item, surface, position, progressed);
        }
        if (!IsOwner) return false;
        return _toolActionAudioPilot.PlayContact(item, surface, position, false);
    }

    internal bool PlayRelayedPilotContact(int itemType, ActionImpactSurfaceType surface, Vector3 position)
    {
        if (_inventory == null || _toolActionAudioPilot == null || !IsFinite(position)) return false;
        EquippableItemSO item = _inventory.GetEquippableItemSO((EquippableItemType)itemType);
        return item != null && item.itemType == (EquippableItemType)itemType
            && _toolActionAudioPilot.PlayContact(item, surface, position, false);
    }

    [ServerRpc(Delivery = RpcDelivery.Unreliable)]
    private void RequestPilotWhooshServerRpc(int itemType, uint sequence, ServerRpcParams rpc = default)
    {
        AcceptPilotWhoosh(rpc.Receive.SenderClientId, itemType, sequence);
    }

    private void AcceptPilotWhoosh(ulong sender, int itemType, uint sequence)
    {
        NetworkManager manager = NetworkManager;
        if (manager == null || !manager.IsServer || sender != OwnerClientId || sequence == 0
            || !IsNewerRequestSequence(sequence, lastServerPilotWhooshSequence)
            || IsWorldActionBlocked(sender) || _inventory == null) return;
        EquippableItemSO equipped = _inventory.GetSelectedItemForServerValidation();
        if (equipped == null || (int)equipped.itemType != itemType
            || !IsPilotTool(equipped.itemType)
            || _toolActionAudioPilot == null || !_toolActionAudioPilot.IsConfiguredFor(equipped)) return;
        if (manager.ServerTime.Time < nextPilotWhooshTime) return;
        lastServerPilotWhooshSequence = sequence;
        nextPilotWhooshTime = manager.ServerTime.Time + 0.04d;
        PilotWhooshClientRpc(itemType, new ClientRpcParams
        {
            Send = new ClientRpcSendParams { TargetClientIds = GetPilotRecipients(sender) }
        });
    }

    [ClientRpc(Delivery = RpcDelivery.Unreliable)]
    private void PilotWhooshClientRpc(int itemType, ClientRpcParams rpc = default)
    {
        if (IsOwner || _toolActionAudioPilot == null || _inventory == null) return;
        EquippableItemSO item = _inventory.GetEquippableItemSO((EquippableItemType)itemType);
        if (item != null) _toolActionAudioPilot.PlayRemoteWhoosh(item, transform.position);
    }

    internal void EmitPilotProgressAccentServer(EquippableItemType itemType, ActionImpactSurfaceType surface,
        Vector3 position)
    {
        NetworkManager manager = NetworkManager;
        if (manager == null || !manager.IsServer || !IsSpawned || !IsPilotTool(itemType)
            || surface == ActionImpactSurfaceType.Flesh || (int)surface < 0 || (int)surface > (int)ActionImpactSurfaceType.Flesh
            || !IsFinite(position) || _toolActionAudioPilot == null
            || !_toolActionAudioPilot.IsConfiguredForType(itemType)) return;
        PilotProgressAccentClientRpc((int)itemType, (int)surface, position);
    }

    internal bool EmitPilotProgressAccentOffline(EquippableItemType itemType, ActionImpactSurfaceType surface,
        Vector3 position)
    {
        NetworkManager manager = NetworkManager;
        if (manager != null && manager.IsListening || !IsFinite(position) || _inventory == null
            || _toolActionAudioPilot == null || !IsPilotTool(itemType)) return false;
        EquippableItemSO item = _inventory.GetCurrentSelectedItem();
        return item != null && item.itemType == itemType
            && _toolActionAudioPilot.PlayProgressAccent(item, surface, position);
    }

    [ClientRpc]
    private void PilotProgressAccentClientRpc(int itemType, int surface, Vector3 position)
    {
        if (_toolActionAudioPilot == null || _inventory == null) return;
        EquippableItemSO item = _inventory.GetEquippableItemSO((EquippableItemType)itemType);
        if (item != null) _toolActionAudioPilot.PlayProgressAccent(item, (ActionImpactSurfaceType)surface, position);
    }

    private ulong[] GetPilotRecipients(ulong actor)
    {
        var clients = new System.Collections.Generic.List<ulong>();
        foreach (ulong clientId in NetworkManager.ConnectedClientsIds)
            if (clientId != actor) clients.Add(clientId);
        return clients.ToArray();
    }
}
