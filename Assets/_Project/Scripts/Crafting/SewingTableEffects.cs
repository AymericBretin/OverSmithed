using UnityEngine;

namespace OverSmithed.Crafting
{
    /// <summary>
    /// The sewing table looks (CR-18): like the workbench (each strike = one snip, a puff of fluff colored by the
    /// item being cut, the item rocks, the tool lying on the table is hidden while a player holds it), but the worker
    /// uses scissors (<see cref="HandTool.Sew"/>). Local only.
    /// </summary>
    public class SewingTableEffects : WorkbenchEffects
    {
        public override HandTool Tool => HandTool.Sew;
    }
}
