// WindUnifier 骨架（0.4.1）—— 加载、配置、依赖探测；具体 patch 在 WindCore 中。
// 后续 patch 逐条加入（P1/P3/P4/P5/P7）。
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace WindUnifier
{
    public class Settings
    {
        public bool enabled = true;
        public float weight = 0.55f;          // KWP 气候注入权重（0..1）
        public float eveCloudGain = 0.25f;    // 穿云增益（0=关）
        public float maxTotal = 250f;         // 总风上限 m/s；0 = 不限
        public float nfTakeoverK = 1f;        // NF 接管开关（0..1）：0 = 旧行为；>0 = 开启
        public bool debugHud = false;
        public bool onlyKerbin = true;   // KWP climate data is Kerbin-only; do not touch other bodies

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                var nodes = GameDatabase.Instance.GetConfigNodes("WINDUNIFIER_CONFIG");
                if (nodes == null || nodes.Length == 0)
                {
                    Debug.Log("[WindUnifier] no WINDUNIFIER_CONFIG, using defaults");
                    return s;
                }
                var n = nodes[0];
                ReadBool(n, "enabled", ref s.enabled);
                ReadFloat(n, "weight", ref s.weight);
                ReadFloat(n, "eveCloudGain", ref s.eveCloudGain);
                ReadFloat(n, "maxTotal", ref s.maxTotal);
                ReadFloat(n, "nfTakeoverK", ref s.nfTakeoverK);
                ReadBool(n, "debugHud", ref s.debugHud);
                ReadBool(n, "onlyKerbin", ref s.onlyKerbin);
                // 0 = off; any positive value enables the takeover. Clamped so a typo
                // (e.g. 5) cannot change the meaning of the switch.
                s.nfTakeoverK = Mathf.Clamp01(s.nfTakeoverK);
                Debug.Log("[WindUnifier] config loaded (nfTakeoverK=" + s.nfTakeoverK.ToString("F2") + ")");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[WindUnifier] config load failed: " + e.Message);
            }
            return s;
        }

        private static void ReadFloat(ConfigNode n, string key, ref float v)
        {
            if (!n.HasValue(key)) return;
            float parsed;
            // KSP 的 cfg 是 invariant 写的；用当前区域会把 "0.55" 在 de-DE 读成 55。
            if (float.TryParse(n.GetValue(key), System.Globalization.NumberStyles.Float,
                               System.Globalization.CultureInfo.InvariantCulture, out parsed))
                v = parsed;
        }

        private static void ReadBool(ConfigNode n, string key, ref bool v)
        {
            if (!n.HasValue(key)) return;
            bool parsed;
            if (bool.TryParse(n.GetValue(key), out parsed)) v = parsed;
        }
    }

    [KSPAddon(KSPAddon.Startup.EveryScene, true)]
    public class WindUnifierAddon : MonoBehaviour
    {
        public static WindUnifierAddon Instance;
        public static Settings Cfg = new Settings();

        private bool dumped;
        private float msgTimer;

        public void Awake()
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        public void Start()
        {
            Cfg = Settings.Load();
            WindCore.Init(this);
            Debug.Log("[WindUnifier] v0.4.1 started (NW -> KWP fallback, guarded FAR slot, NF takeover)");
        }

        public void OnDestroy()
        {
            WindCore.Shutdown();
        }

        public void Update()
        {
            // 0.4.1: poll NF at 0.5 s wall clock (cheap when the gate rejects).
            WindCore.PollNfTakeover();

            if (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null)
            {
                msgTimer += Time.deltaTime;
                if (msgTimer >= 1f)
                {
                    msgTimer = 0f;
                    // HUD/日志统一口径：显示真正生效的统一风（来源 + 幅值 + 方向 + NF + 城市注入）。
                    WindCore.Status = WindCore.DescribeWind();
                    if (Cfg.debugHud)
                    {
                        ScreenMessages.PostScreenMessage("[WindUnifier] " + WindCore.Status, 1.1f, ScreenMessageStyle.UPPER_LEFT);
                    }
                }
            }

            if (dumped) return;
            if (!HighLogic.LoadedSceneIsFlight) return;
            dumped = true;
            DumpDependencies();
        }

        private static void DumpDependencies()
        {
            var found = new List<string>();
            foreach (var la in AssemblyLoader.loadedAssemblies)
            {
                switch (la.name)
                {
                    case "KerbalWeatherProject": found.Add("KWP " + la.assembly.GetName().Version); break;
                    case "NaturalWeather": found.Add("NaturalWeather " + la.assembly.GetName().Version); break;
                    case "NaturesFury": found.Add("NaturesFury " + la.assembly.GetName().Version); break;
                    case "FerramAerospaceResearch": found.Add("FAR " + la.assembly.GetName().Version); break;
                    case "KerbalWind": found.Add("KerbalWind " + la.assembly.GetName().Version); break;
                }
            }
            Debug.Log("[WindUnifier] dependencies: " + (found.Count == 0 ? "none" : string.Join(", ", found.ToArray())));
        }
    }
}
