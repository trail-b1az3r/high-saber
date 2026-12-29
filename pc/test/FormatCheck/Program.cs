// Writes a made-up run the way the PC mod does, and reads it back with the server's own BSRP and BSOR readers.
using System;
using System.Text;
using HighSaber.PC;
using HighSaber.PC.Recording;
using UVector3 = UnityEngine.Vector3;
using UQuaternion = UnityEngine.Quaternion;

internal static class Check {
    static UVector3 V(float x, float y, float z) => new UVector3 { x = x, y = y, z = z };

    static int Fail(string why) { Console.WriteLine("FAILED: " + why); return 1; }

    static int Main() {
        var replay = new Replay();
        var info = replay.info;
        info.version = "HighSaber PC test"; info.gameVersion = "1.40.8"; info.timestamp = "1798180000";
        info.playerName = "Test"; info.platform = "steam"; info.trackingSystem = "OpenXR"; info.hmd = "Test HMD"; info.controller = "Test";
        info.hash = "0123456789abcdef0123456789abcdef01234567"; info.songName = "Song"; info.mapper = "Mapper"; info.difficulty = "ExpertPlus";
        info.mode = "Standard"; info.environment = "DefaultEnvironment"; info.modifiers = ""; info.jumpDistance = 18;
        for (int i = 0; i < 900; i++)
            replay.frames.Add(new Frame { time = i / 90f, fps = 90, head = new Pose(V(0, 1.7f, 0), UQuaternion.identity),
                leftHand = new Pose(V(-0.3f, 1.2f, 0.3f), UQuaternion.identity), rightHand = new Pose(V(0.3f, 1.2f, 0.3f), UQuaternion.identity) });
        for (int n = 0; n < 16; n++) {
            float t = 1 + n * 0.5f;
            var cut = new CutInfo { speedOK = true, directionOK = true, saberTypeOK = true, saberSpeed = 5, saberDir = V(0, -1, 0), saberType = n % 2,
                timeDeviation = 0.01f, cutDirDeviation = 1, cutPoint = V(0, 1, 0), cutNormal = V(1, 0, 0), cutDistanceToCenter = 0.05f, cutAngle = 100,
                beforeCutRating = 1, afterCutRating = 1, cutDistanceToCenterPositive = n % 3 == 0 };
            replay.notes.Add(new NoteEvent { noteID = 30000 + (n % 4) * 1000 + (n % 2) * 10 + 1, spawnTime = t, eventTime = t, eventType = NoteEventType.good, noteCutInfo = cut });
        }
        replay.pauses.Add(new Pause { time = 3, duration = 25 });
        info.score = 7345;
        var bsor = ReplayEncoder.Encode(replay);
        var file = Bsrp.Write(("INFO", Encoding.UTF8.GetBytes("{\"score\":7345}")), ("BSOR", bsor), ("ENVR", Encoding.UTF8.GetBytes("{\"environment\":\"DefaultEnvironment\",\"mods\":[]}")));
        Console.WriteLine($"BSOR {bsor.Length} bytes, BSRP {file.Length} bytes");

        var back = HighSaber.Server.Bsrp.BsrpFile.Read(file)["BSOR"];
        if (back == null || !back.AsSpan().SequenceEqual(bsor)) return Fail("the server's BSRP reader didn't get the same BSOR back");
        var own = Bsrp.ReadSection(file, "BSOR");
        if (own == null || !own.AsSpan().SequenceEqual(bsor)) return Fail("the mod's own reader didn't get the same BSOR back");

        var (decoded, statistic) = HighSaber.Server.Scores.ReplayReader.Read(bsor);
        Console.WriteLine($"server: {decoded.frames.Count} frames, {decoded.notes.Count} notes, {decoded.pauses.Count} pauses, score {statistic.winTracker.totalScore} of {statistic.winTracker.maxScore}");
        if (decoded.notes.Count != 16 || decoded.pauses.Count != 1 || decoded.info.hash != info.hash || decoded.info.platform != "steam") return Fail("the server read something else");
        for (int n = 0; n < 16; n++)
            if ((BitConverter.SingleToInt32Bits(decoded.notes[n].noteCutInfo.saberSpeed) & 1) != (n % 3 == 0 ? 1 : 0)) return Fail("the side of the cut got lost");
        Console.WriteLine("OK");
        return 0;
    }
}
