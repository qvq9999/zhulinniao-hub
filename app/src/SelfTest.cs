using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ZhubHub
{
    internal static class SelfTest
    {
        public static void Run(string outPath)
        {
            var sb = new StringBuilder();
            Action<string, bool, string> log = delegate(string name, bool ok, string detail)
            {
                sb.AppendLine((ok ? "PASS  " : "FAIL  ") + name + (detail == null ? "" : "  ->  " + detail));
            };

            try
            {
                DeviceSnapshot dev = DeviceProbe.Scan();
                log("device_present", dev != null && dev.Present,
                    dev == null ? "null" : dev.Name + " / " + dev.DriverVersion + " / apo=" + dev.ApoBound);
            }
            catch (Exception ex) { log("device_present", false, ex.Message); }

            // 渲染端点：只碰挂在 C-Media 音效上的耳机端点，不碰系统默认设备
            try
            {
                FxStore fx = FxStore.Open(false);
                AudioSession a = fx.Bound ? AudioSession.OpenById(fx.EndpointId) : null;
                bool ok = a != null && a.IsAlive;
                log("render_open", ok && a.DeviceId == fx.EndpointId,
                    ok ? a.DeviceId : (fx.Bound ? "open failed" : "not bound"));
                if (ok)
                {
                    float v = a.GetVolume();
                    bool setOk = a.SetVolume(v > 0.5f ? 0.4f : 0.6f);
                    float v2 = a.GetVolume();
                    a.SetVolume(v);
                    log("render_volume", setOk && Math.Abs(v2 - (v > 0.5f ? 0.4f : 0.6f)) < 0.02f, v + " -> " + v2);

                    bool m0 = a.GetMute();
                    a.SetMute(!m0);
                    bool m1 = a.GetMute();
                    a.SetMute(m0);
                    log("render_mute", m1 == !m0, m0 + " -> " + m1);
                }
                if (a != null) a.Dispose();
            }
            catch (Exception ex) { log("render_open", false, ex.Message); }

            try
            {
                FxStore fx = FxStore.Open(true);
                AudioSession m = fx.Bound ? AudioSession.OpenById(fx.EndpointId) : null;
                bool ok = m != null && m.IsAlive;
                log("capture_open", ok, ok ? m.DeviceId + " ch=" + m.ChannelCount : (fx.Bound ? "open failed" : "not bound"));
                if (ok)
                {
                    float cv = m.GetVolume();
                    bool cm = m.GetMute();
                    log("capture_level", cv > 0.01f && !cm, "vol=" + cv + " mute=" + cm);
                    try
                    {
                        Dictionary<string, int> mc = fx.ReadAll();
                        foreach (KeyValuePair<string, int> kv in mc) sb.AppendLine("      micfx " + kv.Key + " = " + kv.Value);
                    }
                    catch { }
                }
                if (m != null) m.Dispose();
            }
            catch (Exception ex) { log("capture_open", false, ex.Message); }

            try
            {
                FxStore fx = FxStore.Open(false);
                Dictionary<string, int> all = fx.ReadAll();
                log("fx_read", true, "count=" + all.Count + " bound=" + fx.Bound);
            }
            catch (Exception ex) { log("fx_read", false, ex.Message); }

            try
            {
                FxStore fx = FxStore.Open(false);
                if (!fx.Bound) { log("fx_write", false, "not bound"); }
                else
                {
                    string key = FxKeys.Key(FxKeys.SFX, 0);
                    Dictionary<string, int> all = fx.ReadAll();
                    int before = 0;
                    all.TryGetValue(key, out before);
                    string err;
                    bool ok1 = fx.Write(key, before == 0 ? 1 : 0, out err);
                    int mid = 0;
                    fx.ReadAll().TryGetValue(key, out mid);
                    bool ok2 = fx.Write(key, before, out err);
                    int after = 0;
                    fx.ReadAll().TryGetValue(key, out after);
                    log("fx_write", ok1 && ok2 && mid == (before == 0 ? 1 : 0) && after == before,
                        before + " -> " + mid + " -> " + after + (err == null ? "" : (" err=" + err)));
                }
            }
            catch (Exception ex) { log("fx_write", false, ex.Message); }

            try
            {
                FxStore fx = FxStore.Open(false);
                if (!fx.Bound) { log("eq_roundtrip", false, "not bound"); }
                else
                {
                    double[] before = fx.ReadEq();
                    double[] test = { 3, 2, 1, 0, -1, -2, -3, -2, -1, 0 };
                    string err;
                    bool ok = fx.WriteEq(test, out err);
                    double[] back = fx.ReadEq();
                    bool same = ok && back.Length == 10;
                    for (int i = 0; same && i < 10; i++) same = Math.Abs(back[i] - test[i]) < 0.01;
                    string err2;
                    fx.WriteEq(before, out err2);
                    log("eq_roundtrip", same, string.Join(",", Array.ConvertAll(back, x => x.ToString("0"))) + (err == null ? "" : (" err=" + err)));
                }
            }
            catch (Exception ex) { log("eq_roundtrip", false, ex.Message); }

            try
            {
                AppSettings s = AppSettings.Load();
                double[] eq = { 3, 2, 0, 1, 2, 2, 1, 0, -1, -2 };
                s.SetEq(eq);
                s.Save();
                AppSettings s2 = AppSettings.Load();
                double[] back = s2.GetEq();
                bool same = back.Length == 10;
                for (int i = 0; same && i < 10; i++) same = Math.Abs(back[i] - eq[i]) < 0.01;
                log("settings_roundtrip", same, string.Join(",", Array.ConvertAll(back, x => x.ToString("0"))));

                s.SetEq(new double[10]);
                s.Save();
            }
            catch (Exception ex) { log("settings_roundtrip", false, ex.Message); }

            try
            {
                bool cur = AppSettings.IsAutostartEnabled();
                bool flipped = AppSettings.SetAutostart(!cur);
                bool now = AppSettings.IsAutostartEnabled();
                AppSettings.SetAutostart(cur);
                log("autostart_toggle", flipped && now == !cur, cur + " -> " + now);
            }
            catch (Exception ex) { log("autostart_toggle", false, ex.Message); }

            File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
        }
    }
}
