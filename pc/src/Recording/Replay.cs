// BeatLeader's BSOR replay and its encoder, from beatleader-mod (MIT, Copyright (c) 2023 BeatLeader, see THIRD_PARTY.md).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UVector3 = UnityEngine.Vector3;
using UQuaternion = UnityEngine.Quaternion;

namespace HighSaber.PC.Recording {
    internal class Replay {
        public ReplayInfo info = new ReplayInfo();
        public List<Frame> frames = new List<Frame>();
        public List<NoteEvent> notes = new List<NoteEvent>();
        public List<WallEvent> walls = new List<WallEvent>();
        public List<AutomaticHeight> heights = new List<AutomaticHeight>();
        public List<Pause> pauses = new List<Pause>();
        public SaberOffsets saberOffsets = new SaberOffsets();
        public Dictionary<string, byte[]> customData = new Dictionary<string, byte[]>();
    }

    internal class ReplayInfo {
        public string version, gameVersion, timestamp;
        public string playerID, playerName, platform;
        public string trackingSystem, hmd, controller;
        public string hash, songName, mapper, difficulty;
        public int score;
        public string mode, environment, modifiers;
        public float jumpDistance;
        public bool leftHanded;
        public float height;
        public float startTime, failTime, speed;
    }

    internal class Frame {
        public float time;
        public int fps;
        public Pose head, leftHand, rightHand;
    }

    internal enum NoteEventType { unknown = -1, good = 0, bad = 1, miss = 2, bomb = 3 }

    internal class NoteEvent {
        public int noteID;
        public float eventTime, spawnTime;
        public NoteEventType eventType = NoteEventType.unknown;
        public CutInfo noteCutInfo;
    }

    internal class WallEvent {
        public int wallID;
        public float energy, time, spawnTime;
    }

    internal class AutomaticHeight { public float height, time; }
    internal class Pause { public long duration; public float time; }

    internal class CutInfo {
        public bool speedOK, directionOK, saberTypeOK, wasCutTooSoon, cutDistanceToCenterPositive;
        public float saberSpeed;
        public UVector3 saberDir, cutPoint, cutNormal;
        public int saberType;
        public float timeDeviation, cutDirDeviation, cutDistanceToCenter, cutAngle, beforeCutRating, afterCutRating;

        public static CutInfo From(in NoteCutInfo info) => new CutInfo {
            speedOK = info.speedOK, directionOK = info.directionOK, saberTypeOK = info.saberTypeOK, wasCutTooSoon = info.wasCutTooSoon,
            saberSpeed = info.saberSpeed, saberDir = info.saberDir, saberType = (int)info.saberType,
            timeDeviation = info.timeDeviation, cutDirDeviation = info.cutDirDeviation, cutPoint = info.cutPoint, cutNormal = info.cutNormal,
            cutDistanceToCenter = info.cutDistanceToCenter, cutAngle = info.cutAngle
        };
    }

    internal class SaberOffsets {
        public UVector3 LeftSaberLocalPosition, RightSaberLocalPosition;
        public UQuaternion LeftSaberLocalRotation = UQuaternion.identity, RightSaberLocalRotation = UQuaternion.identity;
    }

    internal struct Pose {
        public UVector3 position;
        public UQuaternion rotation;
        public Pose(UVector3 position, UQuaternion rotation) { this.position = position; this.rotation = rotation; }
    }

    internal static class ReplayEncoder {
        public static byte[] Encode(Replay replay) {
            using var memory = new MemoryStream();
            using var stream = new BinaryWriter(memory);
            stream.Write(0x442d3d69);
            stream.Write((byte)1);
            for (int a = 0; a <= 7; a++) {
                stream.Write((byte)a);
                switch (a) {
                    case 0: EncodeInfo(replay.info, stream); break;
                    case 1: EncodeFrames(replay.frames, stream); break;
                    case 2: EncodeNotes(replay.notes, stream); break;
                    case 3: EncodeWalls(replay.walls, stream); break;
                    case 4: EncodeHeights(replay.heights, stream); break;
                    case 5: EncodePauses(replay.pauses, stream); break;
                    case 6: EncodeSaberOffsets(replay.saberOffsets, stream); break;
                    case 7: EncodeCustomData(replay.customData, stream); break;
                }
            }
            stream.Flush();
            return memory.ToArray();
        }

        private static void EncodeInfo(ReplayInfo info, BinaryWriter stream) {
            EncodeString(info.version, stream);
            EncodeString(info.gameVersion, stream);
            EncodeString(info.timestamp, stream);
            EncodeString(info.playerID, stream);
            EncodeString(info.playerName, stream);
            EncodeString(info.platform, stream);
            EncodeString(info.trackingSystem, stream);
            EncodeString(info.hmd, stream);
            EncodeString(info.controller, stream);
            EncodeString(info.hash, stream);
            EncodeString(info.songName, stream);
            EncodeString(info.mapper, stream);
            EncodeString(info.difficulty, stream);
            stream.Write(info.score);
            EncodeString(info.mode, stream);
            EncodeString(info.environment, stream);
            EncodeString(info.modifiers, stream);
            stream.Write(info.jumpDistance);
            stream.Write(info.leftHanded);
            stream.Write(info.height);
            stream.Write(info.startTime);
            stream.Write(info.failTime);
            stream.Write(info.speed);
        }

        private static void EncodeFrames(List<Frame> frames, BinaryWriter stream) {
            stream.Write((uint)frames.Count);
            foreach (var frame in frames) {
                stream.Write(frame.time);
                stream.Write(frame.fps);
                EncodePose(frame.head, stream);
                EncodePose(frame.leftHand, stream);
                EncodePose(frame.rightHand, stream);
            }
        }

        private static void EncodeNotes(List<NoteEvent> notes, BinaryWriter stream) {
            stream.Write((uint)notes.Count);
            foreach (var note in notes) {
                stream.Write(note.noteID);
                stream.Write(note.eventTime);
                stream.Write(note.spawnTime);
                stream.Write((int)note.eventType);
                if (note.eventType == NoteEventType.good || note.eventType == NoteEventType.bad) EncodeNoteInfo(note.noteCutInfo ?? new CutInfo(), stream);
            }
        }

        private static void EncodeWalls(List<WallEvent> walls, BinaryWriter stream) {
            stream.Write((uint)walls.Count);
            foreach (var wall in walls) {
                stream.Write(wall.wallID);
                stream.Write(wall.energy);
                stream.Write(wall.time);
                stream.Write(wall.spawnTime);
            }
        }

        private static void EncodeHeights(List<AutomaticHeight> heights, BinaryWriter stream) {
            stream.Write((uint)heights.Count);
            foreach (var height in heights) {
                stream.Write(height.height);
                stream.Write(height.time);
            }
        }

        private static void EncodePauses(List<Pause> pauses, BinaryWriter stream) {
            stream.Write((uint)pauses.Count);
            foreach (var pause in pauses) {
                stream.Write(pause.duration);
                stream.Write(pause.time);
            }
        }

        private static void EncodeSaberOffsets(SaberOffsets offsets, BinaryWriter stream) {
            EncodeVector(offsets.LeftSaberLocalPosition, stream);
            EncodeQuaternion(offsets.LeftSaberLocalRotation, stream);
            EncodeVector(offsets.RightSaberLocalPosition, stream);
            EncodeQuaternion(offsets.RightSaberLocalRotation, stream);
        }

        private static void EncodeCustomData(Dictionary<string, byte[]> customData, BinaryWriter stream) {
            stream.Write(customData.Count);
            foreach (var pair in customData) {
                EncodeString(pair.Key, stream);
                stream.Write(pair.Value.Length);
                stream.Write(pair.Value);
            }
        }

        private static void EncodeNoteInfo(CutInfo info, BinaryWriter stream) {
            stream.Write(info.speedOK);
            stream.Write(info.directionOK);
            stream.Write(info.saberTypeOK);
            stream.Write(info.wasCutTooSoon);
            stream.Write(IncorporateBool(info.saberSpeed, info.cutDistanceToCenterPositive));
            EncodeVector(info.saberDir, stream);
            stream.Write(info.saberType);
            stream.Write(info.timeDeviation);
            stream.Write(info.cutDirDeviation);
            EncodeVector(info.cutPoint, stream);
            EncodeVector(info.cutNormal, stream);
            stream.Write(info.cutDistanceToCenter);
            stream.Write(info.cutAngle);
            stream.Write(info.beforeCutRating);
            stream.Write(info.afterCutRating);
        }

        /// BeatLeader keeps which side of the centre a cut was on in the lowest bit of the saber speed
        private static float IncorporateBool(float value, bool flag) {
            var bits = BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
            bits = flag ? bits | 1 : bits & ~1;
            return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
        }

        private static void EncodeString(string value, BinaryWriter stream) {
            var bytes = Encoding.UTF8.GetBytes(value ?? "");
            stream.Write(bytes.Length);
            stream.Write(bytes);
        }

        private static void EncodePose(Pose pose, BinaryWriter stream) {
            EncodeVector(pose.position, stream);
            EncodeQuaternion(pose.rotation, stream);
        }

        private static void EncodeVector(UVector3 v, BinaryWriter stream) {
            stream.Write(v.x);
            stream.Write(v.y);
            stream.Write(v.z);
        }

        private static void EncodeQuaternion(UQuaternion q, BinaryWriter stream) {
            stream.Write(q.x);
            stream.Write(q.y);
            stream.Write(q.z);
            stream.Write(q.w);
        }
    }
}
