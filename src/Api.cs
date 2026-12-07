// WindUnifier public API for other mods (1.4).
// WindCore is internal, but these wrappers are part of the supported surface.
using UnityEngine;

namespace WindUnifier
{
    public static class API
    {
        /// <summary>True when the plugin is loaded, enabled and the unified slot is active.</summary>
        public static bool IsActive { get { return WindCore.Active && WindUnifierAddon.Cfg.enabled; } }

        /// <summary>Short status string (also shown by debugHud). Starts with "nf-takeover" while NF owns the wind.</summary>
        public static string Status { get { return WindCore.Status; } }

        /// <summary>
        /// Aerodynamic wind in world space for consumers. NW when it is ready and reporting
        /// wind; KWP's climate wind only when NW is absent or switched off; otherwise zero
        /// (a zero from NW is its own gating and is not filled in). Capped by maxTotal.
        /// During a Nature's Fury takeover (1.4) this returns NF's local wind so smoke
        /// and other effects follow the storm; the FAR slot deliberately reads zero then
        /// because NF applies that force itself. Check <see cref="Status"/> for the mode.
        /// </summary>
        public static Vector3 UnifiedWind(CelestialBody body, Part part, Vector3 position)
        {
            return WindCore.UnifiedWind(body, part, position);
        }

        /// <summary>
        /// Visual-only wind (unified wind vs Nature's Fury local wind, larger magnitude).
        /// Do not feed this into FAR/aerodynamics: NF already applies its own forces.
        /// </summary>
        public static Vector3 VisualWind(CelestialBody body, Part part, Vector3 position)
        {
            return WindCore.VisualWind(body, part, position);
        }
    }
}
