using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Threading;

namespace Optimizer
{
    /// <summary>Fixed 60-sample ring of doubles for the monitoring charts (NaN leaves a gap in the trace).</summary>
    public sealed class MetricRing
    {
        readonly double[] buf = new double[TelemetryHistory.WindowSeconds];

        public MetricRing()
        {
            for (int i = 0; i < buf.Length; i++) buf[i] = double.NaN;
        }

        public int Capacity { get { return buf.Length; } }

        public void Push(double v)
        {
            for (int i = 0; i < buf.Length - 1; i++) buf[i] = buf[i + 1];
            buf[buf.Length - 1] = (double.IsNaN(v) || double.IsInfinity(v)) ? double.NaN : v;
        }

        /// <summary>Copies the window into dest, oldest first. Returns the number of samples copied.</summary>
        public int Snapshot(double[] dest)
        {
            if (dest == null) return 0;
            int n = Math.Min(dest.Length, buf.Length);
            for (int i = 0; i < n; i++) dest[i] = buf[i];
            return n;
        }
    }

    /// <summary>
    /// Real GPU readings. Utilisation comes from the Windows "GPU Engine" performance counters (or nvidia-smi
    /// when those are unavailable); temperature comes from hardware-monitor WMI sensors or nvidia-smi.
    /// A sensor that is not present stays NaN - nothing is ever made up.
    /// All Sample() calls are blocking: run them from a background thread.
    /// </summary>
    public sealed class GpuReader
    {
        const string CounterCategory = "GPU Engine";
        const string CounterName = "Utilization Percentage";

        readonly object gate = new object();
        double util = double.NaN;
        double temp = double.NaN;
        string utilSource = "";
        string tempSource = "";

        // GPU Engine counters (one per 3D engine instance)
        readonly Dictionary<string, PerformanceCounter> counters = new Dictionary<string, PerformanceCounter>(StringComparer.OrdinalIgnoreCase);
        bool categoryBroken;
        DateTime lastCategoryTry = DateTime.MinValue;
        DateTime lastInstanceRefresh = DateTime.MinValue;

        // nvidia-smi fallback (one process call feeds both utilisation and temperature)
        bool nvidiaChecked;
        string nvidiaPath;
        double nvidiaUtil = double.NaN;
        double nvidiaTemp = double.NaN;
        DateTime lastNvidiaTry = DateTime.MinValue;

        // hardware monitor WMI namespaces
        bool hwMonChecked;
        bool hwMonPresent;
        DateTime lastHwMonCheck = DateTime.MinValue;

        int busy;

        public double UtilPercent { get { lock (gate) { return util; } } }
        public double TempC { get { lock (gate) { return temp; } } }
        public string UtilSource { get { lock (gate) { return utilSource; } } }
        public string TempSource { get { lock (gate) { return tempSource; } } }

        // ---------------------------------------------------------------- pure helpers (self-test)

        /// <summary>True for a "GPU Engine" instance name that belongs to a 3D engine.</summary>
        public static bool Is3DEngine(string instanceName)
        {
            if (string.IsNullOrEmpty(instanceName)) return false;
            return instanceName.IndexOf("_engtype_3D", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Engine identity of a GPU Engine instance: drops the pid prefix so the processes sharing one
        /// engine are summed together, e.g. "luid_0x00000000_0x00012345_phys_0_eng_0".
        /// </summary>
        public static string EngineKey(string instanceName)
        {
            if (string.IsNullOrEmpty(instanceName)) return "";
            string s = instanceName;
            int type = s.IndexOf("_engtype_", StringComparison.OrdinalIgnoreCase);
            if (type >= 0) s = s.Substring(0, type);
            int luid = s.IndexOf("_luid_", StringComparison.OrdinalIgnoreCase);
            if (luid < 0) luid = s.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            if (luid > 0) s = s.Substring(luid);
            return s;
        }

        /// <summary>
        /// Utilisation percentage from (instance name, value) samples: sum per engine, then the busiest engine.
        /// Instances that are not 3D engines or carry a NaN value are ignored; the result is clamped to 0..100.
        /// </summary>
        public static double AggregateUtil(IEnumerable<KeyValuePair<string, double>> samples)
        {
            if (samples == null) return double.NaN;
            Dictionary<string, double> sums = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            bool any = false;
            foreach (KeyValuePair<string, double> kv in samples)
            {
                if (!Is3DEngine(kv.Key)) continue;
                double v = kv.Value;
                if (double.IsNaN(v) || double.IsInfinity(v)) continue;
                if (v < 0) v = 0;
                string key = EngineKey(kv.Key);
                double cur;
                if (sums.TryGetValue(key, out cur)) sums[key] = cur + v;
                else sums[key] = v;
                any = true;
            }
            if (!any) return double.NaN;
            double best = 0;
            foreach (KeyValuePair<string, double> kv in sums)
                if (kv.Value > best) best = kv.Value;
            if (best > 100) best = 100;
            return best;
        }

        /// <summary>Parses one nvidia-smi CSV line ("23, 56"): utilisation percent and temperature. [N/A] stays NaN.</summary>
        public static bool ParseNvidiaSmi(string line, out double utilPct, out double tempC)
        {
            utilPct = double.NaN;
            tempC = double.NaN;
            if (string.IsNullOrEmpty(line)) return false;
            string[] parts = line.Trim().Split(new char[] { ',' });
            double v;
            if (parts.Length > 0 && TryNumber(parts[0], out v) && v >= 0 && v <= 100) utilPct = v;
            if (parts.Length > 1 && TryNumber(parts[1], out v) && v >= 0 && v <= 130) tempC = v;
            return !double.IsNaN(utilPct) || !double.IsNaN(tempC);
        }

        static bool TryNumber(string text, out double value)
        {
            value = double.NaN;
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.Trim();
            if (t.Length == 0 || t.IndexOf("N/A", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        // ---------------------------------------------------------------- sampling

        /// <summary>Reads everything once. Never throws; sensors that are missing simply stay NaN.</summary>
        public void Sample()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            try
            {
                double u = double.NaN;
                double t = double.NaN;
                string uSrc = "";
                string tSrc = "";

                try { u = SampleEngineCounters(); if (!double.IsNaN(u)) uSrc = "GPU Engine"; }
                catch { u = double.NaN; }

                DateTime now = DateTime.Now;
                bool needNvidia = double.IsNaN(u) || (now - lastNvidiaTry).TotalSeconds >= 3;
                if (needNvidia)
                {
                    lastNvidiaTry = now;
                    RefreshNvidia();
                }
                if (double.IsNaN(u) && !double.IsNaN(nvidiaUtil)) { u = nvidiaUtil; uSrc = "nvidia-smi"; }

                try { t = SampleHardwareMonitorTemp(now); if (!double.IsNaN(t)) tSrc = "Hardware monitor"; }
                catch { t = double.NaN; }
                if (double.IsNaN(t) && !double.IsNaN(nvidiaTemp)) { t = nvidiaTemp; tSrc = "nvidia-smi"; }

                lock (gate)
                {
                    util = u;
                    temp = t;
                    utilSource = uSrc;
                    tempSource = tSrc;
                }
            }
            catch
            {
                // keep the last readings; monitoring must never break the app
            }
            finally
            {
                Interlocked.Exchange(ref busy, 0);
            }
        }

        double SampleEngineCounters()
        {
            DateTime now = DateTime.Now;
            if (categoryBroken)
            {
                if ((now - lastCategoryTry).TotalSeconds < 60) return double.NaN;
                lastCategoryTry = now;
                categoryBroken = false;
            }
            try
            {
                if (counters.Count == 0 || (now - lastInstanceRefresh).TotalSeconds >= 8)
                {
                    lastInstanceRefresh = now;
                    RefreshCounterInstances();
                }
                if (counters.Count == 0) return double.NaN;
                List<KeyValuePair<string, double>> samples = new List<KeyValuePair<string, double>>(counters.Count);
                List<string> dead = null;
                foreach (KeyValuePair<string, PerformanceCounter> kv in counters)
                {
                    try
                    {
                        float v = kv.Value.NextValue();
                        samples.Add(new KeyValuePair<string, double>(kv.Key, v));
                    }
                    catch
                    {
                        if (dead == null) dead = new List<string>();
                        dead.Add(kv.Key);
                    }
                }
                if (dead != null)
                {
                    for (int i = 0; i < dead.Count; i++) DropCounter(dead[i]);
                }
                if (samples.Count == 0) return double.NaN;
                return AggregateUtil(samples);
            }
            catch
            {
                categoryBroken = true;
                lastCategoryTry = DateTime.Now;
                DropAllCounters();
                return double.NaN;
            }
        }

        void RefreshCounterInstances()
        {
            try
            {
                PerformanceCounterCategory cat = new PerformanceCounterCategory(CounterCategory);
                string[] names = cat.GetInstanceNames();
                HashSet<string> alive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (names != null)
                {
                    for (int i = 0; i < names.Length; i++)
                    {
                        string name = names[i];
                        if (!Is3DEngine(name)) continue;
                        alive.Add(name);
                        if (counters.ContainsKey(name)) continue;
                        try { counters[name] = new PerformanceCounter(CounterCategory, CounterName, name, true); }
                        catch { }
                    }
                }
                List<string> gone = new List<string>();
                foreach (KeyValuePair<string, PerformanceCounter> kv in counters)
                    if (!alive.Contains(kv.Key)) gone.Add(kv.Key);
                for (int i = 0; i < gone.Count; i++) DropCounter(gone[i]);
            }
            catch
            {
                categoryBroken = true;
                DropAllCounters();
                throw;
            }
        }

        void DropCounter(string name)
        {
            PerformanceCounter c;
            if (!counters.TryGetValue(name, out c)) return;
            counters.Remove(name);
            try { c.Dispose(); } catch { }
        }

        void DropAllCounters()
        {
            foreach (KeyValuePair<string, PerformanceCounter> kv in counters)
            {
                try { kv.Value.Dispose(); } catch { }
            }
            counters.Clear();
        }

        void RefreshNvidia()
        {
            try
            {
                if (!nvidiaChecked)
                {
                    nvidiaChecked = true;
                    string sys = "";
                    try { sys = Environment.GetFolderPath(Environment.SpecialFolder.System); } catch { }
                    string full = string.IsNullOrEmpty(sys) ? "" : System.IO.Path.Combine(sys, "nvidia-smi.exe");
                    if (full.Length > 0 && System.IO.File.Exists(full)) nvidiaPath = full;
                    else nvidiaPath = "";
                }
                if (nvidiaPath.Length == 0) { nvidiaUtil = double.NaN; nvidiaTemp = double.NaN; return; }

                ProcessStartInfo psi = new ProcessStartInfo(nvidiaPath, "--query-gpu=utilization.gpu,temperature.gpu --format=csv,noheader,nounits");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(2000))
                    {
                        try { p.Kill(); } catch { }
                    }
                    double u, t;
                    string first = "";
                    if (!string.IsNullOrEmpty(o))
                    {
                        string[] lines = o.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        if (lines.Length > 0) first = lines[0];
                    }
                    if (ParseNvidiaSmi(first, out u, out t))
                    {
                        nvidiaUtil = u;
                        nvidiaTemp = t;
                    }
                    else
                    {
                        nvidiaUtil = double.NaN;
                        nvidiaTemp = double.NaN;
                    }
                }
            }
            catch
            {
                nvidiaUtil = double.NaN;
                nvidiaTemp = double.NaN;
            }
        }

        double SampleHardwareMonitorTemp(DateTime now)
        {
            if (hwMonChecked && !hwMonPresent)
            {
                if ((now - lastHwMonCheck).TotalSeconds < 60) return double.NaN;
                hwMonChecked = false;
            }
            lastHwMonCheck = now;
            double v;
            if (TryHardwareMonitorGpuTemp("root\\LibreHardwareMonitor", out v) ||
                TryHardwareMonitorGpuTemp("root\\OpenHardwareMonitor", out v))
            {
                hwMonChecked = true;
                hwMonPresent = true;
                return v;
            }
            hwMonChecked = true;
            hwMonPresent = false;
            return double.NaN;
        }

        static bool TryHardwareMonitorGpuTemp(string ns, out double value)
        {
            value = double.NaN;
            try
            {
                ManagementScope scope = new ManagementScope(ns);
                scope.Connect();
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope,
                    new ObjectQuery("SELECT Name, Value FROM Sensor WHERE SensorType='Temperature'")))
                using (ManagementObjectCollection col = s.Get())
                {
                    double best = double.NaN;
                    foreach (ManagementBaseObject mo in col)
                    {
                        try
                        {
                            object o = mo["Value"];
                            if (o == null) continue;
                            double c = Convert.ToDouble(o);
                            if (c < 15 || c > 115) continue;
                            string name = Convert.ToString(mo["Name"] ?? "");
                            bool isGpu = name.IndexOf("GPU", StringComparison.OrdinalIgnoreCase) >= 0
                                      || name.IndexOf("Graphics", StringComparison.OrdinalIgnoreCase) >= 0
                                      || name.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0;
                            if (isGpu && (double.IsNaN(best) || c > best)) best = c;
                        }
                        catch { }
                        finally { mo.Dispose(); }
                    }
                    if (!double.IsNaN(best)) { value = best; return true; }
                }
            }
            catch { }
            return false;
        }
    }
}
