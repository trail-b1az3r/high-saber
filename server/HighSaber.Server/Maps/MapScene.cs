namespace HighSaber.Server.Maps;

// What the viewer draws and BSRP carries. Times are song seconds, colours are linear RGBA (Chroma allows values over 1).
// Lights: section LGHT. Objects: section MAPO.
public sealed record MapScene(Lightshow Lights, MapObjects Objects);

public sealed class Lightshow
{
    /// <summary>"v2", "v3" or "v4": the format the lighting was written in.</summary>
    public string Format { get; set; } = "";
    public string Environment { get; set; } = "";
    public bool Chroma { get; set; }
    /// <summary>Colours set by the map: left, right, envLeft, envRight, envLeftBoost, envRightBoost, wall.</summary>
    public Dictionary<string, float[]> Colors { get; set; } = [];
    public List<BasicLight> Basic { get; set; } = [];
    public List<BoostEvent> Boost { get; set; } = [];
    public List<LightGroup> Groups { get; set; } = [];
}

/// <summary>A classic light, ring or laser speed event with its Chroma data.</summary>
public sealed record BasicLight(float T, int Type, int Value, float F)
{
    public float[]? Color { get; init; }
    public int[]? Ids { get; init; }
    public string? Easing { get; init; }
    public string? Lerp { get; init; }
    public Gradient? Gradient { get; init; }
    /// <summary>Chroma laser and ring settings.</summary>
    public float? Speed { get; init; }
    public float? Rotation { get; init; }
    public float? Step { get; init; }
    public float? Prop { get; init; }
    public int? Direction { get; init; }
    /// <summary>Lasers turn on from where they are.</summary>
    public bool Lock { get; init; }
}

public sealed record Gradient(float Duration, float[] Start, float[] End, string? Easing);

public sealed record BoostEvent(float T, bool On);

/// <summary>v3 and v4 group lighting. Kind: "color", "rotation", "translation" or "fx".</summary>
public sealed record LightGroup(float T, int Group, string Kind, List<LightBox> Boxes);

public sealed record LightBox
{
    public LightFilter Filter { get; init; } = new();
    /// <summary>Delay spread over the lights in seconds. Type 1: over all of them, 2: per light.</summary>
    public float Delay { get; init; }
    public int DelayType { get; init; }
    /// <summary>Brightness, angle or distance spread over the lights. Type as for the delay.</summary>
    public float Spread { get; init; }
    public int SpreadType { get; init; }
    public bool SpreadFirst { get; init; }
    public int Axis { get; init; }
    public bool Flip { get; init; }
    public List<GroupEvent> Events { get; init; } = [];
}

/// <summary>Type 1: section P1 of P0. Type 2: from light P0, every P1.</summary>
public sealed record LightFilter(int Type = 1, int P0 = 1, int P1 = 0, bool Reverse = false, int Chunks = 0, float Limit = 0, int Random = 0, int Seed = 0);

/// <summary>V is brightness, degrees, distance or fx value. Extend: keep the previous value.</summary>
public sealed record GroupEvent(float T, float V)
{
    public int Color { get; init; }
    public bool Extend { get; init; }
    /// <summary>-1: jump to the value. 0 and up: move to it from the previous event.</summary>
    public int Ease { get; init; } = -1;
    public float Strobe { get; init; }
    public float StrobeV { get; init; }
    public int Loops { get; init; }
    public int Direction { get; init; }
}

public sealed class MapObjects
{
    public float Njs { get; set; }
    public float JumpOffset { get; set; }
    public float Bpm { get; set; }
    public List<SceneNote> Notes { get; set; } = [];
    public List<SceneNote> Bombs { get; set; } = [];
    public List<SceneWall> Walls { get; set; } = [];
    public List<SceneChain> Chains { get; set; } = [];
    public List<SceneArc> Arcs { get; set; } = [];
}

public sealed record SceneNote(float T, float X, float Y, int C, int D, float A, float[]? Color);
public sealed record SceneWall(float T, float Dur, float X, float Y, float W, float H, float[]? Color);
public sealed record SceneChain(float T, float Tt, float X, float Y, float Tx, float Ty, int C, int D, int N, float S, float[]? Color);
public sealed record SceneArc(float T, float Tt, float X, float Y, float Tx, float Ty, int C, int D, int Td, float M, float Tm, int Mid, float[]? Color);

/// <summary>What Info.dat says about one difficulty. File names are as the map gives them.</summary>
public sealed record MapFiles(System.Text.Json.Nodes.JsonObject Info, System.Text.Json.Nodes.JsonObject Entry, string Title, string Artist, string Mapper,
    string? Song, string? Cover, string? Audio, string? Beatmap, string? Lightshow);
