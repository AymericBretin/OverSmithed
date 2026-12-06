using OverSmithed.Core;
using OverSmithed.Interaction;
using OverSmithed.Items;
using Unity.Netcode;
using UnityEngine;

namespace OverSmithed.Counters
{
    /// <summary>
    /// A networked trash bin. The host despawns the item put in it, so the same item disappears on every machine.
    /// </summary>
    [RequireComponent(typeof(NetworkObject), typeof(Interactable))]
    public class TrashBin : NetworkBehaviour
    {
        /// <summary>Host only: permanently removes <paramref name="item"/> from the network.</summary>
        public bool TryDiscard(NetworkItem item)
        {
            if (!IsServer || !IsSpawned)
            {
                Debug.LogWarning("[TrashBin] Only the host can discard items.", this);
                return false;
            }
            if (item == null || !item.IsSpawned)
            {
                return false;
            }

            item.NetworkObject.Despawn();
            NotifyDiscarded();
            return true;
        }

        /// <summary>Host only: something was thrown away here (also a tray emptied over the bin): every machine hears it.</summary>
        public void NotifyDiscarded()
        {
            if (IsServer && IsSpawned)
            {
                DiscardedRpc();
            }
        }

        // Sent by the host to every machine (host included): a one-time event, only for looks.
        [Rpc(SendTo.ClientsAndHost)]
        private void DiscardedRpc()
        {
            AudioManager.PlayAt(Sfx.Trash, transform.position);
        }
    }
}
