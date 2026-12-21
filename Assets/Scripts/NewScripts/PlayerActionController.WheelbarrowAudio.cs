using Unity.Netcode;
using UnityEngine;

public partial class PlayerActionController
{
    private double nextServerWheelbarrowImpactTime;
    private void ResetWheelbarrowAudioNetworkState() => nextServerWheelbarrowImpactTime = 0d;

    public static bool IsWheelbarrowImpactTool(EquippableItemType type) =>
        IsPilotTool(type) || type == EquippableItemType.Hammer || type == EquippableItemType.Weapon;

    // Returns true when the nearest solid is the cart, including rejected tool attempts.
    private bool TryHandleWheelbarrowImpact(EquippableItemSO item, out bool accepted, out WheelbarrowController cart)
    {
        accepted = false;
        cart = null;
        if (_playerInteraction == null || !_playerInteraction.TryGetAimRay(out Ray ray) ||
            !TryFindNearestSolidHit(ray, _playerInteraction.InteractionDistance, out RaycastHit hit)) return false;
        cart = hit.collider.GetComponentInParent<WheelbarrowController>();
        if (cart == null) return false;
        if (item == null || !IsWheelbarrowImpactTool(item.itemType) ||
            !IsImpactPointInActionVolume(hit.point, item.actionRange)) return true;

        NetworkManager manager = NetworkManager;
        if (manager == null || !manager.IsListening)
        {
            cart.EmitConfirmedAudio(WheelbarrowAudioCue.ToolHit);
            accepted = true;
        }
        else if (IsSpawned && IsOwner && cart.NetworkObject != null && cart.NetworkObject.IsSpawned)
        {
            if (IsServer)
                accepted = AcceptWheelbarrowImpact(OwnerClientId, cart.NetworkObjectId, (int)item.itemType, ray.origin, ray.direction);
            else
            {
                RequestWheelbarrowImpactServerRpc(cart.NetworkObjectId, (int)item.itemType, ray.origin, ray.direction);
                accepted = true;
            }
        }
        return true;
    }

    [ServerRpc]
    private void RequestWheelbarrowImpactServerRpc(ulong cartId, int itemType, Vector3 origin, Vector3 direction,
        ServerRpcParams rpc = default)
    {
        AcceptWheelbarrowImpact(rpc.Receive.SenderClientId, cartId, itemType, origin, direction);
    }

    private bool AcceptWheelbarrowImpact(ulong sender, ulong cartId, int itemType, Vector3 origin, Vector3 direction)
    {
        NetworkManager manager = NetworkManager;
        if (manager == null || !manager.IsListening || !manager.IsServer || !IsSpawned || sender != OwnerClientId ||
            IsWorldActionBlocked(sender) || IsDowned() || _concreteTrap != null && _concreteTrap.IsTrapped ||
            serverCrowbarNail != null || _inventory == null || _playerInteraction == null ||
            !IsFinite(origin) || !IsFinite(direction)) return false;
        EquippableItemSO item = _inventory.GetSelectedItemForServerValidation();
        if (item == null || (int)item.itemType != itemType || !IsWheelbarrowImpactTool(item.itemType)) return false;
        float length = direction.magnitude;
        if (length < 0.95f || length > 1.05f || !IsTrustedMountingNailAimOrigin(origin, direction / length)) return false;
        Ray ray = new Ray(origin, direction / length);
        float range = _playerInteraction.InteractionDistance;
        if (!TryFindNearestSolidHit(ray, range, out RaycastHit hit) ||
            !IsImpactPointInActionVolume(hit.point, item.actionRange + serverActionRangeTolerance)) return false;
        WheelbarrowController cart = hit.collider.GetComponentInParent<WheelbarrowController>();
        if (cart == null || cart.NetworkObject == null || !cart.NetworkObject.IsSpawned || cart.NetworkObjectId != cartId)
            return false;
        double now = manager.ServerTime.Time;
        if (now < nextServerWheelbarrowImpactTime) return false;
        nextServerWheelbarrowImpactTime = now + GetMinimumCombatImpactInterval(item);
        cart.EmitConfirmedAudio(WheelbarrowAudioCue.ToolHit);
        return true;
    }
}
