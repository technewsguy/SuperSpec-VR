// Development aid: read and change the game's URP pipeline settings at run time (dev command "urp <key> <value>",
// "urp" alone logs them), to measure what the headset's frame time is spent on.
using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SuperSpecVR
{
    internal static class UrpTweaks
    {
        internal static bool? EyeMsaa, EyeHdr;

        private static UniversalRenderPipelineAsset Asset => GraphicsSettings.currentRenderPipeline?.TryCast<UniversalRenderPipelineAsset>();

        internal static void Log()
        {
            var a = Asset;
            if (a == null) { Plugin.L.LogWarning("URP asset not found."); return; }
            Plugin.L.LogInfo(string.Format("URP: msaa {0} hdr {1} depthTex {2} opaqueTex {3} renderScale {4} | shadows main {5} res {6} soft {7} distance {8} cascades {9} | additional shadows {10} res {11}",
                a.m_MSAA, a.m_SupportsHDR, a.m_RequireDepthTexture, a.m_RequireOpaqueTexture, a.m_RenderScale,
                a.m_MainLightShadowsSupported, a.m_MainLightShadowmapResolution, a.m_SoftShadowsSupported, a.m_ShadowDistance, a.m_ShadowCascadeCount,
                a.m_AdditionalLightShadowsSupported, a.m_AdditionalLightsShadowmapResolution));
        }

        // Which renderers cast shadows, grouped by object name (minus clone/number suffixes).
        internal static void Casters()
        {
            var groups = new Dictionary<string, int[]>();   // name -> [casting, total, skinned]
            int all = 0, casting = 0;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Renderer>()))
            {
                var r = o.TryCast<Renderer>();
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                all++;
                bool c = r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off;
                if (c) casting++;
                string n = r.gameObject.name;
                int cut = n.IndexOfAny(new[] { ' ', '(', '_' });
                if (cut > 2) n = n.Substring(0, cut);
                n = r.GetIl2CppType().Name + ":" + n;
                if (!groups.TryGetValue(n, out var g)) groups[n] = g = new int[2];
                g[1]++; if (c) g[0]++;
            }
            Plugin.L.LogInfo("Renderers: " + all + " enabled, " + casting + " cast shadows. Biggest shadow-casting groups:");
            foreach (var kv in groups.OrderByDescending(k => k.Value[0]).Take(20))
                Plugin.L.LogInfo("   " + kv.Key + ": " + kv.Value[0] + " of " + kv.Value[1]);
        }

        // Small props (grass, flowers, stones, mushrooms) and particles cast shadows nobody sees, but each one is drawn
        // into the shadow map again for every eye. Stop them casting; cars, trees, stands and barriers keep theirs.
        internal static int TrimCasters(float minSize)
        {
            int n = 0;
            if (minSize <= 0f) return 0;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Renderer>()))
            {
                var r = o.TryCast<Renderer>();
                if (r == null || r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.On) continue;
                bool particle = r.TryCast<ParticleSystemRenderer>() != null;
                if (!particle && r.bounds.size.magnitude >= minSize) continue;
                if (!particle && r.GetComponentInParent(Il2CppType.Of<SuperSpecVehicle>()) != null) continue;   // car parts
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                n++;
            }
            return n;
        }

        internal static void Set(string key, string val)
        {
            var a = Asset;
            if (a == null) return;
            bool on = val == "1" || val == "on" || val == "true";
            int.TryParse(val, out int n);
            try
            {
                switch (key)
                {
                    case "msaa": a.m_MSAA = (MsaaQuality)Math.Max(1, n); break;
                    case "hdr": a.m_SupportsHDR = on; break;
                    case "depth": a.m_RequireDepthTexture = on; break;
                    case "opaque": a.m_RequireOpaqueTexture = on; break;
                    case "soft": a.m_SoftShadowsSupported = on; break;
                    case "res": a.m_MainLightShadowmapResolution = (UnityEngine.Rendering.Universal.ShadowResolution)n; break;
                    case "addshadows": a.m_AdditionalLightShadowsSupported = on; break;
                    case "eyemsaa": EyeMsaa = on; break;
                    case "eyehdr": EyeHdr = on; break;
                    default: Plugin.L.LogWarning("Unknown urp key " + key); return;
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("urp " + key + ": " + e.Message); }
            Log();
        }
    }
}
