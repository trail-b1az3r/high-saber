using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using HighSaber.PC.Core;
using Microsoft.Win32;
using UnityEngine.XR;

namespace HighSaber.PC.Recording {
    /// Which headset and controllers played
    internal static class Headset {
        private static Task<string> _steam;
        private static string _system;

        /// Reads what SteamVR wrote down, beside the game, so that it is known when the run ends
        public static void Look() {
            if (_steam == null || _steam.IsCompleted && _steam.Result == null) _steam = Task.Run(FromSteam);
        }

        public static void Describe(ReplayInfo info) {
            info.trackingSystem = "OpenXR";
            var steam = _steam != null && _steam.IsCompleted ? _steam.Result : null;
            info.hmd = Headsets.Choose(_system ??= SystemName(), RuntimeName(), steam, NameAt(XRNode.Head));
            info.controller = NameAt(XRNode.RightHand) ?? "Unknown";
        }

        private static string NameAt(XRNode node) {
            try {
                var devices = new List<InputDevice>();
                InputDevices.GetDevicesAtXRNode(node, devices);
                foreach (var device in devices) if (!string.IsNullOrEmpty(device.name)) return device.name;
            } catch (Exception e) {
                Plugin.Log.Debug("No XR device: " + e.Message);
            }
            return null;
        }

        /// What the OpenXR runtime calls itself, as "SteamVR/OpenXR"
        private static string RuntimeName() {
            try { return Type.GetType("UnityEngine.XR.OpenXR.OpenXRRuntime, Unity.XR.OpenXR")?.GetProperty("name")?.GetValue(null) as string; }
            catch (Exception e) { Plugin.Log.Debug("No name of the OpenXR runtime: " + e.Message); return null; }
        }

        // ---- SteamVR ----

        private static string FromSteam() {
            foreach (var folder in SteamFolders()) {
                try {
                    var found = Headsets.InLog(Lines(Path.Combine(folder, "logs", "vrserver.previous.txt"), Path.Combine(folder, "logs", "vrserver.txt")));
                    var settings = Path.Combine(folder, "config", "steamvr.vrsettings");
                    if (found == null && File.Exists(settings)) found = Headsets.InSettings(File.ReadAllText(settings));
                    if (found != null) return found;
                } catch (Exception e) {
                    Plugin.Log.Debug("SteamVR doesn't say which headset it is: " + e.Message);
                }
            }
            return null;
        }

        private static IEnumerable<string> SteamFolders() {
            // On Linux the game runs in Proton, which says where the real Steam is. Z: is the whole disk there
            var linux = Environment.GetEnvironmentVariable("STEAM_COMPAT_CLIENT_INSTALL_PATH");
            if (!string.IsNullOrEmpty(linux)) yield return linux.StartsWith("/") ? "Z:" + linux.Replace('/', '\\') : linux;
            string windows = null;
            try { windows = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string; }
            catch (Exception e) { Plugin.Log.Debug("No folder of Steam: " + e.Message); }
            if (!string.IsNullOrEmpty(windows)) yield return windows;
        }

        /// SteamVR goes on writing meanwhile
        private static IEnumerable<string> Lines(params string[] files) {
            foreach (var file in files) {
                if (!File.Exists(file)) continue;
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream)) {
                    string line;
                    while ((line = reader.ReadLine()) != null) yield return line;
                }
            }
        }

        // ---- OpenXR ----

        private const string Loader = "openxr_loader";
        /// Where the game's OpenXR loader has the function that gives its instance, and how that begins. As in BeatLeader's mod (MIT, Copyright (c) 2023 BeatLeader).
        /// Another loader begins differently there, and then nothing is called
        private const int InstanceAt = 0x38610;
        private static readonly byte[] InstanceBegins = { 0x48, 0x83, 0xEC, 0x28, 0x8B, 0x0D, 0xA2, 0x70 };

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr Instance();
        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport(Loader, CallingConvention = CallingConvention.Cdecl)] private static extern int xrGetSystem(IntPtr instance, IntPtr info, out ulong system);
        [DllImport(Loader, CallingConvention = CallingConvention.Cdecl)] private static extern int xrGetSystemProperties(IntPtr instance, ulong system, IntPtr properties);

        /// The name of the headset, from the OpenXR runtime that runs the game. Null if it can't be asked
        private static string SystemName() {
            var memory = IntPtr.Zero;
            try {
                var module = GetModuleHandle(Loader);
                if (module == IntPtr.Zero) return null;
                // The size of the loader is in its header. Reading past its end would end the game
                if (Marshal.ReadInt32(module, Marshal.ReadInt32(module, 0x3C) + 0x50) < InstanceAt + InstanceBegins.Length) return null;
                for (int i = 0; i < InstanceBegins.Length; i++) if (Marshal.ReadByte(module, InstanceAt + i) != InstanceBegins[i]) return null;
                var holder = Marshal.GetDelegateForFunctionPointer<Instance>(IntPtr.Add(module, InstanceAt))();
                var loader = holder == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(holder);
                var instance = loader == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(loader, 8);
                if (instance == IntPtr.Zero) return null;
                const int size = 1024, name = 28;
                memory = Marshal.AllocHGlobal(size);
                void Clear(int type) { for (int i = 0; i < size; i += 8) Marshal.WriteInt64(memory, i, 0); Marshal.WriteInt32(memory, type); }
                // XrSystemGetInfo: type, next, and that it is worn on the head
                Clear(4);
                Marshal.WriteInt32(memory, 16, 1);
                if (xrGetSystem(instance, memory, out var system) != 0) return null;
                // XrSystemProperties: type, next, system, vendor, name (256 bytes), ...
                Clear(5);
                if (xrGetSystemProperties(instance, system, memory) != 0) return null;
                var text = new List<byte>();
                for (int i = 0; i < 256 && Marshal.ReadByte(memory, name + i) is var b && b != 0; i++) text.Add(b);
                return text.Count == 0 ? null : Encoding.UTF8.GetString(text.ToArray());
            } catch (Exception e) {
                Plugin.Log.Debug("The OpenXR runtime doesn't say which headset it is: " + e.Message);
                return null;
            } finally {
                if (memory != IntPtr.Zero) Marshal.FreeHGlobal(memory);
            }
        }
    }
}
