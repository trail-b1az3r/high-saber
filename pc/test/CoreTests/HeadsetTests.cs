using System;
using HighSaber.PC.Core;
using Xunit;

public class HeadsetTests {
    private static string Log(params string[] lines) => Headsets.InLog(Array.ConvertAll(lines, l => "Mon Oct 05 2026 12:41:25.405 [Info] - " + l));

    [Fact]
    public void SteamVR_writes_down_which_headset_it_uses() {
        Assert.Equal("Oculus Quest3", Log("vrlink: SerialNumber VRLINKHMDQUEST3", "vrlink: ManufacturerName Oculus", "vrlink: ModelNumber Oculus Quest3", "Active HMD set to vrlink.VRLINKHMDQUEST3"));
        // A controller of the same driver isn't the headset, and a newer headset counts
        Assert.Equal("Valve Index", Log("vrlink: SerialNumber A", "vrlink: ModelNumber Oculus Quest3", "Active HMD set to vrlink.A",
            "lighthouse: SerialNumber LHR-1", "lighthouse: ManufacturerName Valve", "lighthouse: ModelNumber Index",
            "Driver 'lighthouse' started activation of tracked device with serial number 'LHR-2'", "lighthouse: ModelNumber Knuckles Right",
            "lighthouse: SerialNumber LHR-2", "lighthouse: ModelNumber Knuckles Right", "Using existing HMD lighthouse.LHR-1"));
        Assert.Null(Log("vrlink: SerialNumber A", "vrlink: ModelNumber Oculus Quest3"));
        Assert.Null(Log("Active HMD set to vrlink.B"));
        Assert.Null(Log());
    }

    [Fact]
    public void Its_settings_know_the_last_one() {
        Assert.Equal("Valve Index", Headsets.InSettings("{ \"LastKnown\" : { \"HMDManufacturer\" : \"Valve\", \"HMDModel\" : \"Index\" } }"));
        Assert.Equal("Vive Pro 2", Headsets.InSettings("{\"HMDModel\":\"Vive Pro 2\"}"));
        Assert.Null(Headsets.InSettings("{}"));
        Assert.Null(Headsets.InSettings(null));
    }

    [Theory]
    // SteamVR's own list only counts when the game runs through SteamVR
    [InlineData("SteamVR/OpenXR : vrlink", null, "Oculus Quest3", "Head Tracking - OpenXR", "Oculus Quest3")]
    [InlineData(null, "SteamVR/OpenXR", "Valve Index", "Head Tracking - OpenXR", "Valve Index")]
    [InlineData("Meta Quest 3S", "Oculus", "Valve Index", "Head Tracking - OpenXR", "Meta Quest 3S")]
    [InlineData(null, "Oculus", "Valve Index", "Head Tracking - OpenXR", Headsets.Unknown)]
    [InlineData("SteamVR/OpenXR : lighthouse", null, null, "Head Tracking - OpenXR", Headsets.Unknown)]
    [InlineData(null, null, null, "Some headset", "Some headset")]
    [InlineData(null, null, null, null, Headsets.Unknown)]
    public void The_real_name_is_chosen(string system, string runtime, string steam, string unity, string name) => Assert.Equal(name, Headsets.Choose(system, runtime, steam, unity));
}
