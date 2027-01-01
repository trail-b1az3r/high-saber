using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace HighSaber.PC.Core {
    /// Which headset it really is. Unity calls every one "Head Tracking - OpenXR", and under SteamVR the OpenXR runtime only says that it is SteamVR,
    /// but SteamVR writes down which headset it uses. Its lines look like these (known from BeatLeader's mod, MIT):
    ///   Mon Oct 05 2026 12:41:25.405 [Info] - vrlink: SerialNumber VRLINKHMDQUEST3
    ///   Mon Oct 05 2026 12:41:25.405 [Info] - vrlink: ModelNumber Oculus Quest3
    ///   Mon Oct 05 2026 12:41:25.409 [Info] - Active HMD set to vrlink.VRLINKHMDQUEST3
    public static class Headsets {
        /// When nobody knows more
        public const string Unknown = "PC VR headset";

        private static readonly Regex Active = new Regex(@"\] - (?:Active HMD set to|Using existing HMD) (?<id>[^.\s]+\..+)$");
        private static readonly Regex Property = new Regex(@"\] - (?<driver>[^:\s]+): (?<what>SerialNumber|ManufacturerName|ModelNumber) (?<value>.+)$");
        private static readonly Regex Another = new Regex(@"\] - Driver '(?<driver>[^']+)' (?:started activation of|finished adding) tracked device");

        private sealed class Device { public string Maker, Model; }

        /// The headset SteamVR used last, from the lines of its log, oldest first. Null if they don't say
        public static string InLog(IEnumerable<string> lines) {
            var devices = new Dictionary<string, Device>(StringComparer.OrdinalIgnoreCase);
            var current = new Dictionary<string, Device>(StringComparer.OrdinalIgnoreCase);
            string active = null;
            foreach (var raw in lines) {
                var line = raw.TrimEnd();
                Match m;
                if (line.Contains("HMD ") && (m = Active.Match(line)).Success) active = m.Groups["id"].Value;
                // What a driver says next is about another device
                else if (line.Contains("tracked device")) { if ((m = Another.Match(line)).Success) current.Remove(m.Groups["driver"].Value); }
                else if ((m = Property.Match(line)).Success) {
                    string driver = m.Groups["driver"].Value, value = m.Groups["value"].Value.Trim(), what = m.Groups["what"].Value;
                    if (what == "SerialNumber") {
                        var id = driver + "." + value;
                        if (!devices.TryGetValue(id, out var device)) devices[id] = device = new Device();
                        current[driver] = device;
                    } else if (current.TryGetValue(driver, out var device)) {
                        if (what == "ManufacturerName") device.Maker = value;
                        else if (value.IndexOf("Controller", StringComparison.OrdinalIgnoreCase) < 0) device.Model = value;
                    }
                }
            }
            return active != null && devices.TryGetValue(active, out var found) ? Name(found.Maker, found.Model) : null;
        }

        /// The same from steamvr.vrsettings, where SteamVR keeps the last headset it knew
        public static string InSettings(string json) {
            if (json == null) return null;
            string Value(string name) { var m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*\"(?<v>[^\"\\\\]*)\""); return m.Success ? m.Groups["v"].Value : null; }
            return Name(Value("HMDManufacturer"), Value("HMDModel"));
        }

        private static string Name(string maker, string model) {
            model = model?.Trim();
            maker = maker?.Trim();
            if (string.IsNullOrEmpty(model)) return null;
            return string.IsNullOrEmpty(maker) || model.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? model : maker + " " + model;
        }

        /// system: what the OpenXR runtime calls the headset. runtime: what the runtime calls itself. steam: what SteamVR wrote down. unity: what Unity calls it
        public static string Choose(string system, string runtime, string steam, string unity) {
            bool Has(string text, string part) => text != null && text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
            // Somebody who has SteamVR may play without it, and then its headset can be an old one
            if (Has(system, "SteamVR") || Has(runtime, "SteamVR")) return steam ?? Unknown;
            if (!string.IsNullOrWhiteSpace(system)) return system.Trim();
            return string.IsNullOrWhiteSpace(unity) || Has(unity, "OpenXR") || Has(unity, "Head Tracking") ? Unknown : unity.Trim();
        }
    }
}
