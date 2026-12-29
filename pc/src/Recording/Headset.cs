using System;
using System.Collections.Generic;
using UnityEngine.XR;

namespace HighSaber.PC.Recording {
    /// Which headset and controllers played, as far as Unity's XR knows them
    internal static class Headset {
        public static void Describe(ReplayInfo info) {
            info.trackingSystem = "OpenXR";
            info.hmd = NameAt(XRNode.Head);
            info.controller = NameAt(XRNode.RightHand);
        }

        private static string NameAt(XRNode node) {
            try {
                var devices = new List<InputDevice>();
                InputDevices.GetDevicesAtXRNode(node, devices);
                foreach (var device in devices) if (!string.IsNullOrEmpty(device.name)) return device.name;
            } catch (Exception e) {
                Plugin.Log.Debug("No XR device: " + e.Message);
            }
            return "Unknown";
        }
    }
}
