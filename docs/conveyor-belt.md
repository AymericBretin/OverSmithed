# Conveyor belt (GP-16 / #66)

Place `Assets/_Project/Prefabs/Graybox/ConveyorBelt_Graybox.prefab` in a networked
level at edit time. It is an in-scene NetworkObject; do not add a separate
NetworkTransform to the belt. The full Castle forge layout belongs to #71.

- **Item Point** (the gold marker at local −Z) is where Interact loads an item.
  **End Point** (the other gold marker) is where it stops and waits. Position
  both just over the top surface.
- **Speed** in the Inspector is in world metres per second. Zero pauses the
  item. Configure it on the scene instance or prefab.
- Carry a material, aim at the entrance and use Interact. With empty hands,
  follow and aim at the item itself to take it during travel or at the end.
  A free item landing on the top can also join the track where it lands.
  One item fits at a time; a second held item stays in the player's hands.

Only the host advances the item's position. The existing item NetworkTransform
replicates it, and PlayerHands handles the pickup and clearing the slot.

## Verification

Unity: **Window → General → Test Runner → PlayMode → ConveyorBeltTests**.
Tests use the shipped prefab and a real Netcode host/client connection over
loopback, not Relay. For a manual Relay check, place the prefab and an existing
material crate in a test copy of a playable level, and use the same scene build
on both peers. Host online, join by code, place with Interact, then pick up from
the other peer during travel. Repeat with two pickup attempts and wait at the
end with a separate item. Confirm both views show only one copy.
