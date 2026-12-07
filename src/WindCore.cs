// WindUnifier core (1.4): single FAR wind authority, NW -> KWP fallback,
// guarded slot handover, Nature's Fury takeover while NF reports a storm.
// All third-party types are resolved by reflection so the plugin still loads
// when any of them is missing.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace WindUnifier
{
    internal static class WindCore
    {
        private static Settings Cfg { get { return WindUnifierAddon.Cfg; } }

        public static bool Active;
        public static string Status = "init";

        /// <summary>最近一次 UnifiedWind 的来源（"nw" / "kwp" / "none" / "off"），供 HUD 与日志显示。</summary>
        public static string LastSource = "-";

        /// <summary>最近一次城市注入（KWP 天气 → NW ovCity）的风速，仅作 HUD 参考值。</summary>
        public static float CitySpeed = 0f;

        private static Harmony harmony;
        private static bool slotGuard;
        private static bool patched;
        private static int patchOk;
        private static int patchFail;
        private static bool loggedOk;
        private static bool cityInjected;

        // Reflection is split into independent steps; a failure in one optional API
        // must not disable the whole plugin (warn once per step, keep the rest).
        private static int resolveFail;
        private static readonly HashSet<string> resolveWarned = new HashSet<string>();

        private static Type farAtm;
        private static MethodInfo farSetWind;
        private static FieldInfo farWindField;

        private static Type ovType;
        private static FieldInfo ovCity;
        private static FieldInfo ovUseCity;
        private static Type cityType;
        private static Type nwWorld;
        private static MethodInfo nwCityWeight;

        private static Type kwpClim;
        private static MethodInfo kwpGetWind;
        private static MethodInfo kwpGetWx2d;
        private static MethodInfo kwpWx3dClimo;
        private static MethodInfo kwpWx3dPoint;

        // KWP wind-source fallback: public climate API (preferred) and the
        // legacy climate_data.getWind entry point kept for older KWP builds.
        private static Type kwpClimateApi;
        private static MethodInfo kwpApiU;
        private static MethodInfo kwpApiV;
        private static MethodInfo kwpApiW;
        private static bool kwpClimateWarned;

        // FAR slot handover: remember what was installed before the first takeover.
        private static Delegate originalWindDelegate;
        private static bool slotCaptured;

        private static MethodInfo nwBridgeWind;
        private static Type nfWeather;
        private static FieldInfo nfCoverField;
        private static FieldInfo nfRainField;
        private static PropertyInfo nfFreshProp;

        /// <summary>Nature's Fury 当前风速模长（<c>KSPTornadoWeather.WindNow</c>，m/s，含湍流/涡旋）。</summary>
        private static FieldInfo nfWindNowField;

        /// <summary>Nature's Fury 世界空间水平单位风向（<c>KSPTornadoWeather.WindDirWorld</c>，字段或属性二选一）。</summary>
        private static FieldInfo nfWindDirField;
        private static PropertyInfo nfWindDirProp;

        /// <summary>NF 涡旋接近度（<c>KSPTornadoWeather.VortexProx</c>，0..1）。</summary>
        private static FieldInfo nfVortexProxField;

        /// <summary>NF 是否在施力（<c>KSPTornadoWeather.PushesCraft</c> = windPhysics &gt; 0.5）。</summary>
        private static FieldInfo nfPushesField;

        // 1.4 Nature's Fury takeover. While NF reports a tornado or a strong
        // local wind, NF is the only wind authority: the FAR slot is pointed at
        // ZeroWind (NF applies its own AddForce) and UnifiedWind() returns NF's
        // wind for consumers (smoke etc.). Polled at 0.5 s wall clock, not per frame.
        private static bool nfTakeover;
        private static float nfPollStamp = -1f;
        private static float nfProxNow;
        private static float nfWindNow;
        private static Vector3 nfWindCache;
        private const float NfPollSeconds = 0.5f;
        private const float NfProxEnter = 0.05f;
        private const float NfProxExit = 0.03f;
        private const float NfWindEnter = 15f;
        private const float NfWindExit = 12f;

        private static Type nwWeather;
        private static FieldInfo nwOn;

        private static MethodInfo evGetList;
        private static bool cloudBroken;
        private static int cloudFail;
        private static float cloudGain = 1f;
        private static float cloudStamp = -1f;

        private static float lastCloudCover;
        private static float lastEveCover;
        private static float lastPrecip;
        private static float lastHum = -1f;
        private static double lastKwpHum = -1;
        private static float cityStamp = -1f;
        private static float cityFailStamp = -1f;
        private static Vector3d cityPos;

        // City injection fades linearly to zero at this radius around the vessel.
        private const float CityFadeMeters = 200000f;
        private const double KerbinRadius = 600000.0;

        // ---------------------------------------------------------------- init

        public static void Shutdown()
        {
            Active = false;
            nfTakeover = false;
            nfPollStamp = -1f;
            nfWindCache = Vector3.zero;
            RestoreSlot();
            slotCaptured = false;
            originalWindDelegate = null;
        }

        public static void Init(MonoBehaviour host)
        {
            try
            {
                Resolve();
                Active = true;
                Patch();
                if (Cfg.enabled && HasWindSource())
                {
                    if (InFlight) ForceSlot();
                }
                else
                {
                    // Never leave a stale takeover behind when the plugin is off
                    // or when no aerodynamic wind source is installed.
                    RestoreSlot();
                }
                host.StartCoroutine(Loop());
                nfTakeover = false;
                nfPollStamp = -1f;
                nfWindCache = Vector3.zero;
                Debug.Log("[WindUnifier] init: sources nw=" + (nwBridgeWind != null)
                          + " kwp=" + KwpSourceName()
                          + " far=" + (farSetWind != null)
                          + " nf=" + (nfWeather != null)
                          + " eve=" + (evGetList != null)
                          + " slot=" + SlotState()
                          + " patches=" + patchOk + "/" + (patchOk + patchFail));
                if (resolveFail > 0)
                    Debug.LogWarning("[WindUnifier] init: " + resolveFail
                                     + " reflection step(s) failed; continuing with partial sources");
            }
            catch (Exception e)
            {
                Active = false;
                Debug.LogError("[WindUnifier] init failed, plugin disabled: " + e);
            }
        }

        /// <summary>Human-readable source summary for the init log / public API.</summary>
        private static string KwpSourceName()
        {
            if (kwpApiU != null && kwpApiV != null && kwpApiW != null) return "climate_api";
            if (kwpGetWind != null) return "getWind";
            return "none";
        }

        private static string SlotState()
        {
            return SlotName() == "WindCore.UnifiedWind" ? "unified" : "original";
        }

        /// <summary>At least one *ready* aerodynamic wind source exists (NW on, or KWP present).</summary>
        private static bool HasWindSource()
        {
            // NW 装了但被用户关掉时不能算「有风源」——否则会接管 FAR 槽后输出零风，
            // 反而把别的 mod 的风清掉（0.4.0 的主承诺）。
            return (nwBridgeWind != null && NwReady()) || KwpClimateAvailable;
        }

        private static bool KwpClimateAvailable
        {
            get
            {
                return (kwpApiU != null && kwpApiV != null && kwpApiW != null)
                       || kwpGetWind != null;
            }
        }

        private static bool InFlight
        {
            get { return HighLogic.LoadedScene == GameScenes.FLIGHT; }
        }

        private static void Resolve()
        {
            TryResolve("FAR", delegate
            {
                farAtm = FindType("FerramAerospaceResearch.FARAtmosphere");
                if (farAtm == null) return;
                farSetWind = farAtm.GetMethod("SetWindFunction",
                    BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(Func<CelestialBody, Part, Vector3, Vector3>) }, null);
                farWindField = farAtm.GetField("windFunction",
                    BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public);
            });

            TryResolve("NaturalWeather.Overrides", delegate
            {
                ovType = FindType("NaturalWeather.Overrides");
                cityType = FindType("NaturalWeather.CityWeather");
                nwWorld = FindType("NaturalWeather.World");
                if (ovType == null) return;
                ovCity = ovType.GetField("City", BindingFlags.Public | BindingFlags.Static);
                ovUseCity = ovType.GetField("UseCity", BindingFlags.Public | BindingFlags.Static);
                // Exact signature: private static float CityWeight(World w, double lat, double lon).
                if (nwWorld != null)
                    nwCityWeight = ovType.GetMethod("CityWeight",
                        BindingFlags.NonPublic | BindingFlags.Static, null,
                        new[] { nwWorld, typeof(double), typeof(double) }, null);
            });

            // KWP 2.x public API: climate_api.uwind/vwind/zwind(lat, lon, alt, ut),
            // lat/lon in degrees, altitude in metres, u=east, v=north, w=up.
            TryResolve("KWP.climate_api", delegate
            {
                kwpClimateApi = FindType("KerbalWeatherProject.climate_api");
                if (kwpClimateApi == null) return;
                Type[] four = { typeof(double), typeof(double), typeof(double), typeof(double) };
                kwpApiU = kwpClimateApi.GetMethod("uwind", four);
                kwpApiV = kwpClimateApi.GetMethod("vwind", four);
                kwpApiW = kwpClimateApi.GetMethod("zwind", four);
            });

            TryResolve("KWP.climate_data", delegate
            {
                kwpClim = FindType("KerbalWeatherProject.climate_data");
                if (kwpClim == null) return;
                kwpGetWind = kwpClim.GetMethod("getWind", new[] { typeof(double), typeof(double), typeof(double) });
                kwpGetWx2d = kwpClim.GetMethod("getAmbientWx2D", new[] { typeof(double), typeof(double) });
            });

            TryResolve("KWP.wx3D", delegate
            {
                Type kwpClimoType = FindType("KerbalWeatherProject.KerbalWxClimo");
                if (kwpClimoType != null) kwpWx3dClimo = kwpClimoType.GetMethod("getWx3D", Type.EmptyTypes);
                Type kwpPointType = FindType("KerbalWeatherProject.KerbalWxPoint");
                if (kwpPointType != null) kwpWx3dPoint = kwpPointType.GetMethod("getWx3D", Type.EmptyTypes);
            });

            TryResolve("NaturalWeather.Bridge", delegate
            {
                Type bridge = FindType("NaturalWeather.Bridge");
                if (bridge != null)
                    nwBridgeWind = bridge.GetMethod("Wind", BindingFlags.Public | BindingFlags.Static,
                        null, new[] { typeof(Vessel) }, null);
            });

            TryResolve("NatureFury", delegate
            {
                nfWeather = FindType("KSPTornadoWeather") ?? FindType("NaturesFury.KSPTornadoWeather");
                if (nfWeather == null) return;
                nfCoverField = nfWeather.GetField("CloudCover", BindingFlags.Public | BindingFlags.Static);
                nfRainField = nfWeather.GetField("Rain", BindingFlags.Public | BindingFlags.Static);
                nfFreshProp = nfWeather.GetProperty("Fresh", BindingFlags.Public | BindingFlags.Static);
                nfWindNowField = nfWeather.GetField("WindNow", BindingFlags.Public | BindingFlags.Static);
                nfWindDirField = nfWeather.GetField("WindDirWorld", BindingFlags.Public | BindingFlags.Static);
                nfWindDirProp = nfWeather.GetProperty("WindDirWorld", BindingFlags.Public | BindingFlags.Static);
                nfVortexProxField = nfWeather.GetField("VortexProx", BindingFlags.Public | BindingFlags.Static);
                nfPushesField = nfWeather.GetField("PushesCraft", BindingFlags.Public | BindingFlags.Static);
            });

            TryResolve("NaturalWeather.Weather", delegate
            {
                nwWeather = FindType("NaturalWeather.Weather");
                if (nwWeather != null) nwOn = nwWeather.GetField("On", BindingFlags.Public | BindingFlags.Static);
            });

            TryResolve("EVE", ResolveEve);
        }

        /// <summary>Run one reflection step; log a warning once and keep going on failure.</summary>
        private static void TryResolve(string step, Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                resolveFail++;
                if (resolveWarned.Add(step))
                {
                    Exception inner = e is TargetInvocationException && e.InnerException != null
                        ? e.InnerException : e;
                    Debug.LogWarning("[WindUnifier] resolve step '" + step + "' failed (continuing): "
                                     + inner.GetType().Name + ": " + inner.Message);
                }
            }
        }

        private static float lastEveTry = -1f;

        private static void ResolveEve()
        {
            if (evGetList != null) return;
            Type evMgr = FindType("Atmosphere.CloudsManager");
            if (evMgr == null) return;
            // EVE: public static List<T> GetObjectList() — zero parameters.
            evGetList = evMgr.GetMethod("GetObjectList",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy,
                null, Type.EmptyTypes, null);
            if (evGetList == null && evMgr.BaseType != null)
                evGetList = evMgr.BaseType.GetMethod("GetObjectList",
                    BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (evGetList != null) Debug.Log("[WindUnifier] EVE clouds bound: " + evGetList.DeclaringType.Name);
        }

        private static void Patch()
        {
            if (patched) return;
            patched = true;
            harmony = new Harmony("windunifier.core");

            if (farSetWind != null)
                SafePatch(farSetWind, null, Hm("SetWindPostfix"));

            if (nwCityWeight != null)
                SafePatch(nwCityWeight, Hm("CityWeightPrefix"), null);

            if (kwpWx3dClimo != null) SafePatch(kwpWx3dClimo, null, Hm("Wx3DPostfix"));
            if (kwpWx3dPoint != null) SafePatch(kwpWx3dPoint, null, Hm("Wx3DPostfix"));

            foreach (string t in new[] { "KerbalWeatherProject.KerbalWxClimo", "KerbalWeatherProject.KerbalWxPoint" })
            {
                Type ty = FindType(t);
                if (ty == null) continue;
                MethodInfo m = ty.GetMethod("getWx2D", Type.EmptyTypes);
                if (m != null) SafePatch(m, null, Hm("Wx2DPostfix"));
            }

            foreach (string t in new[] { "KerbalWeatherProject.KerbalWxClimo", "KerbalWeatherProject.KerbalWxPoint" })
            {
                Type ty = FindType(t);
                if (ty == null) continue;
                MethodInfo m = ty.GetMethod("GetTheWind", BindingFlags.Public | BindingFlags.Instance);
                if (m != null) SafePatch(m, null, Hm("KwpWindPostfix"));
            }
        }

        private static void SafePatch(MethodInfo target, HarmonyMethod prefix, HarmonyMethod postfix)
        {
            try
            {
                harmony.Patch(target, prefix: prefix, postfix: postfix);
                patchOk++;
            }
            catch (Exception e)
            {
                patchFail++;
                Debug.LogError("[WindUnifier] patch failed on " + target.DeclaringType.Name + "." + target.Name + ": " + e.Message);
            }
        }

        private static HarmonyMethod Hm(string name)
        {
            return new HarmonyMethod(typeof(WindCore).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
        }

        // ------------------------------------------------------------- patches

        // P1: KWP/climate weight for every point (the original only covers New York).
        // One KWP sample is global; fade it out over 200 km so it cannot repaint every weather column.
        private static bool CityWeightPrefix(double lat, double lon, ref float __result)
        {
            if (!Active || !Cfg.enabled || !cityInjected || ovCity == null || ovCity.GetValue(null) == null) return true;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null)
            {
                // Legacy behaviour when there is no active vessel to measure from.
                __result = Mathf.Clamp01(Cfg.weight);
                return false;
            }
            float d = GreatCircleMeters(lat, lon, v.latitude, v.longitude);
            if (d >= CityFadeMeters)
            {
                __result = 0f;
                return false;
            }
            __result = Mathf.Clamp01(Cfg.weight) * (1f - d / CityFadeMeters);
            return false;
        }

        // Haversine on Kerbin (R = 600 km); allocation-free because this runs per weather column.
        private static float GreatCircleMeters(double lat1, double lon1, double lat2, double lon2)
        {
            const double toRad = Math.PI / 180.0;
            double dLat = (lat2 - lat1) * toRad;
            double dLon = (lon2 - lon1) * toRad;
            double sLat = Math.Sin(dLat * 0.5);
            double sLon = Math.Sin(dLon * 0.5);
            double a = sLat * sLat + Math.Cos(lat1 * toRad) * Math.Cos(lat2 * toRad) * sLon * sLon;
            if (a > 1.0) a = 1.0;
            return (float)(2.0 * KerbinRadius * Math.Asin(Math.Sqrt(a)));
        }

        // P5: whatever KWP/NW sets, force the slot back to the unified function.
        // Never take the slot when the plugin is off or when no wind source exists:
        // otherwise we would silently replace another mod's wind with zeros.
        private static void SetWindPostfix()
        {
            if (!Active || slotGuard) return;
            if (!Cfg.enabled) return;
            // 0.4.0 promise: no NW/KWP => leave the slot alone. During an NF
            // takeover NF owns the wind, so FAR must read zero even without NW/KWP.
            if (!HasWindSource() && !nfTakeover) return;
            ForceSlot();
        }

        // P3: KWP's own FAR provider returns the same unified wind.
        private static void KwpWindPostfix(ref Vector3 __result)
        {
            if (!Active || !Cfg.enabled) return;
            if (!NwReady()) return;   // NW not initialised: keep KWP's own wind
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            __result = UnifiedWind(v.mainBody, null, (Vector3)v.CoMD);
        }

        // P4: KWP's own panel reads getWx3D(); rewrite its contents so the GUI shows the unified wind.
        private static void Wx3DPostfix(ref List<double> __result)
        {
            if (!Active || !Cfg.enabled || __result == null || __result.Count < 3) return;
            if (!NwReady()) return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || v.mainBody == null) return;
            Vector3 w = UnifiedWind(v.mainBody, null, (Vector3)v.CoMD);
            Vector3 east = new Vector3((float)v.east.x, (float)v.east.y, (float)v.east.z);
            Vector3 north = new Vector3((float)v.north.x, (float)v.north.y, (float)v.north.z);
            Vector3 up = new Vector3((float)v.upAxis.x, (float)v.upAxis.y, (float)v.upAxis.z);
            __result[0] = Vector3.Dot(w, north);
            __result[1] = Vector3.Dot(w, east);
            __result[2] = Vector3.Dot(w, up);
            if (__result.Count > 5) __result[5] = Humidity(__result[5]);
        }

        // P4b: humidity follows cloud/rain (NW/NF/EVE), so flying through cloud reads near 100%.
        private static void Wx2DPostfix(ref List<double> __result)
        {
            if (!Active || !Cfg.enabled || __result == null || __result.Count < 7) return;
            __result[6] = Humidity(__result[6]);
        }

        private static float Humidity(double kwpHum)
        {
            // climatological cover is an area average: discount it so clear ground does not read 90%+
            float cover = Mathf.Max(lastEveCover, NfCover());
            cover = Mathf.Max(cover, lastCloudCover * 0.6f);
            float rain = NfRain();
            if (lastPrecip > 1f) rain = Mathf.Max(rain, 1f);

            float target;
            if (cover > 0.5f) target = Mathf.Lerp(90f, 100f, (cover - 0.5f) * 2f);
            else target = 100f * cover;
            if (rain > 0.1f) target = 100f;

            lastKwpHum = kwpHum;
            float hum = Mathf.Max((float)kwpHum, target);
            hum = Mathf.Clamp(hum, 0f, 99.5f);
            lastHum = hum;
            return hum;
        }

        private static float NfCover()
        {
            return NfField(nfCoverField);
        }

        private static float NfRain()
        {
            return NfField(nfRainField);
        }

        private static float NfField(FieldInfo f)
        {
            if (f == null || nfFreshProp == null) return 0f;
            try
            {
                if (!(bool)nfFreshProp.GetValue(null, null)) return 0f;
                object raw = f.GetValue(null);
                return Mathf.Clamp01(raw == null ? 0f : Convert.ToSingle(raw));
            }
            catch { return 0f; }
        }

        private static bool NwReady()
        {
            if (nwOn == null) return false;
            object t = nwOn.GetValue(null);
            if (t == null) return false;
            // NaturalWeather.Weather.On 是 Keystone.Toggle（有 public bool Value + implicit bool）；
            // 只看「对象非空」会在用户关掉 NW 后仍判 ready，导致 KWP 兜底越过 NW 的门控。
            PropertyInfo value = t.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance);
            return value == null || (bool)value.GetValue(t, null);
        }

        // -------------------------------------------------------------- wind

        /// <summary>
        /// Aerodynamic unified wind. Source chain:
        /// <list type="number">
        /// <item>NaturalWeather's local weather (dynamic, preferred).</item>
        /// <item>If NW is not ready (absent, or its weather switch off): KWP climatological wind.
        /// NW ready but reporting zero is its own gating (e.g. landed / too high) and stays zero.</item>
        /// <item>Zero — Nature's Fury is deliberately NOT mixed in here; NF applies its
        /// own tornado forces through <c>windPhysics</c>, so adding it to FAR would double-count.</item>
        /// </list>
        /// A zero result is returned when no source produces wind, or when NW is ready and
        /// reports zero (KWP is not used to override NW's own gating). The FAR slot is
        /// never forced to this function unless <see cref="HasWindSource"/> is true.
        /// 1.4: while <see cref="nfTakeover"/> is on, NF is the only authority — this
        /// method returns NF's local wind for consumers, and the FAR slot is pointed at
        /// <see cref="ZeroWind"/> instead of this function (NF pushes the vessel itself).
        /// </summary>
        public static Vector3 UnifiedWind(CelestialBody body, Part part, Vector3 position)
        {
            if (!Active || !Cfg.enabled) { LastSource = "off"; return Vector3.zero; }
            if (nfTakeover) return NfTakeoverWind();
            Vessel v = part != null ? part.vessel : FlightGlobals.ActiveVessel;
            Vector3 w = NwWind(v);
            if (w.sqrMagnitude < 1e-6f)
            {
                // 只有 NW 缺席/被关时才用 KWP 气候兜底。NW 开着却返回零，是它自己的门控
                // （Push/Tip/着陆/超高度/天体）在生效——这时兜底等于绕过用户开关，
                // 会把 NW 明确要关掉的风又加回去（0.4.0 承诺的反面）。
                if (!NwReady())
                {
                    w = KwpClimateWind(body, position);
                    LastSource = w.sqrMagnitude < 1e-6f ? "none" : "kwp";
                }
                else
                {
                    LastSource = "nw-zero";
                    return Vector3.zero;
                }
            }
            else
            {
                LastSource = "nw";
            }
            if (w.sqrMagnitude < 1e-6f) return Vector3.zero;

            float gain = CloudGain(position);
            w *= gain;

            // Single total cap: maxTotal is the only limit (0 = uncapped). The old
            // two-stage clamp was dead because the second limit was always >= the first.
            float total = Mathf.Max(0f, Cfg.maxTotal);
            float mag = w.magnitude;
            if (total > 0f && mag > total) w *= total / mag;

            // NaN/Inf 守卫：KWP 云量或插值异常会让 NaN 穿过所有比较（NaN > cap 为 false），
            // 直接污染 FAR 的气动。宁可返回零也不把 NaN 交给物理。
            if (float.IsNaN(w.x) || float.IsInfinity(w.x)
                || float.IsNaN(w.y) || float.IsInfinity(w.y)
                || float.IsNaN(w.z) || float.IsInfinity(w.z))
                return Vector3.zero;

            return w;
        }

        /// <summary>
        /// KWP climatological wind at a world position, converted from the
        /// meteorological ENU frame (u east, v north, w up) to KSP world space.
        /// Returns zero when KWP is absent, its data is not ready, or anything throws.
        /// Never logs more than once per session.
        /// </summary>
        private static Vector3 KwpClimateWind(CelestialBody body, Vector3 position)
        {
            if (!KwpClimateAvailable) return Vector3.zero;

            try
            {
                if (body == null)
                {
                    Vessel active = FlightGlobals.ActiveVessel;
                    body = active != null ? active.mainBody : null;
                }
                if (body == null) return Vector3.zero;

                // KWP ships Kerbin climate data only; querying another body would
                // return Kerbin values at the wrong place.
                if (Cfg.onlyKerbin && !string.Equals(body.bodyName, "Kerbin", StringComparison.Ordinal))
                    return Vector3.zero;

                // KSP 1.12：GetLatLonAlt / GetSurfaceNVector / GetWorldSurfacePosition **全部吃/返回度数**
                // （Assembly-CSharp: GetLatLonAlt 里 lat=asin(rPos.z)*180/pi；GetSurfaceNVector 开头
                //  lat*=pi/180）。KWP 的 climate_api 与 EnuBasis 因此都用这一份度数，不做任何换算。
                // 旧代码把 GetLatLonAlt 的度数又乘 180/pi（经度 -74.56° → -4273°），KWP 取错格点，
                // 风值变成 250–300 m/s 的垃圾；随后 EnuBasis 又拿到「度当弧度」，方向基也错。
                double latDeg, lonDeg, alt;
                body.GetLatLonAlt((Vector3d)position, out latDeg, out lonDeg, out alt);
                double ut = Planetarium.GetUniversalTime();

                double u = 0.0, v = 0.0, wUp = 0.0;
                bool got = false;

                if (kwpApiU != null && kwpApiV != null && kwpApiW != null)
                {
                    u = Convert.ToDouble(kwpApiU.Invoke(null, new object[] { latDeg, lonDeg, alt, ut }));
                    v = Convert.ToDouble(kwpApiV.Invoke(null, new object[] { latDeg, lonDeg, alt, ut }));
                    wUp = Convert.ToDouble(kwpApiW.Invoke(null, new object[] { latDeg, lonDeg, alt, ut }));
                    got = true;
                }
                else if (kwpGetWind != null)
                {
                    // Legacy KWP: wx_wind { uwind, vwind, zwind }.
                    object wx = kwpGetWind.Invoke(null, new object[] { latDeg, lonDeg, alt });
                    if (wx != null)
                    {
                        u = ReadNumber(wx, "u", "uwind", "windU");
                        v = ReadNumber(wx, "v", "vwind", "windV");
                        wUp = ReadNumber(wx, "w", "zwind", "windW");
                        got = true;
                    }
                }

                if (!got) return Vector3.zero;
                if (double.IsNaN(u) || double.IsInfinity(u)
                    || double.IsNaN(v) || double.IsInfinity(v)
                    || double.IsNaN(wUp) || double.IsInfinity(wUp))
                    return Vector3.zero;

                Vector3 east, north, up;
                EnuBasis(body, latDeg, lonDeg, out east, out north, out up);
                return east * (float)u + north * (float)v + up * (float)wUp;
            }
            catch (Exception e)
            {
                if (!kwpClimateWarned)
                {
                    kwpClimateWarned = true;
                    Exception inner = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                    Debug.LogWarning("[WindUnifier] KWP climate wind unavailable (returning zero): "
                                     + inner.GetType().Name + ": " + inner.Message);
                }
                return Vector3.zero;
            }
        }

        /// <summary>
        /// Local east/north/up unit vectors at a point, from the surface-position
        /// gradient (the same finite-difference trick used by the old NorthEast helper).
        /// </summary>
        private static void EnuBasis(CelestialBody body, double latDeg, double lonDeg,
                                     out Vector3 east, out Vector3 north, out Vector3 up)
        {
            // 0.01° ≈ 1.1 km on Kerbin（与 Nature's Fury 的差分步长同量级，抗数值噪声）。
            const double step = 0.01; // degrees

            Vector3d p0 = body.GetWorldSurfacePosition(latDeg, lonDeg, 0.0);
            Vector3d pEast = body.GetWorldSurfacePosition(latDeg, lonDeg + step, 0.0);
            Vector3d pNorth = body.GetWorldSurfacePosition(latDeg + step, lonDeg, 0.0);
            Vector3d upV = body.GetSurfaceNVector(latDeg, lonDeg);

            Vector3d eV = pEast - p0;
            Vector3d nV = pNorth - p0;
            eV -= upV * Vector3d.Dot(eV, upV);
            nV -= upV * Vector3d.Dot(nV, upV);

            if (eV.sqrMagnitude > 1e-12)
            {
                eV = eV.normalized;
                if (nV.sqrMagnitude <= 1e-12) nV = Vector3d.Cross(eV, upV);
                nV = nV.normalized;
            }
            else
            {
                // Polar degeneracy: no stable east direction.
                eV = Vector3d.zero;
                nV = Vector3d.zero;
            }

            east = new Vector3((float)eV.x, (float)eV.y, (float)eV.z);
            north = new Vector3((float)nV.x, (float)nV.y, (float)nV.z);
            up = new Vector3((float)upV.x, (float)upV.y, (float)upV.z);
        }

        // ------------------------------------------------- Nature's Fury takeover

        /// <summary>
        /// 1.4: poll Nature's Fury at 0.5 s wall clock and switch takeover on/off.
        /// Called every frame from <see cref="WindUnifierAddon.Update"/>; after the
        /// wall-clock gate this is a handful of cached static-field reads.
        /// <para>
        /// Active = NF present AND NF is publishing (<c>Fresh</c>) AND NF pushes craft
        /// (<c>PushesCraft</c>) AND (<c>VortexProx &gt; 0.05</c> OR <c>WindNow &gt; 15</c>).
        /// The exit thresholds (0.03 / 12) add hysteresis so a wind hovering around
        /// 15 m/s cannot flap the FAR slot between zero and the unified wind.
        /// </para>
        /// </summary>
        public static void PollNfTakeover()
        {
            if (!Active || !Cfg.enabled || nfWeather == null || !InFlight) return;
            float now = Time.realtimeSinceStartup;
            if (nfPollStamp >= 0f && now - nfPollStamp < NfPollSeconds) return;
            nfPollStamp = now;

            // NF publishes WindNow/VortexProx for the active vessel every Update;
            // Fresh goes false as soon as it stops (no vessel / no atmosphere / WindOn off).
            bool publishing = NfFresh() && NfPushes();
            float prox = publishing ? ReadNfFloat(nfVortexProxField) : 0f;
            float wind = publishing ? ReadNfFloat(nfWindNowField) : 0f;
            Vector3 dir = publishing ? NfWindDir() : Vector3.zero;
            if (float.IsNaN(prox) || float.IsInfinity(prox)) prox = 0f;
            if (float.IsNaN(wind) || float.IsInfinity(wind)) wind = 0f;
            nfProxNow = prox;
            nfWindNow = wind;
            // Sample the consumer wind here (2 field reads every 0.5 s) so
            // UnifiedWind()'s hot path does no reflection or boxing per call.
            nfWindCache = wind > 0f && dir.sqrMagnitude > 1e-6f
                ? dir.normalized * wind
                : Vector3.zero;

            bool active = Cfg.nfTakeoverK > 0f
                && (nfTakeover
                        ? prox > NfProxExit || wind > NfWindExit
                        : prox > NfProxEnter || wind > NfWindEnter);
            if (active != nfTakeover) SetNfTakeover(active, prox, wind);
        }

        /// <summary>Switch takeover mode and log exactly once per transition.</summary>
        private static void SetNfTakeover(bool active, float prox, float wind)
        {
            nfTakeover = active;
            Debug.Log("[WindUnifier] mode=nf-takeover active=" + active
                      + " (vortexProx=" + prox.ToString("F3")
                      + ", windNow=" + wind.ToString("F1") + ")");
            if (!Active || !Cfg.enabled) return;
            // Re-point the FAR slot: ZeroWind while NF owns the wind; afterwards
            // UnifiedWind when NW/KWP exists, else the captured original delegate
            // (never leave another mod's wind zeroed when no source replaced NF).
            if (nfTakeover || HasWindSource()) ForceSlot();
            else
            {
                // No NW/KWP to fall back to: restore whatever owned the slot before
                // the takeover and forget it, so a later storm captures the current one.
                RestoreSlot();
                slotCaptured = false;
                originalWindDelegate = null;
            }
        }

        /// <summary>
        /// 1.4 takeover wind for consumers (smoke, KWP panel, ...): NF's local
        /// <c>WindDirWorld.normalized * WindNow</c>, sampled at the 0.5 s poll and
        /// clamped to <c>maxTotal</c> here.
        /// The FAR slot reads <see cref="ZeroWind"/> instead: NF already applies this
        /// force itself, so FAR must not see it a second time.
        /// </summary>
        private static Vector3 NfTakeoverWind()
        {
            LastSource = "nf-takeover";
            Vector3 w = nfWindCache;
            if (w.sqrMagnitude < 1e-6f) return Vector3.zero;

            float total = Mathf.Max(0f, Cfg.maxTotal);
            float mag = w.magnitude;
            if (total > 0f && mag > total) w *= total / mag;

            if (float.IsNaN(w.x) || float.IsInfinity(w.x)
                || float.IsNaN(w.y) || float.IsInfinity(w.y)
                || float.IsNaN(w.z) || float.IsInfinity(w.z))
                return Vector3.zero;
            return w;
        }

        /// <summary>
        /// 1.4: FAR slot target while NF owns the wind. Nature's Fury applies its
        /// own <c>Rigidbody.AddForce</c>, so FAR must read zero to avoid double counting.
        /// Public because <see cref="Delegate.CreateDelegate(Type, MethodInfo)"/> binds
        /// the public <c>UnifiedWind</c>/<c>ZeroWind</c> methods by name.
        /// </summary>
        public static Vector3 ZeroWind(CelestialBody body, Part part, Vector3 position)
        {
            return Vector3.zero;
        }

        private static bool NfFresh()
        {
            if (nfFreshProp == null) return false;
            try { return (bool)nfFreshProp.GetValue(null, null); }
            catch { return false; }
        }

        /// <summary>NF's own wind physics switch; older NF builds without the field are treated as on.</summary>
        private static bool NfPushes()
        {
            if (nfPushesField == null) return true;
            try
            {
                object raw = nfPushesField.GetValue(null);
                return raw == null || Convert.ToBoolean(raw);
            }
            catch { return true; }
        }

        private static float ReadNfFloat(FieldInfo f)
        {
            if (f == null) return 0f;
            try
            {
                object raw = f.GetValue(null);
                return raw == null ? 0f : Convert.ToSingle(raw);
            }
            catch { return 0f; }
        }

        /// <summary>
        /// 视觉风（烟雾等纯视觉消费者用）：气动统一风与 Nature's Fury 局部风**取模长更大者**，不叠加。
        /// 气动侧（FAR 风槽）仍指向 <see cref="UnifiedWind"/>；1.4 起 NF 接管期间改指
        /// <see cref="ZeroWind"/>，避免与 NF 自己的 <c>windPhysics</c> AddForce 双算。
        /// </summary>
        public static Vector3 VisualWind(CelestialBody body, Part part, Vector3 position)
        {
            Vector3 baseWind = UnifiedWind(body, part, position);
            Vector3 nfWind = NfWind();
            return nfWind.sqrMagnitude > baseWind.sqrMagnitude ? nfWind : baseWind;
        }

        /// <summary>
        /// HUD/日志用的「真实生效风」描述：统一风（NW/KWP）+ 与 NF 取大后的视觉风 + 城市注入参考值。
        /// 每秒由 WindUnifierAddon.Update 调用一次；只读，不改变任何风值。
        /// </summary>
        public static string DescribeWind()
        {
            try
            {
                if (!Active || !Cfg.enabled) return "off";
                Vessel v = FlightGlobals.ActiveVessel;
                if (v == null || v.mainBody == null) return "no-vessel";
                CelestialBody body = v.mainBody;
                Vector3 pos = (Vector3)v.CoMD;
                Vector3 uni = UnifiedWind(body, v.rootPart, pos);
                Vector3 vis = VisualWind(body, v.rootPart, pos);

                double latDeg, lonDeg, alt;
                body.GetLatLonAlt((Vector3d)pos, out latDeg, out lonDeg, out alt);
                Vector3 east, north, up;
                EnuBasis(body, latDeg, lonDeg, out east, out north, out up);
                float u = Vector3.Dot(uni, east);
                float vv = Vector3.Dot(uni, north);
                float speed = Mathf.Sqrt(u * u + vv * vv);
                float deg = Mathf.Atan2(-u, -vv) * Mathf.Rad2Deg;
                if (deg < 0f) deg += 360f;

                float nf = NfWind().magnitude;
                return LastSource + " |v|=" + speed.ToString("F1") + "m/s " + deg.ToString("F0")
                     + "deg vis=" + vis.magnitude.ToString("F1")
                     + " nf=" + nf.ToString("F1")
                     + " city=" + CitySpeed.ToString("F1");
            }
            catch (Exception e)
            {
                return "err:" + e.GetType().Name;
            }
        }

        /// <summary>Nature's Fury 当前局地风（<c>WindDirWorld * WindNow</c>，世界 m/s）；不可用时零。</summary>
        private static Vector3 NfWind()
        {
            if (nfWindNowField == null || nfFreshProp == null)
            {
                return Vector3.zero;
            }

            try
            {
                if (!(bool)nfFreshProp.GetValue(null, null))
                {
                    return Vector3.zero;
                }

                float speed = Convert.ToSingle(nfWindNowField.GetValue(null));
                Vector3 dir = NfWindDir();
                if (speed <= 0f || dir.sqrMagnitude < 1e-6f)
                {
                    return Vector3.zero;
                }

                return dir.normalized * speed;
            }
            catch
            {
                return Vector3.zero;
            }
        }

        /// <summary><c>KSPTornadoWeather.WindDirWorld</c> as a Vector3 (field or property); zero when unavailable.</summary>
        private static Vector3 NfWindDir()
        {
            try
            {
                object raw = nfWindDirField != null
                    ? nfWindDirField.GetValue(null)
                    : (nfWindDirProp != null ? nfWindDirProp.GetValue(null, null) : null);
                return raw is Vector3 ? (Vector3)raw : Vector3.zero;
            }
            catch
            {
                return Vector3.zero;
            }
        }

        private static Vector3 NwWind(Vessel v)
        {
            if (nwBridgeWind == null || v == null) return Vector3.zero;
            try
            {
                object r = nwBridgeWind.Invoke(null, new object[] { v });
                if (r == null) return Vector3.zero;
                Vector3d d = (Vector3d)r;
                return new Vector3((float)d.x, (float)d.y, (float)d.z);
            }
            catch
            {
                return Vector3.zero;
            }
        }

        private static void ForceSlot()
        {
            if (farSetWind == null || slotGuard) return;
            if (!Active || !Cfg.enabled) return;
            // 0.4.0 promise: without NW/KWP the slot is left alone — except during
            // an NF takeover, where NF is the wind authority and FAR must read zero.
            if (!HasWindSource() && !nfTakeover) return;

            if (!slotCaptured) CaptureSlot();

            slotGuard = true;
            try
            {
                Type delType = farSetWind.GetParameters()[0].ParameterType;
                // 1.4: while NF owns the wind, FAR must read zero — NF applies its
                // own force, so pointing the slot at UnifiedWind would double count.
                MethodInfo m = typeof(WindCore).GetMethod(nfTakeover ? "ZeroWind" : "UnifiedWind",
                    BindingFlags.Public | BindingFlags.Static);
                Delegate d = Delegate.CreateDelegate(delType, m);
                farSetWind.Invoke(null, new object[] { d });
            }
            catch (Exception e)
            {
                if (Status != "slot-error") { Status = "slot-error"; Debug.LogWarning("[WindUnifier] ForceSlot: " + e.Message); }
            }
            finally
            {
                slotGuard = false;
            }
        }

        /// <summary>Remember the delegate installed before our first takeover.</summary>
        private static void CaptureSlot()
        {
            slotCaptured = true;
            originalWindDelegate = null;
            try
            {
                if (farWindField == null) return;
                object disp = farWindField.GetValue(null);
                if (disp == null) return;
                PropertyInfo p = disp.GetType().GetProperty("Function");
                Delegate fn = p == null ? null : p.GetValue(disp, null) as Delegate;
                if (fn != null && fn.Method.DeclaringType == typeof(WindCore)) fn = null;
                originalWindDelegate = fn;
                Debug.Log("[WindUnifier] slot original captured: "
                          + (fn == null ? "null" : fn.Method.DeclaringType.Name + "." + fn.Method.Name));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[WindUnifier] could not capture original wind delegate: " + e.Message);
            }
        }

        /// <summary>
        /// Put the pre-takeover delegate back (or null = FAR's built-in zero wind).
        /// Called when the plugin is disabled and on shutdown; repeated calls are safe.
        /// </summary>
        private static void RestoreSlot()
        {
            if (!slotCaptured || farSetWind == null) return;
            slotGuard = true;
            try
            {
                farSetWind.Invoke(null, new object[] { originalWindDelegate });
                Debug.Log("[WindUnifier] slot restored: "
                          + (originalWindDelegate == null
                              ? "FAR default"
                              : originalWindDelegate.Method.DeclaringType.Name + "." + originalWindDelegate.Method.Name));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[WindUnifier] RestoreSlot: " + e.Message);
            }
            finally
            {
                slotGuard = false;
            }
        }

        private static void CheckSlot()
        {
            if (!Active || !Cfg.enabled) return;
            // Known gap, documented in README/TECHNICAL: if a source disappears *after* a
            // takeover (e.g. NW weather switched off mid-flight with no KWP), the slot is
            // left pointing at UnifiedWind instead of being restored, so FAR reads zero
            // until a source returns or the game restarts. The slot is only repaired while
            // a source exists, which keeps NW/KWP initialisation from flapping it.
            if (!HasWindSource() && !nfTakeover) return;
            if (farWindField == null) return;
            try
            {
                object disp = farWindField.GetValue(null);
                if (disp == null) return;
                PropertyInfo p = disp.GetType().GetProperty("Function");
                Delegate fn = p == null ? null : p.GetValue(disp, null) as Delegate;
                // In takeover the expected delegate is WindCore.ZeroWind, otherwise
                // WindCore.UnifiedWind; either way a foreign/dead delegate is repaired.
                string expected = nfTakeover ? "ZeroWind" : "UnifiedWind";
                if (fn == null || fn.Method.DeclaringType != typeof(WindCore) || fn.Method.Name != expected)
                    ForceSlot();
            }
            catch { }
        }

        // ------------------------------------------------------- EVE cloud gain

        private static float CloudGain(Vector3 pos)
        {
            if (Cfg.eveCloudGain <= 0f) return 1f;
            float now = Time.realtimeSinceStartup;
            if (now - cloudStamp < 1f) return cloudGain;
            cloudStamp = now;

            // cloudBroken means EVE cannot be sampled at all: always use KWP cover.
            if (cloudBroken)
            {
                cloudGain = KwpCloudGain();
                return cloudGain;
            }

            bool inBand;
            bool sampled = SampleEveBand(pos, out inBand);
            if (sampled && inBand)
                cloudGain = 1f + Cfg.eveCloudGain;
            else
                cloudGain = KwpCloudGain();
            return cloudGain;
        }

        // EVE sampling unavailable: linear bonus from KWP climatological cloud cover.
        private static float KwpCloudGain()
        {
            return 1f + Cfg.eveCloudGain * Mathf.Clamp01(lastCloudCover);
        }

        // EVE cloud textures are GPU-only (isReadable=false), so direct coverage sampling is
        // not possible; use the read-only layer altitude band, and fall back to KWP cover.
        private static bool SampleEveBand(Vector3 pos, out bool inBand)
        {
            inBand = false;
            if (evGetList == null) return false;
            try
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (v == null || v.mainBody == null) return false;

                object list = evGetList.Invoke(null, null);
                IEnumerable en = list as IEnumerable;
                if (en == null) return false;

                foreach (object layer in en)
                {
                    if (layer == null) continue;
                    Type lt = layer.GetType();
                    PropertyInfo bodyP = lt.GetProperty("Body");
                    if (bodyP != null && !string.Equals((string)bodyP.GetValue(layer, null), v.mainBody.bodyName, StringComparison.Ordinal)) continue;

                    PropertyInfo volP = lt.GetProperty("LayerRaymarchedVolume");
                    object vol = volP == null ? null : volP.GetValue(layer, null);
                    if (vol == null) continue;

                    Type vt = vol.GetType();
                    float inner = ReadF(vt, vol, "InnerSphereRadius", 0f);
                    float outer = ReadF(vt, vol, "OuterSphereRadius", 0f);
                    float planet = ReadF(vt, vol, "PlanetRadius", 0f);
                    if (planet <= 0f || outer <= inner) continue;

                    double altInner = inner - planet;
                    double altOuter = outer - planet;
                    if (v.altitude >= altInner && v.altitude <= altOuter)
                    {
                        inBand = true;
                        break;
                    }
                }

                lastEveCover = inBand ? 1f : 0f;
                cloudFail = 0;
                return true;
            }
            catch (Exception e)
            {
                cloudFail++;
                if (cloudFail >= 5 && !cloudBroken)
                {
                    cloudBroken = true;
                    Exception inner = e.InnerException != null ? e.InnerException : e;
                    Debug.LogWarning("[WindUnifier] EVE layer scan disabled after 5 failures: " + inner.GetType().Name + ": " + inner.Message);
                }
                return false;
            }
        }
        private static Vector3 sphereCenter(object layer, Type lt, Vessel v)
        {
            PropertyInfo pt = lt.GetProperty("ParentTransform");
            Transform tr = pt == null ? null : pt.GetValue(layer, null) as Transform;
            if (tr != null) return tr.position;
            return v.mainBody.transform.position;
        }

        private static float ReadF(Type t, object obj, string prop, float fallback)
        {
            PropertyInfo p = t.GetProperty(prop);
            if (p == null) return fallback;
            object raw = p.GetValue(obj, null);
            return raw is float ? (float)raw : fallback;
        }

        // ------------------------------------------------------ climate -> NW

        private static IEnumerator Loop()
        {
            yield return new WaitForSeconds(1f);
            while (true)
            {
                try
                {
                    if (evGetList == null && Time.realtimeSinceStartup - lastEveTry > 60f)
                    {
                        lastEveTry = Time.realtimeSinceStartup;
                        TryResolve("EVE", ResolveEve);
                    }
                    if (InFlight)
                    {
                        CheckSlot();
                        TryRefreshCity(false);
                    }
                    LogState();
                }
                catch (Exception e)
                {
                    Status = "loop-error";
                    Debug.LogWarning("[WindUnifier] loop: " + e.Message);
                }
                yield return new WaitForSeconds(1f);
            }
        }

        private static float stateStamp;

        private static void LogState()
        {
            if (Time.realtimeSinceStartup - stateStamp < 60f) return;
            stateStamp = Time.realtimeSinceStartup;
            try
            {
                // HighLogic/FlightGlobals are not reliable during scene loading; only log in flight.
                if (!HighLogic.LoadedSceneIsFlight) return;
                Vessel v = FlightGlobals.ActiveVessel;
                string vesselName = "-", body = "-", alt = "-";
                if (v != null)
                {
                    vesselName = v.vesselName;
                    if (v.mainBody != null)
                    {
                        body = v.mainBody.bodyName;
                        alt = v.altitude.ToString("F0");
                    }
                }
                Debug.Log("[WindUnifier] state: scene=" + HighLogic.LoadedScene
                          + " slot=" + SlotName()
                          + " city=" + cityInjected
                          + " status=" + Status
                          + " eveGain=" + cloudGain.ToString("F2")
                          + " nfProx=" + nfProxNow.ToString("F2") + " nfWind=" + nfWindNow.ToString("F1")
                          + " hum=" + lastHum.ToString("F1") + "(kwp=" + lastKwpHum.ToString("F1") + " cover=" + lastCloudCover.ToString("F2") + " eve=" + lastEveCover.ToString("F2") + " nf=" + NfCover().ToString("F2") + " rain=" + NfRain().ToString("F2") + ")"
                          + " vessel=" + vesselName + " body=" + body + " alt=" + alt);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[WindUnifier] state log failed: " + e.Message);
            }
        }

        private static string SlotName()
        {
            if (farWindField == null) return "no-far";
            try
            {
                object disp = farWindField.GetValue(null);
                if (disp == null) return "null-dispatch";
                PropertyInfo p = disp.GetType().GetProperty("Function");
                Delegate fn = p == null ? null : p.GetValue(disp, null) as Delegate;
                if (fn == null) return "null";
                return fn.Method.DeclaringType.Name + "." + fn.Method.Name;
            }
            catch { return "err"; }
        }
        private static void TryRefreshCity(bool force)
        {
            if (!Active || !Cfg.enabled) return;
            if (ovCity == null || cityType == null || kwpGetWind == null || kwpGetWx2d == null) return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || v.mainBody == null || !v.mainBody.atmosphere) return;

            // KWP ships Kerbin climate data only; injecting zeros on other bodies would halve NW wind.
            if (Cfg.onlyKerbin && !string.Equals(v.mainBody.bodyName, "Kerbin", StringComparison.Ordinal))
            {
                cityInjected = false;
                return;
            }

            float now = Time.realtimeSinceStartup;
            if (!force && cityFailStamp > 0f && now - cityFailStamp < 60f) return;
            if (!force && cityInjected && now - cityStamp < 30f && (v.CoMD - cityPos).magnitude < 10000.0) return;

            try
            {
                double lat = v.latitude, lon = v.longitude, alt = v.altitude;

                object windObj = kwpGetWind.Invoke(null, new object[] { lat, lon, alt });
                double u = GetD(windObj, "uwind");
                double vv = GetD(windObj, "vwind");
                float speed = (float)Math.Sqrt(u * u + vv * vv);

                double deg = Math.Atan2(-u, -vv) * 180.0 / Math.PI;
                if (deg < 0) deg += 360.0;

                object srf = kwpGetWx2d.Invoke(null, new object[] { lat, lon });
                float cloud = (float)GetD(srf, "cloudcover");
                if (float.IsNaN(cloud) || float.IsInfinity(cloud)) cloud = 0f;
                lastCloudCover = Mathf.Clamp01(cloud);
                float precip = (float)GetD(srf, "precipitation_rate");
                if (float.IsNaN(precip) || float.IsInfinity(precip)) precip = 0f;
                lastPrecip = precip;
                float tempK = (float)GetD(srf, "temperature");
                if (float.IsNaN(tempK) || float.IsInfinity(tempK)) tempK = 288.15f;

                object city = Activator.CreateInstance(cityType, true);
                SetF(city, "WindSpeed", speed);
                SetF(city, "WindFrom", (float)deg);
                SetF(city, "WindGusts", speed * 1.3f);
                SetF(city, "CloudLow", cloud);
                SetF(city, "CloudMid", cloud * 0.6f);
                SetF(city, "CloudHigh", cloud * 0.3f);
                SetF(city, "Precipitation", precip);
                SetF(city, "Snowfall", tempK < 273.15f ? precip * 0.5f : 0f);
                SetF(city, "Temperature", tempK - 273.15f);
                SetF(city, "Visibility", 20000f);
                SetI(city, "Code", CodeFor(cloud, precip, tempK - 273.15f));
                SetD(city, "Latitude", lat);
                SetD(city, "Longitude", lon);

                ovCity.SetValue(null, city);
                if (ovUseCity != null) ovUseCity.SetValue(null, true);
                cityInjected = true;
                cityStamp = now;
                cityPos = v.CoMD;
                CitySpeed = speed;
                Status = "ok " + speed.ToString("F1") + "m/s " + deg.ToString("F0") + "deg";
                if (!loggedOk) { loggedOk = true; Debug.Log("[WindUnifier] climate injection ok: " + speed.ToString("F1") + "m/s " + deg.ToString("F0") + "deg @" + v.mainBody.bodyName); }
            }
            catch (Exception e)
            {
                cityInjected = false;
                cityFailStamp = now;
                Status = "city-error";
                Debug.LogWarning("[WindUnifier] climate injection failed: " + e.Message);
            }
        }

        private static int CodeFor(float cloud, float precip, float tempC)
        {
            if (precip > 0.05f)
            {
                if (tempC < 0f) return 71;
                if (precip > 4f) return 65;
                if (precip > 1f) return 63;
                return 61;
            }
            if (cloud < 0.2f) return 0;
            if (cloud < 0.6f) return 2;
            return 3;
        }

        private static double GetD(object obj, string field)
        {
            if (obj == null) return 0.0;
            FieldInfo f = obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
            if (f == null) return 0.0;
            object raw = f.GetValue(obj);
            return raw == null ? 0.0 : Convert.ToDouble(raw);
        }

        /// <summary>Read the first matching public/non-public field or property as a double.</summary>
        private static double ReadNumber(object obj, params string[] names)
        {
            if (obj == null) return 0.0;
            Type t = obj.GetType();
            foreach (string name in names)
            {
                FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (f != null)
                {
                    object raw = f.GetValue(obj);
                    return raw == null ? 0.0 : Convert.ToDouble(raw);
                }
                PropertyInfo p = t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (p != null)
                {
                    object raw = p.GetValue(obj, null);
                    return raw == null ? 0.0 : Convert.ToDouble(raw);
                }
            }
            return 0.0;
        }

        private static void SetF(object obj, string field, float value)
        {
            FieldInfo f = obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
            if (f != null) f.SetValue(obj, value);
        }

        private static void SetD(object obj, string field, double value)
        {
            FieldInfo f = obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
            if (f != null) f.SetValue(obj, value);
        }

        private static void SetI(object obj, string field, int value)
        {
            FieldInfo f = obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
            if (f != null) f.SetValue(obj, value);
        }

        // ------------------------------------------------------------- helpers

        private static Type FindType(string fullName)
        {
            foreach (AssemblyLoader.LoadedAssembly la in AssemblyLoader.loadedAssemblies)
            {
                if (la == null || la.assembly == null) continue;
                Type t = la.assembly.GetType(fullName, false);
                if (t != null) return t;
            }
            return null;
        }
    }
}
