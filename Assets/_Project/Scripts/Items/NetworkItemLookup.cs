using Unity.Netcode;

namespace OverSmithed.Items
{
    /// <summary>
    /// Turns a synced <see cref="NetworkObjectReference"/> into its <see cref="NetworkItem"/>, and remembers the answer:
    /// "what is on this counter / in these hands" is read many times a frame. The cached item is used again only while
    /// the reference is the same and the item is still spawned (a network id can be reused by a new object later).
    /// A missing item (not arrived yet on a client) is never cached: it is looked up again next time.
    /// </summary>
    public sealed class NetworkItemLookup
    {
        private NetworkObjectReference _reference;
        private NetworkItem _item;

        public NetworkItem Resolve(NetworkObjectReference reference, NetworkManager networkManager)
        {
            if (_item != null && _item.IsSpawned && reference.Equals(_reference))
            {
                return _item;
            }
            _reference = reference;
            _item = reference.TryGet(out var networkObject, networkManager)
                ? networkObject.GetComponent<NetworkItem>()
                : null;
            return _item;
        }
    }
}
