"""Keep a held item's visual attached between actual transfers in the Vita AOT pack."""

from importlib import import_module
from pathlib import Path
import sys

overlay = import_module("apply-vita-settings-aot")
apply_once = overlay.apply_once
edit_method = overlay.edit_method
before_return = overlay.before_return


def carry_patch(source):
    source = '#include "core/log.h"\n#include <cstdlib>\n#include <unordered_map>\n' + source
    marker = "// OverSmithed.Items.ItemVisualMotion::FlyFrom"
    helpers = r'''
namespace {
// Netcode reports the real transfers. A held root has a fixed local pose on the
// player, so its parent's movement must never restart a world-space pickup arc.
struct CarriedVisual {
    t_UnityEngine_Transform* carrier;
    bool transferred;
};
std::unordered_map<t_OverSmithed_Items_ItemVisualMotion*, CarriedVisual> carried_visuals;

void keep_explicit_pickup_flight(t_OverSmithed_Items_ItemVisualMotion* motion)
{
    auto carried = carried_visuals.find(motion);
    if (carried != carried_visuals.end()) carried->second.transferred = false;
}

void update_carried_visual(t_OverSmithed_Items_NetworkItem* item,
                           t_UnityEngine_Transform* parent, bool transferred)
{
    auto* motion = Component_GetComponent_TisItemVisualMotion_m6198946851875895824(
        static_cast<t_UnityEngine_Component*>(item));
    if (!motion) return;
    auto* hands = parent ? Component_GetComponent_TisPlayerHands_m142142821833276204(
        static_cast<t_UnityEngine_Component*>(parent)) : nullptr;
    if (!hands) {
        carried_visuals.erase(motion);
        return;
    }
    auto [entry, inserted] = carried_visuals.try_emplace(motion, CarriedVisual{parent, transferred});
    if (!inserted && entry->second.carrier != parent) entry->second = {parent, transferred};
    if (!transferred) entry->second.transferred = false;
}

void trace_carried_visual(const t_UnityEngine_Vector3& actual, const t_UnityEngine_Vector3& target,
                          bool flying)
{
    static const bool enabled = std::getenv("RADICAL_VITA_TRACE_CARRY") != nullptr;
    if (!enabled) return;
    radical::logf(radical::LogLevel::Info, "vita-carry",
                  "anchor xz %.4f %.4f visual xz %.4f %.4f flying %d",
                  target.f_x, target.f_z, actual.f_x, actual.f_z, static_cast<int>(flying));
}
}
'''
    source = apply_once(source, marker, helpers + "\n" + marker)

    def late_update(body):
        body = apply_once(body, "    loc1 = t3;\n", """    loc1 = t3;
    const auto carried = carried_visuals.find(a0);
    if (carried != carried_visuals.end()) {
        const bool transferred = carried->second.transferred;
        carried->second.transferred = false;
        if (!transferred) goto IL_00BC;
    }
""")
        body = apply_once(body, "if (!(t9 > t14)) goto IL_0061;", "if (!(t9 > t14)) goto IL_00BC;")
        start = body.index("IL_0061:;\n") + len("IL_0061:;\n")
        end = body.index("    t34 = a0;", start)
        return body[:start] + body[end:]

    source = edit_method(source, "void ItemVisualMotion_LateUpdate_m", late_update)
    source = before_return(source, "void ItemVisualMotion_LateUpdate_m", """    if (carried != carried_visuals.end()) trace_carried_visual(loc4, loc2, a0->f__flying);
""")
    source = before_return(source, "void NetworkItem_OnNetworkSpawn_m", """    update_carried_visual(a0, t37, false);
""")
    source = before_return(source, "void NetworkItem_OnNetworkObjectParentChanged_m", """    update_carried_visual(a0, reinterpret_cast<t_UnityEngine_Transform*>(bs1_Ref), true);
""")
    source = overlay.at_entry(source, "void NetworkItem_OnNetworkDespawn_m", """    update_carried_visual(a0, nullptr, false);
""")

    # FlyFrom establishes an explicit source, for example when the ore leaves a crate.
    # Preserve that flight when it occurred during the same transfer to the hands.
    return before_return(source, "void ItemVisualMotion_FlyFrom_m", "    keep_explicit_pickup_flight(a0);\n")


if __name__ == "__main__":
    reference, destination = map(Path, sys.argv[1:])
    patched = carry_patch(reference.read_text(encoding="utf-8"))
    if not destination.is_file() or destination.read_text(encoding="utf-8") != patched:
        destination.write_text(patched, encoding="utf-8")
